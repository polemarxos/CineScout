package main

import (
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"math/rand"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"testing"
	"time"

	"github.com/anacrolix/torrent"
	"github.com/anacrolix/torrent/bencode"
	"github.com/anacrolix/torrent/metainfo"
	"golang.org/x/time/rate"
)

func TestWindowSize(t *testing.T) {
	for _, x := range [][3]int64{{500, 4, 250}, {500, 16, 250}, {200, 4, 100}, {130, 2, 65}, {120, 1, 0}, {500, 64, 0}, {9000, 8, 1024}} {
		if got := windowSize(x[0]<<20, x[1]<<20) + 1<<20 - 1; got>>20 != x[2] {
			t.Errorf("%d MB free, pieces of %d MB: %d, not %d", x[0], x[1], got>>20, x[2])
		}
	}
}

// What was thrown out is never given back as something else, also when only a part of a piece came.
func TestWindowPieces(t *testing.T) {
	w, err := newWindow(t.TempDir(), 32<<10, 3*32<<10)
	if err != nil {
		t.Fatal(err)
	}
	defer w.close()
	w.reach = 0
	var thrown []string
	w.thrown = func(p int, part bool) { thrown = append(thrown, fmt.Sprint(p, part)) }
	block := func(n int) []byte { return bytes.Repeat([]byte{byte(n)}, 16<<10) }
	b := make([]byte, 32<<10)
	for i := 0; i < 4; i++ {
		p := windowPiece{w, i, 32 << 10}
		p.WriteAt(block(i), 0)
		if n, err := p.ReadAt(b, 0); n != 16<<10 || err != errGone || b[5] != byte(i) {
			t.Fatal("half a piece", n, err)
		}
		if i != 1 {
			p.WriteAt(block(i), 16<<10)
			if n, err := p.ReadAt(b, 0); n != 32<<10 || err != nil {
				t.Fatal("a piece", n, err)
			}
			p.MarkComplete()
		}
	}
	first := windowPiece{w, 0, 32 << 10}
	if n, err := first.ReadAt(b, 0); n != 0 || err != errGone || first.Completion().Complete || fmt.Sprint(thrown) != "[0 false]" {
		t.Fatal("thrown out", n, err, thrown)
	}
	w.reading("x", 40<<10) // somebody waits for piece 1, so 2 goes although it is newer
	w.reading("x", -1)
	windowPiece{w, 2, 32 << 10}.ReadAt(b, 0)
	windowPiece{w, 9, 32 << 10}.WriteAt(block(9), 0)
	if fmt.Sprint(thrown) != "[0 false 1 true]" || !(windowPiece{w, 1, 32 << 10}).Completion().Complete {
		t.Fatal(thrown)
	}
	last := windowPiece{w, 11, 20 << 10}
	last.WriteAt(block(1), 0)
	last.WriteAt(block(2)[:4<<10], 16<<10)
	if n, err := last.ReadAt(b, 0); n != 20<<10 || err != io.EOF || b[17<<10] != 2 {
		t.Fatal("short last piece", n, err)
	}
	if len(w.slots) != 3 {
		t.Fatal(len(w.slots))
	}
}

// A video of 200 MB with 150 MB free: it plays to the end, jumps back to what was thrown out, and never uses more than its part.
func TestBigVideoOnASmallDisk(t *testing.T) {
	src := t.TempDir()
	video := make([]byte, 200<<20)
	rand.Read(video)
	os.WriteFile(filepath.Join(src, "film.avi"), video, 0o644)
	info := metainfo.Info{PieceLength: 1 << 20}
	if err := info.BuildFromFilePath(filepath.Join(src, "film.avi")); err != nil {
		t.Fatal(err)
	}
	mi := metainfo.MetaInfo{InfoBytes: bencode.MustMarshal(info)}
	var tor bytes.Buffer
	mi.Write(&tor)
	n := fakeNet{map[string]string{}}
	var peers []string
	for i := 1; i <= 3; i++ {
		sc := torrent.TestingConfig(t)
		sc.DataDir, sc.Seed, sc.NoUpload, sc.MaxAllocPeerRequestDataPerConn = src, true, false, 1<<20
		sc.UploadRateLimiter = rate.NewLimiter(40<<20, 1<<20)
		c, err := torrent.NewClient(sc)
		if err != nil {
			t.Fatal(err)
		}
		defer c.Close()
		st, _ := c.AddTorrent(&mi)
		st.VerifyData()
		ip := fmt.Sprintf("10.1.1.%d", i)
		n.good[ip] = fmt.Sprintf("127.0.0.1:%d", c.LocalPort())
		peers = append(peers, ip+":7000")
	}
	open := func(free int64) (*App, int) {
		a := &App{net: n, jobs: map[string]*Job{}}
		a.cfg.Data, a.cfg.Token = t.TempDir(), "x"
		b, _ := json.Marshal(map[string]any{"torrent": tor.Bytes(), "peers": peers, "free": free})
		rec := httptest.NewRecorder()
		a.open(rec, httptest.NewRequest("POST", "/open", bytes.NewReader(b)))
		return a, rec.Code
	}
	if a, code := open(100 << 20); code != 422 {
		t.Fatal("plays without room", code)
	} else {
		a.stopWatch()
	}
	a, code := open(150 << 20)
	if code != 200 {
		t.Fatal(code)
	}
	defer a.stopWatch()
	win := a.watch.room.window()
	if win == nil {
		t.Fatal("no window")
	}
	srv := httptest.NewServer(http.HandlerFunc(a.video))
	defer srv.Close()
	read := func(from, size int) {
		t.Helper()
		q, _ := http.NewRequest("GET", srv.URL, nil)
		q.Header.Set("Range", fmt.Sprintf("bytes=%d-", from))
		c := &http.Client{Timeout: 90 * time.Second}
		r, err := c.Do(q)
		if err != nil {
			t.Fatal(err)
		}
		defer r.Body.Close()
		b := make([]byte, size)
		if k, err := io.ReadFull(r.Body, b); err != nil {
			t.Fatalf("from %d MB: %d of %d, %v", from>>20, k, size, err)
		}
		if !bytes.Equal(b, video[from:from+size]) {
			t.Fatalf("from %d MB: other bytes", from>>20)
		}
	}
	size := func() int64 {
		var sum int64
		filepath.Walk(a.watch.dir, func(_ string, i os.FileInfo, _ error) error {
			if i != nil && !i.IsDir() {
				sum += i.Size()
			}
			return nil
		})
		return sum
	}
	read(0, len(video))
	read(0, 30<<20)
	r := rand.New(rand.NewSource(3))
	for i := 0; i < 60; i++ { // short looks everywhere leave many pieces that only began
		read(r.Intn(len(video)-3<<20), 200<<10+r.Intn(2<<20))
	}
	read(100<<20, 100<<20)
	if got := size(); got > 80<<20 || got < 50<<20 {
		t.Fatalf("uses %d MB", got>>20)
	}
}
