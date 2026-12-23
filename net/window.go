package main

import (
	"context"
	"errors"
	"io"
	"os"
	"path/filepath"
	"sync"
	"time"

	g "github.com/anacrolix/generics"
	"github.com/anacrolix/torrent"
	"github.com/anacrolix/torrent/metainfo"
	"github.com/anacrolix/torrent/storage"
)

// A TV often has a few hundred free megabytes and a film has several gigabytes. When the whole video does not fit, only a part of
// it is kept: one file with room for some pieces of the torrent. A new piece takes the place of the one that was not used for the
// longest time. What the player reads now, and what comes next, is never thrown out.

const (
	backKept  = 16 << 20 // behind the place that is read, for a small jump back
	windowMax = 1 << 30
	blockSize = 16 << 10
)

// windowSize says how much may be used of the free space, 0 when that is too little to play. Half stays free: Android warns and
// clears things when little is left, and other apps need room too.
func windowSize(free, piece int64) int64 {
	size := min(windowMax, free/2)
	if size < max(8*piece, 64<<20) {
		return 0
	}
	return size
}

var errGone = errors.New("this part is not kept any more")

type slot struct {
	piece int
	have  []bool // blocks that came
	done  bool
	used  int64
}

type window struct {
	mu     sync.RWMutex // held for writing only while a place changes hands
	small  sync.Mutex   // what is inside the slots
	f      *os.File
	size   int64 // bytes of a normal piece
	slots  []*slot
	at     map[int]*slot
	where  map[*slot]int64
	most   int
	clock  int64
	reads  map[any]int64 // places in the torrent that are read now
	reach  int64
	thrown func(piece int, part bool)
	resets map[int]bool
	closed bool
}

func newWindow(dir string, piece, size int64) (*window, error) {
	if err := os.MkdirAll(dir, 0o755); err != nil {
		return nil, err
	}
	f, err := os.OpenFile(filepath.Join(dir, "window"), os.O_CREATE|os.O_RDWR|os.O_TRUNC, 0o644)
	if err != nil {
		return nil, err
	}
	return &window{f: f, size: piece, at: map[int]*slot{}, where: map[*slot]int64{}, most: int(size / piece), reads: map[any]int64{}, reach: min(48<<20, size/4), resets: map[int]bool{}}, nil
}

// reading notes where a reader is, offset in the whole torrent; -1 when it closes.
func (w *window) reading(who any, offset int64) {
	w.small.Lock()
	defer w.small.Unlock()
	if offset < 0 {
		delete(w.reads, who)
	} else {
		w.reads[who] = offset
	}
}

func (w *window) needed(piece int) bool {
	a, b := int64(piece)*w.size, int64(piece+1)*w.size
	for _, r := range w.reads {
		if b > r-backKept && a < r+w.reach+w.size {
			return true
		}
	}
	return false
}

// place gives the slot of a piece, and with make a new one.
func (w *window) place(piece int, make_ bool, blocks int) *slot {
	w.mu.RLock()
	s := w.at[piece]
	w.mu.RUnlock()
	if s != nil || !make_ {
		return s
	}
	w.mu.Lock()
	var gone *slot
	var old int
	var part bool
	s = w.at[piece]
	if s == nil && !w.closed {
		w.small.Lock()
		if len(w.slots) >= w.most {
			for _, x := range w.slots {
				if !w.needed(x.piece) && (gone == nil || x.used < gone.used) {
					gone = x
				}
			}
		}
		if s = gone; s != nil {
			old, part = s.piece, !s.done
			delete(w.at, old)
			if part {
				w.resets[old] = true
			}
		} else { // the first ones, or everything is needed just now
			s = &slot{}
			w.where[s] = int64(len(w.slots)) * w.size
			w.slots = append(w.slots, s)
		}
		w.clock++
		*s = slot{piece: piece, have: make([]bool, blocks), used: w.clock}
		w.at[piece] = s
		w.small.Unlock()
	}
	w.mu.Unlock()
	if gone != nil && w.thrown != nil {
		w.thrown(old, part)
	}
	return s
}

type windowPiece struct {
	w      *window
	index  int
	length int64
}

func (p windowPiece) blocks() int { return int((p.length + blockSize - 1) / blockSize) }

func (p windowPiece) WriteAt(b []byte, off int64) (int, error) {
	for try := 0; try < 3; try++ {
		if p.w.place(p.index, true, p.blocks()) == nil {
			return 0, os.ErrClosed
		}
		p.w.mu.RLock()
		s := p.w.at[p.index]
		if s == nil { // lost again between the two lines
			p.w.mu.RUnlock()
			continue
		}
		n, err := p.w.f.WriteAt(b, p.w.where[s]+off)
		if err == nil {
			p.w.small.Lock()
			for i := off / blockSize; i*blockSize < off+int64(n); i++ {
				if i*blockSize >= off && min((i+1)*blockSize, p.length) <= off+int64(n) {
					s.have[i] = true
				}
			}
			p.w.clock++
			s.used = p.w.clock
			p.w.small.Unlock()
		}
		p.w.mu.RUnlock()
		return n, err
	}
	return 0, errGone
}

func (p windowPiece) ReadAt(b []byte, off int64) (int, error) {
	if off >= p.length {
		return 0, io.EOF
	}
	short := false
	if int64(len(b)) > p.length-off {
		b, short = b[:p.length-off], true
	}
	p.w.mu.RLock()
	defer p.w.mu.RUnlock()
	s := p.w.at[p.index]
	if s == nil {
		return 0, errGone
	}
	p.w.small.Lock()
	end := off
	for i := off / blockSize; i < int64(len(s.have)) && s.have[i] && end < off+int64(len(b)); i++ {
		end = (i + 1) * blockSize
	}
	p.w.clock++
	s.used = p.w.clock
	p.w.small.Unlock()
	if end <= off {
		return 0, errGone // never bytes that did not come from the torrent
	}
	want := min(int64(len(b)), end-off)
	n, err := p.w.f.ReadAt(b[:want], p.w.where[s]+off)
	if err == nil && n < len(b) {
		err = errGone
	} else if err == nil && short {
		err = io.EOF
	}
	return n, err
}

func (p windowPiece) mark(done bool) error {
	p.w.mu.RLock()
	defer p.w.mu.RUnlock()
	p.w.small.Lock()
	defer p.w.small.Unlock()
	s := p.w.at[p.index]
	if s == nil {
		if done {
			return errGone
		}
		return nil
	}
	s.done = done
	return nil
}

func (p windowPiece) MarkComplete() error    { return p.mark(true) }
func (p windowPiece) MarkNotComplete() error { return p.mark(false) }

func (p windowPiece) Completion() storage.Completion {
	p.w.mu.RLock()
	defer p.w.mu.RUnlock()
	p.w.small.Lock()
	defer p.w.small.Unlock()
	s := p.w.at[p.index]
	return storage.Completion{Ok: true, Complete: p.w.resets[p.index] || (s != nil && s.done)}
}

func (w *window) close() error {
	w.mu.Lock()
	defer w.mu.Unlock()
	if w.closed {
		return nil
	}
	w.closed = true
	w.at = map[int]*slot{}
	return w.f.Close()
}

// forget tells the library that a piece is not here any more. Of a piece that was only begun the library remembers which blocks
// came, and it has no way to take that back except when the piece is complete. So for a moment it is called complete.
func (w *window) forget(t *torrent.Torrent, piece int, part bool) {
	if part {
		t.Piece(piece).UpdateCompletion()
		w.small.Lock()
		delete(w.resets, piece)
		w.small.Unlock()
	}
	t.Piece(piece).UpdateCompletion()
}

// room is the storage of a video that is watched. Only when the list of files is here can it tell whether the video fits.
type room struct {
	storage.ClientImplCloser
	dir             string
	free            int64
	season, episode int
	mu              sync.Mutex
	win             *window
	tooSmall        bool
}

func newRoom(dir string, free int64, season, episode int) *room {
	return &room{ClientImplCloser: storage.NewFileWithCompletion(dir, storage.NewMapPieceCompletion()), dir: dir, free: free, season: season, episode: episode}
}

func (r *room) window() *window {
	r.mu.Lock()
	defer r.mu.Unlock()
	return r.win
}

func (r *room) OpenTorrent(ctx context.Context, info *metainfo.Info, hash metainfo.Hash) (storage.TorrentImpl, error) {
	var list []entry
	for _, f := range info.UpvertedFiles() {
		p := info.BestName()
		if path := f.BestPath(); len(path) > 0 {
			p = filepath.ToSlash(filepath.Join(path...))
		}
		list = append(list, entry{p, f.Length})
	}
	i := pick(list, r.season, r.episode)
	if r.free <= 0 || i < 0 || r.free >= list[i].size+200_000_000 {
		return r.ClientImplCloser.OpenTorrent(ctx, info, hash)
	}
	r.mu.Lock()
	defer r.mu.Unlock()
	size := windowSize(r.free, info.PieceLength)
	if size == 0 {
		r.tooSmall = true
		return r.ClientImplCloser.OpenTorrent(ctx, info, hash)
	}
	w, err := newWindow(r.dir, info.PieceLength, size)
	if err != nil {
		return storage.TorrentImpl{}, err
	}
	r.win = w
	logf("watch: %d MB do not fit in %d MB, keeps %d pieces of %d KB", list[i].size>>20, r.free>>20, w.most, w.size>>10)
	return storage.TorrentImpl{
		PieceWithHash: func(p metainfo.Piece, _ g.Option[[]byte]) storage.PieceImpl {
			return windowPiece{w, p.Index(), p.Length()}
		},
		Close: w.close,
	}, nil
}

// serve connects the storage with its torrent.
func (r *room) serve(t *torrent.Torrent) {
	w := r.window()
	if w == nil {
		return
	}
	type gone struct {
		piece int
		part  bool
	}
	q := make(chan gone, 4096)
	w.mu.Lock()
	w.thrown = func(p int, part bool) {
		select {
		case q <- gone{p, part}:
		default: // it is found out when somebody wants to read it
		}
	}
	w.mu.Unlock()
	go func() {
		for {
			select {
			case g := <-q:
				w.forget(t, g.piece, g.part)
			case <-t.Closed():
				return
			}
		}
	}()
	go func() { // for the log
		for {
			select {
			case <-time.After(5 * time.Minute):
				w.small.Lock()
				n := len(w.slots)
				w.small.Unlock()
				logf("watch: %d of %d places used", n, w.most)
			case <-t.Closed():
				return
			}
		}
	}()
}
