package main

import (
	"bytes"
	"context"
	"encoding/binary"
	"encoding/json"
	"fmt"
	"io"
	"log/slog"
	"net"
	"net/http"
	"net/netip"
	"net/url"
	"path"
	"path/filepath"
	"regexp"
	"sort"
	"strconv"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"github.com/anacrolix/dht/v2"
	"github.com/anacrolix/go-utp"
	"github.com/anacrolix/log"
	"github.com/anacrolix/torrent"
	"github.com/anacrolix/torrent/metainfo"
	pp "github.com/anacrolix/torrent/peer_protocol"
	"github.com/anacrolix/torrent/storage"
	"golang.org/x/time/rate"
)

// Watch is one torrent that is being watched. Its files are deleted when it stops.
type Watch struct {
	id      string
	dir     string
	client  *torrent.Client
	dht     *dht.Server
	tor     atomic.Pointer[torrent.Torrent]
	file    atomic.Pointer[torrent.File]
	ask     atomic.Pointer[openRequest]
	last    int64
	lastAt  time.Time
	noted   time.Time
	speed   int64
	closers []io.Closer
	seen    seenAs
	first   sync.Once
	room    *room
	pausing atomic.Bool
	still   atomic.Bool  // the picture stands still, so more is collected before it goes on
	length  atomic.Int64 // seconds, 0 while unknown
	speedy  *rate.Limiter
}

// seenAs keeps under which address the other people of a torrent see this computer. They say it
// themselves when a connection opens, so it is proof and not a guess. One of them may lie, so the
// address that most of them say counts.
type seenAs struct {
	mu  sync.Mutex
	all map[string]int
}

func (s *seenAs) add(ip net.IP) {
	a, ok := netip.AddrFromSlice(ip)
	if a = a.Unmap(); !ok || a.IsUnspecified() {
		return
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	if s.all == nil {
		s.all = map[string]int{}
	}
	if _, old := s.all[a.String()]; old || len(s.all) < 200 {
		s.all[a.String()]++
	}
}

// top is the address, how many said it, and other addresses that at least three of them said.
func (s *seenAs) top() (ip string, by int, others []string) {
	s.mu.Lock()
	defer s.mu.Unlock()
	for a, n := range s.all {
		if n > by || (n == by && a < ip) {
			ip, by = a, n
		}
	}
	for a, n := range s.all {
		if a != ip && n >= 3 {
			others = append(others, a)
		}
	}
	sort.Strings(others)
	return
}

type openRequest struct {
	Magnet  string   `json:"magnet"`
	Torrent []byte   `json:"torrent"` // base64 in JSON
	Season  int      `json:"season"`
	Episode int      `json:"episode"`
	Free    int64    `json:"free"` // free bytes on the disk, 0 = unknown
	Peers   []string `json:"peers"`
	Titles  []string `json:"titles"`  // of the movie, to see whether the video can be it
	Minutes int64    `json:"minutes"` // how long the movie is, 0 = unknown, -1 = don't look
	Folder  string   `json:"folder"`  // where the video is kept meanwhile, "" = the usual place
}

type peerDialer struct{ n Network }

func (d peerDialer) Dial(ctx context.Context, addr string) (net.Conn, error) {
	return d.n.Dial(ctx, "tcp", addr)
}
func (d peerDialer) DialerNetwork() string { return "tcp" }

// slowStart brings back the settings before 1.10.1. Only the measurement in the tests uses it.
var slowStart = false

// utpDialer reaches people that TCP does not reach. TCP is quicker where both work, so it gets a head start.
type utpDialer struct{ s utp.Socket }

func (d utpDialer) Dial(ctx context.Context, addr string) (net.Conn, error) {
	select {
	case <-time.After(700 * time.Millisecond):
	case <-ctx.Done():
		return nil, ctx.Err()
	}
	return d.s.DialContext(ctx, "udp", addr)
}
func (d utpDialer) DialerNetwork() string { return "udp" }

// addUTP uses one more packet socket of the chosen network, so it can't go another way either.
func (w *Watch) addUTP(n Network) {
	pc, err := n.ListenPacket("udp4", "")
	if err != nil {
		return
	}
	s, err := utp.NewSocketFromPacketConn(pc)
	if err != nil {
		pc.Close()
		return
	}
	w.closers = append(w.closers, s)
	w.client.AddDialer(utpDialer{s})
}

// newWatch opens the torrent program. Without a room the files are kept.
func newWatch(n Network, dir string, r *room) (*Watch, error) {
	w := &Watch{dir: dir, room: r}
	c := torrent.NewDefaultClientConfig()
	c.DataDir = dir
	var files storage.ClientImplCloser
	if files = r; r == nil {
		// What is on the disk is checked again at every start, so a power cut can't leave a damaged video.
		files = storage.NewFileWithCompletion(dir, storage.NewMapPieceCompletion())
	}
	c.DefaultStorage = files
	c.Logger = log.Default.FilterLevel(log.Disabled)
	c.Slogger = slog.New(slog.DiscardHandler)
	w.speedy = rate.NewLimiter(rate.Inf, 1<<20)
	c.DownloadRateLimiter = w.speedy
	c.UploadRateLimiter = rate.NewLimiter(512<<10, 1<<20)
	// Most addresses in a torrent are switched off or behind a router, and each of them holds a place for seconds. With the
	// 25 places of the library only a few people a second are tried. Usual torrent programs also try about 30 a second.
	// More than 60 places made no measurable difference.
	c.EstablishedConnsPerTorrent, c.HalfOpenConnsPerTorrent, c.TotalHalfOpenConns = 60, 60, 60
	c.DialRateLimiter = rate.NewLimiter(30, 30)
	if slowStart {
		c.HalfOpenConnsPerTorrent, c.TotalHalfOpenConns, c.DialRateLimiter = 25, 100, rate.NewLimiter(10, 10)
	}
	c.DisableWebtorrent = true
	c.LocalServiceDiscovery = nil
	c.HTTPProxy = func(*http.Request) (*url.URL, error) { return nil, nil }
	c.HTTPDialContext = n.Dial
	c.TrackerDialContext = n.Dial
	c.TrackerListenPacket = n.ListenPacket
	c.ListenPort = 0
	c.Callbacks.ReadExtendedHandshake = func(_ *torrent.PeerConn, m *pp.ExtendedHandshakeMessage) { w.seen.add(net.IP(m.YourIp)) }
	if !n.Direct() {
		// The library must not open anything by itself.
		c.DisableTCP, c.DisableUTP, c.NoDHT, c.NoDefaultPortForwarding = true, true, true, true
		c.AcceptPeerConnections = false
		c.ListenPacket = n.ListenPacket
	}
	cl, err := torrent.NewClient(c)
	if err != nil {
		if files != nil {
			files.Close()
		}
		return nil, err
	}
	w.client = cl
	if files != nil {
		w.closers = append(w.closers, files)
	}
	if !n.Direct() {
		cl.AddDialer(peerDialer{n})
		if !slowStart {
			w.addUTP(n)
		}
		if pc, err := n.ListenPacket("udp4", ""); err == nil {
			dc := dht.NewDefaultServerConfig()
			dc.Conn = pc
			dc.Logger = log.Default.FilterLevel(log.Disabled)
			dc.StartingNodes = func() ([]dht.Addr, error) { return dht.GlobalBootstrapAddrs("udp4") }
			if s, err := dht.NewServer(dc); err == nil {
				w.dht = s
				cl.AddDhtServer(torrent.AnacrolixDhtServerWrapper{Server: s})
				go s.Bootstrap()
			} else {
				pc.Close()
			}
		}
	}
	return w, nil
}

// shut ends the torrent and leaves its files.
func (w *Watch) shut() {
	if w.room != nil {
		w.room.leave()
	}
	if w.dht != nil {
		w.dht.Close()
	}
	w.client.Close()
	for _, c := range w.closers {
		c.Close()
	}
}

func (w *Watch) close() {
	w.shut()
	removeAll(w.dir)
}

// stopThis ends w only if it is still the one being watched. A viewer that gave up
// must not end the video that was opened after it.
func (a *App) stopThis(w *Watch) {
	a.mu.Lock()
	mine := a.watch == w
	if mine {
		a.watch = nil
	}
	a.mu.Unlock()
	if mine {
		w.close()
	}
}

func (a *App) stopWatch() {
	a.mu.Lock()
	w := a.watch
	a.watch = nil
	a.mu.Unlock()
	if w != nil {
		w.close()
	}
}

var videoExt = map[string]bool{".mkv": true, ".mp4": true, ".avi": true, ".m4v": true, ".mov": true, ".ts": true, ".m2ts": true, ".webm": true, ".wmv": true, ".mpg": true, ".mpeg": true, ".flv": true, ".ogv": true}

type entry struct {
	path string
	size int64
}

// pick finds the file to play: the asked episode, otherwise the biggest video. -1 when there is none.
func pick(files []entry, season, episode int) int {
	var v []int
	for i, f := range files {
		if videoExt[strings.ToLower(path.Ext(f.path))] {
			v = append(v, i)
		}
	}
	if len(v) == 0 {
		return -1
	}
	sort.SliceStable(v, func(a, b int) bool { return files[v[a]].size > files[v[b]].size })
	if len(v) == 1 || episode <= 0 {
		return v[0]
	}
	exact := regexp.MustCompile(fmt.Sprintf(`(?i)(?:^|[^a-z0-9])(?:s0*%d\W?e0*%d|0*%dx0*%d)(?:\D|$)`, season, episode, season, episode))
	for _, i := range v {
		if exact.MatchString(path.Base(files[i].path)) {
			return i
		}
	}
	loose := regexp.MustCompile(fmt.Sprintf(`(?i)(?:^|[^a-z0-9])(?:e|ep|episode)?[ ._-]*0*%d(?:\D|$)`, episode))
	found := -1
	for _, i := range v {
		b := path.Base(files[i].path)
		if loose.MatchString(strings.TrimSuffix(b, path.Ext(b))) {
			if found >= 0 {
				return -1
			}
			found = i
		}
	}
	return found
}

// open waits for the file list, picks the video and answers with the address to play.
func (a *App) open(rw http.ResponseWriter, r *http.Request) {
	var q openRequest
	if json.NewDecoder(io.LimitReader(r.Body, 64<<20)).Decode(&q) != nil {
		reply(rw, 400, map[string]string{"error": "request"})
		return
	}
	a.stopWatch()
	if q.Folder == "" {
		q.Folder = a.cfg.Data
	}
	dir := filepath.Join(q.Folder, fmt.Sprintf("w%d", time.Now().UnixNano()))
	w, err := newWatch(a.net, dir, newRoom(dir, q.Free, q.Season, q.Episode))
	if err != nil {
		reply(rw, 500, map[string]string{"error": "engine", "detail": err.Error()})
		return
	}
	w.id = filepath.Base(w.dir)
	a.mu.Lock()
	before := a.watch
	a.watch = w
	a.mu.Unlock()
	if before != nil { // two opened at the same moment
		before.close()
	}
	bad := func(code string, err error) {
		d := ""
		if err != nil {
			d = err.Error()
		}
		logf("watch: %s %s", code, d)
		a.stopThis(w)
		reply(rw, 422, map[string]string{"error": code, "detail": d})
	}
	var t *torrent.Torrent
	if q.Magnet != "" {
		t, err = w.client.AddMagnet(q.Magnet)
	} else {
		var mi *metainfo.MetaInfo
		if mi, err = metainfo.Load(bytes.NewReader(q.Torrent)); err == nil {
			t, err = w.client.AddTorrent(mi)
		}
	}
	if err != nil {
		bad("torrent", err)
		return
	}
	w.tor.Store(t)
	for _, p := range q.Peers {
		t.AddPeers([]torrent.PeerInfo{{Addr: torrent.StringAddr(p), Trusted: true}})
	}
	select {
	case <-t.GotInfo():
	case <-t.Closed():
		reply(rw, 410, map[string]string{"error": "stopped"})
		return
	case <-r.Context().Done():
		a.stopThis(w)
		return
	}
	var list []entry
	for _, f := range t.Files() {
		list = append(list, entry{f.Path(), f.Length()})
	}
	i := pick(list, q.Season, q.Episode)
	if i < 0 {
		bad("novideo", nil)
		return
	}
	f := t.Files()[i]
	if w.room.tooSmall {
		bad("space", nil)
		return
	}
	w.room.serve(t)
	t.SetOnWriteChunkError(func(err error) { w.notWritten(t, err) })
	w.ask.Store(&openRequest{Season: q.Season, Episode: q.Episode, Titles: q.Titles, Minutes: q.Minutes})
	why := odd(list, i, q.Titles, q.Episode)
	if why != "" {
		logf("watch: this may not be the movie: %s", why)
	}
	w.file.Store(f)
	logf("watch: %d files, plays one of %d MB", len(list), f.Length()>>20)
	if !slowStart {
		go w.index(f)
	}
	name := path.Base(f.Path())
	reply(rw, 200, map[string]any{"id": w.id, "file": name, "length": f.Length(), "odd": why, "path": "/" + a.cfg.Token + "/video/v" + strings.ToLower(path.Ext(name))})
}

// notWritten slows down when a part could not be kept, and then goes on. The library alone would stop for good, and end the video.
func (w *Watch) notWritten(t *torrent.Torrent, err error) {
	if !w.pausing.CompareAndSwap(false, true) {
		return
	}
	defer w.pausing.Store(false)
	logf("watch: a part was not kept: %v, %d MB free", err, roomIn(w.dir)>>20)
	w.speedy.SetLimit(128 << 10)
	defer w.speedy.SetLimit(rate.Inf)
	select {
	case <-time.After(3 * time.Second):
	case <-t.Closed():
	}
}

func (a *App) current() *Watch {
	a.mu.Lock()
	defer a.mu.Unlock()
	return a.watch
}

func (a *App) stats(rw http.ResponseWriter, r *http.Request) {
	if w := a.current(); w != nil {
		if n, _ := strconv.ParseInt(r.URL.Query().Get("length"), 10, 64); n > 0 {
			w.length.Store(n)
		}
		if r.URL.Query().Get("still") == "1" {
			w.still.Store(true)
		}
	}
	res := map[string]any{"speed": 0, "peers": 0, "percent": 0, "file": "", "seen": "", "seenBy": 0, "known": 0, "got": 0, "full": false, "short": false}
	if w := a.current(); w != nil {
		// Only for an app that also sends the titles: the others have no question for it.
		q := w.ask.Load()
		res["short"] = q != nil && len(q.Titles) > 0 && short(w.length.Load(), q.Minutes)
		res["full"] = w.room != nil && w.room.full.Load()
	}
	if w := a.current(); w != nil {
		if t := w.tor.Load(); t != nil {
			s := t.Stats()
			got := s.BytesReadData.Int64()
			a.mu.Lock()
			if d := time.Since(w.lastAt).Seconds(); d >= 0.4 {
				if w.noted.IsZero() || time.Since(w.noted) > 30*time.Second {
					w.noted = time.Now()
					go logf("watch: %d of %d known peers, %d KB/s, %d MB so far", s.ActivePeers, s.TotalPeers, w.speed>>10, got>>20)
				}
				if !w.lastAt.IsZero() {
					w.speed = int64(float64(got-w.last) / d)
				}
				w.last, w.lastAt = got, time.Now()
			}
			res["speed"] = w.speed
			a.mu.Unlock()
			res["peers"], res["known"], res["got"] = s.ActivePeers, s.TotalPeers, got
			res["seen"], res["seenBy"], _ = w.seen.top()
			if f := w.file.Load(); f != nil && f.Length() > 0 {
				res["percent"] = int(f.BytesCompleted() * 100 / f.Length())
				res["file"] = path.Base(f.Path())
			}
		}
	}
	reply(rw, 200, res)
}

// index asks early for the table of contents of the video when it is not at the front. The player needs it before the
// first picture, and otherwise asks for it only after it has read the beginning.
func (w *Watch) index(f *torrent.File) {
	r := f.NewReader()
	defer r.Close()
	r.SetResponsive()
	r.SetReadahead(0)
	at := f.Length() - 256<<10
	switch strings.ToLower(path.Ext(f.Path())) {
	case ".mp4", ".m4v", ".mov":
		if at = moov(r, f.Length()); at < 0 {
			return
		}
	case ".mkv", ".webm":
	default:
		return
	}
	most := int64(32 << 20)
	if win := w.room.window(); win != nil {
		most = win.reach
	}
	if at < 0 || f.Length()-at > most {
		return
	}
	if _, err := r.Seek(at, io.SeekStart); err != nil {
		return
	}
	r.SetReadahead(f.Length() - at)
	io.Copy(io.Discard, r)
}

// moov finds where the table of contents of an mp4 starts, -1 when it is at the front or the file is something else.
func moov(r io.ReadSeeker, length int64) int64 {
	pos := int64(0)
	for range 8 {
		b := make([]byte, 16)
		if _, err := r.Seek(pos, io.SeekStart); err != nil {
			return -1
		}
		if _, err := io.ReadFull(r, b); err != nil {
			return -1
		}
		size, kind := int64(binary.BigEndian.Uint32(b)), string(b[4:8])
		if size == 1 {
			size = int64(binary.BigEndian.Uint64(b[8:]))
		}
		if kind == "moov" || size < 8 || pos+size >= length {
			return -1
		}
		pos += size
		if kind == "mdat" {
			return pos
		}
	}
	return -1
}

// ahead is how much is asked for beyond the place that is read. Pieces of the same rank come in any order, so at the beginning
// and after a jump only the next ones count; the longer it runs, the more is kept in store. Measured with jumps in a slow
// torrent: 48 MB at once let the picture stand still for up to 33 s, 8 MB for about 10 s, and 4 MB for 3 to 7 s.
func ahead(c torrent.ReadaheadContext) int64 {
	return min(48<<20, 4<<20+c.CurrentPos-c.ContiguousReadStartPos)
}

// video serves the file while it downloads. The library fetches first what the player reads.
func (a *App) video(rw http.ResponseWriter, r *http.Request) {
	w := a.current()
	if w == nil || w.file.Load() == nil {
		http.NotFound(rw, r)
		return
	}
	rd := w.file.Load().NewReader()
	defer rd.Close()
	rd.SetContext(r.Context())
	w.first.Do(func() { logf("watch: the player asks for %s", r.Header.Get("Range")) })
	rd.SetResponsive()
	rd.SetReadaheadFunc(ahead)
	if win := w.room.window(); win != nil {
		// Where it reads is known here before it waits, so the piece it waits for is not thrown out.
		start := w.file.Load().Offset()
		defer win.reading(rd, -1)
		rd.SetReadaheadFunc(func(c torrent.ReadaheadContext) int64 {
			win.reading(rd, start+c.CurrentPos)
			return min(win.reach, ahead(c))
		})
	}
	if slowStart {
		rd.SetReadahead(48 << 20)
	}
	rw.Header().Set("Content-Type", "application/octet-stream")
	if slowStart {
		http.ServeContent(rw, r, "", time.Time{}, rd)
		return
	}
	http.ServeContent(rw, r, "", time.Time{}, &store{r: rd, ctx: r.Context(), set: rd.SetContext, now: time.Now, rate: w.rate, still: &w.still, longest: 30 * time.Second})
}

// rate is how many bytes a second of the video has. Until the app knows the length, a usual one is taken.
func (w *Watch) rate() int64 {
	secs := w.length.Load()
	if secs <= 0 {
		if secs = 6000; w.room != nil && w.room.season > 0 {
			secs = 2700
		}
	}
	return max(w.file.Load().Length()/secs, 1)
}
