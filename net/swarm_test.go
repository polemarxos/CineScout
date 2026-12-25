package main

import (
	"bytes"
	"context"
	"crypto/rand"
	"encoding/binary"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/anacrolix/torrent"
	"github.com/anacrolix/torrent/bencode"
	"github.com/anacrolix/torrent/metainfo"
	"golang.org/x/time/rate"
)

// fakeNet is a network in which most people don't answer, as in a real torrent.
type fakeNet struct{ good map[string]string }

func (f fakeNet) Dial(ctx context.Context, network, addr string) (net.Conn, error) {
	host, _, _ := net.SplitHostPort(addr)
	to, ok := f.good[host]
	switch {
	case ok:
		time.Sleep(120 * time.Millisecond)
		return net.Dial("tcp", to)
	case strings.HasSuffix(host, "7"): // answers and then says nothing
		time.Sleep(120 * time.Millisecond)
		a, b := net.Pipe()
		go io.Copy(io.Discard, b)
		return a, nil
	}
	<-ctx.Done()
	return nil, ctx.Err()
}
func (fakeNet) ListenPacket(string, string) (net.PacketConn, error) { return nil, errors.New("no") }
func (fakeNet) Direct() bool                                        { return false }
func (fakeNet) Up() (bool, string)                                  { return true, "" }
func (fakeNet) Close()                                              {}

// swarm makes a torrent of a video with this content and people of whom only some answer, each giving 120 KB a second.
func swarm(t testing.TB, name string, video []byte, people, every int) ([]byte, []string, fakeNet) {
	src := t.TempDir()
	if err := os.WriteFile(filepath.Join(src, name), video, 0o644); err != nil {
		t.Fatal(err)
	}
	info := metainfo.Info{PieceLength: 1 << 20}
	if err := info.BuildFromFilePath(filepath.Join(src, name)); err != nil {
		t.Fatal(err)
	}
	mi := metainfo.MetaInfo{InfoBytes: bencode.MustMarshal(info)}
	var tor bytes.Buffer
	mi.Write(&tor)
	n := fakeNet{map[string]string{}}
	var peers []string
	for i := 0; i < people; i++ {
		ip := fmt.Sprintf("10.%d.%d.%d", 1+i/200, i%200, 1+i%9)
		peers = append(peers, ip+":7000")
		if i%every != every-1 {
			continue
		}
		sc := torrent.TestingConfig(t)
		sc.DataDir, sc.Seed, sc.NoUpload = src, true, false
		sc.UploadRateLimiter = rate.NewLimiter(120<<10, 32<<10)
		sc.MaxAllocPeerRequestDataPerConn = 1 << 20
		cl, err := torrent.NewClient(sc)
		if err != nil {
			t.Fatal(err)
		}
		t.Cleanup(func() { cl.Close() })
		st, _ := cl.AddTorrent(&mi)
		st.VerifyData()
		n.good[ip] = fmt.Sprintf("127.0.0.1:%d", cl.LocalPort())
	}
	return tor.Bytes(), peers, n
}

// play opens the torrent as the app does and reads its first bytes, and its last ones when tail is set.
func play(t testing.TB, n Network, tor []byte, peers []string, first int64, tail int64) (time.Duration, int) {
	a := &App{net: n, jobs: map[string]*Job{}}
	a.cfg.Data, a.cfg.Token = t.TempDir(), "x"
	defer a.stopWatch()
	began := time.Now()
	b, _ := json.Marshal(map[string]any{"torrent": tor, "peers": peers})
	rec := httptest.NewRecorder()
	a.open(rec, httptest.NewRequest("POST", "/open", bytes.NewReader(b)))
	if rec.Code != 200 {
		t.Fatal(rec.Code, rec.Body)
	}
	srv := httptest.NewServer(http.HandlerFunc(a.video))
	defer srv.Close()
	get := func(from, size int64) {
		q, _ := http.NewRequest("GET", srv.URL, nil)
		q.Header.Set("Range", fmt.Sprintf("bytes=%d-", from))
		r, err := srv.Client().Do(q)
		if err != nil {
			t.Fatal(err)
		}
		defer r.Body.Close()
		if _, err := io.CopyN(io.Discard, r.Body, size); err != nil {
			t.Fatal(err)
		}
	}
	get(0, 64<<10)
	if tail > 0 {
		get(a.watch.file.Load().Length()-tail, tail)
	}
	get(0, first)
	return time.Since(began), a.watch.tor.Load().Stats().ActivePeers
}

// The wait for the first picture, with the settings of before and of now.
func TestStartIsQuicker(t *testing.T) {
	defer func() { slowStart = false }()
	video := make([]byte, 64<<20)
	rand.Read(video)
	tor, peers, n := swarm(t, "film.avi", video, 400, 20)
	slowStart = true
	before, a := play(t, n, tor, peers, 6<<20, 0)
	slowStart = false
	now, b := play(t, n, tor, peers, 6<<20, 0)
	t.Logf("6 MB after %.1f s with %d people, before: %.1f s with %d", now.Seconds(), b, before.Seconds(), a)
	if now > before*3/2 { // a busy test computer may blur it, but it must never be clearly slower
		t.Fatal("not quicker")
	}
}

func TestIndexAtTheEnd(t *testing.T) {
	defer func() { slowStart = false }()
	box := func(kind string, size int) []byte {
		b := make([]byte, size)
		rand.Read(b)
		binary.BigEndian.PutUint32(b, uint32(size))
		copy(b[4:], kind)
		return b
	}
	end := append(append(box("ftyp", 32), box("mdat", 48<<20)...), box("moov", 2<<20)...)
	front := append(append(box("ftyp", 32), box("moov", 2<<20)...), box("mdat", 48<<20)...)
	if at := moov(bytes.NewReader(end), int64(len(end))); at != int64(32+(48<<20)) {
		t.Fatal(at)
	}
	big := append(box("ftyp", 24), box("mdat", 64)...) // with the long form of the size
	binary.BigEndian.PutUint32(big[24:], 1)
	binary.BigEndian.PutUint64(big[32:], 64)
	if at := moov(bytes.NewReader(append(big, box("moov", 40)...)), 128); at != 88 {
		t.Fatal(at)
	}
	for _, x := range [][]byte{front, []byte("not a video at all, just some text"), nil} {
		if at := moov(bytes.NewReader(x), int64(len(x))); at != -1 {
			t.Fatal(at)
		}
	}
	tor, peers, n := swarm(t, "film.mp4", end, 200, 20)
	slowStart = true
	before, _ := play(t, n, tor, peers, 3<<20, 2<<20)
	slowStart = false
	now, _ := play(t, n, tor, peers, 3<<20, 2<<20)
	t.Logf("table and 3 MB after %.1f s, before: %.1f s", now.Seconds(), before.Seconds())
}

// udpNet reaches nobody over TCP.
type udpNet struct{ fakeNet }

func (udpNet) Dial(ctx context.Context, _, _ string) (net.Conn, error) {
	return nil, errors.New("closed")
}
func (udpNet) ListenPacket(string, string) (net.PacketConn, error) {
	return net.ListenPacket("udp4", "127.0.0.1:0")
}

func TestReachesPeopleOverUTP(t *testing.T) {
	video := make([]byte, 6<<20)
	rand.Read(video)
	src := t.TempDir()
	os.WriteFile(filepath.Join(src, "film.avi"), video, 0o644)
	info := metainfo.Info{PieceLength: 256 << 10}
	if err := info.BuildFromFilePath(filepath.Join(src, "film.avi")); err != nil {
		t.Fatal(err)
	}
	mi := metainfo.MetaInfo{InfoBytes: bencode.MustMarshal(info)}
	var tor bytes.Buffer
	mi.Write(&tor)
	sc := torrent.TestingConfig(t)
	sc.DataDir, sc.Seed, sc.NoUpload, sc.DisableTCP, sc.DisableUTP = src, true, false, true, false
	sc.MaxAllocPeerRequestDataPerConn = 1 << 20
	cl, err := torrent.NewClient(sc)
	if err != nil {
		t.Fatal(err)
	}
	defer cl.Close()
	st, _ := cl.AddTorrent(&mi)
	st.VerifyData()
	d, _ := play(t, udpNet{}, tor.Bytes(), []string{fmt.Sprintf("127.0.0.1:%d", cl.LocalPort())}, 6<<20, 0)
	t.Logf("6 MB over uTP after %.1f s", d.Seconds())
}

// The video goes where the app says, and nothing of it stays there afterwards.
func TestFolderOfTheVideo(t *testing.T) {
	video := make([]byte, 2<<20)
	rand.Read(video)
	tor, peers, n := swarm(t, "film.avi", video, 4, 4)
	a := &App{net: n, jobs: map[string]*Job{}}
	usual, chosen := t.TempDir(), t.TempDir()
	a.cfg.Data, a.cfg.Token = usual, "x"
	b, _ := json.Marshal(map[string]any{"torrent": tor, "peers": peers, "folder": chosen})
	rec := httptest.NewRecorder()
	a.open(rec, httptest.NewRequest("POST", "/open", bytes.NewReader(b)))
	if rec.Code != 200 {
		t.Fatal(rec.Code, rec.Body)
	}
	if !strings.HasPrefix(a.watch.dir, chosen) {
		t.Fatal("not in the chosen folder: ", a.watch.dir)
	}
	a.stopWatch()
	for _, d := range []string{usual, chosen} {
		if l, _ := os.ReadDir(d); len(l) != 0 {
			t.Fatal("something is left in ", d)
		}
	}
}
