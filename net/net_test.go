package main

import (
	"bufio"
	"bytes"
	"context"
	"crypto/rand"
	"encoding/base64"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/netip"
	"net/url"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/anacrolix/torrent"
	"github.com/anacrolix/torrent/bencode"
	"github.com/anacrolix/torrent/metainfo"
	"golang.org/x/crypto/curve25519"
	"golang.org/x/net/dns/dnsmessage"
	"golang.zx2c4.com/wireguard/conn"
	"golang.zx2c4.com/wireguard/device"
	"golang.zx2c4.com/wireguard/tun/netstack"
)

func TestPick(t *testing.T) {
	f := []entry{{"Show/Show.S01E03.mkv", 5}, {"Show/Show.S01E13.mkv", 9}, {"Show/Show.S01E01.mkv", 7}, {"Show/readme.txt", 99}}
	for _, c := range [][3]int{{1, 3, 0}, {1, 1, 2}, {0, 0, 1}, {1, 7, -1}} {
		if g := pick(f, c[0], c[1]); g != c[2] {
			t.Errorf("S%dE%d: got %d want %d", c[0], c[1], g, c[2])
		}
	}
	if g := pick([]entry{{"a/01 - x.avi", 5}, {"a/02 - y.avi", 4}}, 1, 2); g != 1 {
		t.Error("loose episode", g)
	}
	if g := pick([]entry{{"a.exe", 5}}, 0, 0); g != -1 {
		t.Error("no video", g)
	}
}

func pair() (priv, pub []byte) {
	priv = make([]byte, 32)
	rand.Read(priv)
	pub, _ = curve25519.X25519(priv, curve25519.Basepoint)
	return
}

func TestBadConfigs(t *testing.T) {
	k := base64.StdEncoding.EncodeToString(make([]byte, 32))
	for _, s := range []string{"", "hello", "[Interface]\nPrivateKey = x\nAddress=10.0.0.2/32", "[Interface]\nPrivateKey=" + k + "\nAddress=10.0.0.2/32", "[Interface]\nPrivateKey=" + k + "\nAddress=10.0.0.2/32\n[Peer]\nPublicKey=" + k} {
		if _, err := parseWG(s); err == nil {
			t.Errorf("accepted: %q", s)
		}
	}
	c, err := parseWG("\ufeff[Interface]\r\nPrivateKey = " + k + "\r\nAddress = 10.0.0.2/32, fd00::2/128\r\nDNS = 10.0.0.1 # home\r\nPostUp = rm -rf /\r\n\r\n[Peer]\r\nPublicKey = " + k + "\r\nAllowedIPs = 0.0.0.0/0,::/0\r\nEndpoint = [2001:db8::1]:51820\r\n")
	if err != nil || len(c.address) != 2 || c.dns[0] != "10.0.0.1" || len(c.peers) != 1 {
		t.Fatal(err, c)
	}
}

// helper starts the real program, as the apps do.
type helper struct {
	cmd         *exec.Cmd
	base, token string
	proxy       int
	in          io.WriteCloser
}

func start(t *testing.T, cfg Config) (*helper, string) {
	t.Helper()
	bin := filepath.Join(t.TempDir(), "cinescout-net.exe")
	if out, err := exec.Command("go", "build", "-o", bin, ".").CombinedOutput(); err != nil {
		t.Fatal(string(out))
	}
	cfg.Token = "0123456789abcdef0123"
	cfg.Data = t.TempDir()
	args := []string{bin}
	if log := os.Getenv("CINESCOUT_STRACE"); log != "" {
		args = []string{"strace", "-f", "-o", log, "-e", "trace=connect,sendto,sendmsg,sendmmsg,bind", bin}
	}
	h := &helper{cmd: exec.Command(args[0], args[1:]...), token: cfg.Token}
	h.in, _ = h.cmd.StdinPipe()
	out, _ := h.cmd.StdoutPipe()
	if err := h.cmd.Start(); err != nil {
		t.Fatal(err)
	}
	b, _ := json.Marshal(cfg)
	h.in.Write(append(b, '\n'))
	line, _ := bufio.NewReader(out).ReadBytes('\n')
	var r struct {
		Port, ProxyPort int
		Error           string
	}
	json.Unmarshal(line, &r)
	h.base = fmt.Sprintf("http://127.0.0.1:%d/%s", r.Port, cfg.Token)
	h.proxy = r.ProxyPort
	t.Cleanup(func() { h.in.Close(); h.cmd.Wait() })
	return h, r.Error
}

func get(t *testing.T, u string) (int, string) {
	t.Helper()
	r, err := http.Get(u)
	if err != nil {
		t.Fatal(err)
	}
	defer r.Body.Close()
	b, _ := io.ReadAll(r.Body)
	return r.StatusCode, string(b)
}

// TestEverythingGoesThroughWireGuard builds a VPN server whose world exists only inside the tunnel:
// a name server, a web page, a tracker and another torrent program. Whatever arrives came through it.
func TestEverythingGoesThroughWireGuard(t *testing.T) {
	sPriv, sPub := pair()
	cPriv, cPub := pair()
	home := netip.MustParseAddr("10.9.0.1")
	dev, stack, err := netstack.CreateNetTUN([]netip.Addr{home}, nil, 1420)
	if err != nil {
		t.Fatal(err)
	}
	u, _ := net.ListenPacket("udp4", "127.0.0.1:0")
	port := u.LocalAddr().(*net.UDPAddr).Port
	u.Close()
	srv := device.NewDevice(dev, conn.NewDefaultBind(), device.NewLogger(device.LogLevelSilent, ""))
	if err := srv.IpcSet(fmt.Sprintf("private_key=%x\nlisten_port=%d\npublic_key=%x\nallowed_ip=10.9.0.2/32\n", sPriv, port, cPub)); err != nil {
		t.Fatal(err)
	}
	srv.Up()

	var mu sync.Mutex
	asked := map[string]bool{}
	dns, err := stack.ListenUDPAddrPort(netip.AddrPortFrom(home, 53))
	if err != nil {
		t.Fatal(err)
	}
	go func() {
		b := make([]byte, 1500)
		for {
			n, from, err := dns.ReadFrom(b)
			if err != nil {
				return
			}
			var m dnsmessage.Message
			if m.Unpack(b[:n]) != nil || len(m.Questions) == 0 {
				continue
			}
			q := m.Questions[0]
			name := strings.TrimSuffix(q.Name.String(), ".")
			mu.Lock()
			asked[name] = true
			mu.Unlock()
			m.Response, m.Additionals = true, nil
			if strings.HasSuffix(name, "tunnel.test") {
				if q.Type == dnsmessage.TypeA {
					m.Answers = []dnsmessage.Resource{{Header: dnsmessage.ResourceHeader{Name: q.Name, Class: q.Class, TTL: 60}, Body: &dnsmessage.AResource{A: home.As4()}}}
				}
			} else {
				m.RCode = dnsmessage.RCodeNameError
			}
			o, _ := m.Pack()
			dns.WriteTo(o, from)
		}
	}()

	// the other torrent program
	video := make([]byte, 9_876_543)
	rand.Read(video)
	seedDir := t.TempDir()
	os.MkdirAll(filepath.Join(seedDir, "Film"), 0o755)
	os.WriteFile(filepath.Join(seedDir, "Film", "film.mkv"), video, 0o644)
	os.WriteFile(filepath.Join(seedDir, "Film", "info.txt"), []byte("hello"), 0o644)
	info := metainfo.Info{PieceLength: 256 << 10}
	if err := info.BuildFromFilePath(filepath.Join(seedDir, "Film")); err != nil {
		t.Fatal(err)
	}
	ib, _ := bencode.Marshal(info)
	mi := &metainfo.MetaInfo{InfoBytes: ib}
	sc := torrent.NewDefaultClientConfig()
	sc.DataDir, sc.Seed, sc.NoDHT, sc.DisableTCP, sc.DisableUTP, sc.DisableTrackers, sc.NoDefaultPortForwarding, sc.DisableWebtorrent = seedDir, true, true, true, true, true, true, true
	seeder, err := torrent.NewClient(sc)
	if err != nil {
		t.Fatal(err)
	}
	defer seeder.Close()
	tl, err := stack.ListenTCPAddrPort(netip.AddrPortFrom(home, 7000))
	if err != nil {
		t.Fatal(err)
	}
	seeder.AddListener(tl)
	st, _ := seeder.AddTorrent(mi)
	st.VerifyData()

	web, err := stack.ListenTCPAddrPort(netip.AddrPortFrom(home, 80))
	if err != nil {
		t.Fatal(err)
	}
	mux := http.NewServeMux()
	mux.HandleFunc("/hello", func(w http.ResponseWriter, r *http.Request) { io.WriteString(w, "inside "+r.RemoteAddr) })
	mux.HandleFunc("/jump", func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Location", "magnet:?x")
		w.WriteHeader(302)
	})
	mux.HandleFunc("/announce", func(w http.ResponseWriter, r *http.Request) {
		b, _ := bencode.Marshal(map[string]any{"interval": 60, "peers": string([]byte{10, 9, 0, 1, 7000 >> 8, 7000 & 255})})
		w.Write(b)
	})
	go http.Serve(web, mux)

	conf := fmt.Sprintf("[Interface]\nPrivateKey = %s\nAddress = 10.9.0.2/32\nDNS = 10.9.0.1\n\n[Peer]\nPublicKey = %s\nAllowedIPs = 0.0.0.0/0\nEndpoint = 127.0.0.1:%d\n",
		base64.StdEncoding.EncodeToString(cPriv), base64.StdEncoding.EncodeToString(sPub), port)
	h, e := start(t, Config{Mode: "wireguard", WireGuard: conf})
	if e != "" {
		t.Fatal(e)
	}

	// page, redirect and wrong token
	if c, b := get(t, h.base+"/fetch?url="+url.QueryEscape("http://www.tunnel.test/hello")); c != 200 || !strings.HasPrefix(b, "inside 10.9.0.2:") {
		t.Fatal(c, b)
	}
	stay := &http.Client{CheckRedirect: func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }}
	if r, err := stay.Get(h.base + "/fetch?follow=0&url=" + url.QueryEscape("http://www.tunnel.test/jump")); err != nil || r.StatusCode != 302 || r.Header.Get("Location") != "magnet:?x" {
		t.Fatal("redirect", err, r)
	}
	if c, _ := get(t, strings.Replace(h.base, h.token, "wrong", 1)+"/status"); c != 404 {
		t.Fatal("token not checked", c)
	}
	if _, b := get(t, h.base+"/status"); !strings.Contains(b, `"up":true`) {
		t.Fatal(b)
	}

	// Prowlarr's way: proxy with a password, for http and for CONNECT
	via := func(user *url.Userinfo) *http.Client {
		return &http.Client{Transport: &http.Transport{Proxy: http.ProxyURL(&url.URL{Scheme: "http", User: user, Host: fmt.Sprintf("127.0.0.1:%d", h.proxy)})}, Timeout: 20 * time.Second}
	}
	r, err := via(url.UserPassword("cinescout", h.token)).Get("http://proxy.tunnel.test/hello")
	if err != nil || r.StatusCode != 200 {
		t.Fatal(err, r)
	}
	r, err = via(nil).Get("http://proxy.tunnel.test/hello")
	if err != nil || r.StatusCode != 407 {
		t.Fatal("proxy without password", err, r)
	}
	pc, _ := net.Dial("tcp", fmt.Sprintf("127.0.0.1:%d", h.proxy))
	fmt.Fprintf(pc, "CONNECT connect.tunnel.test:80 HTTP/1.1\r\nHost: connect.tunnel.test:80\r\nProxy-Authorization: Basic %s\r\n\r\n", base64.StdEncoding.EncodeToString([]byte("x:"+h.token)))
	pr := bufio.NewReader(pc)
	if l, _ := pr.ReadString('\n'); !strings.Contains(l, "200") {
		t.Fatal("CONNECT", l)
	}
	pr.ReadString('\n')
	fmt.Fprintf(pc, "GET /hello HTTP/1.0\r\n\r\n")
	if rest, _ := io.ReadAll(pr); !bytes.Contains(rest, []byte("inside 10.9.0.2")) {
		t.Fatal("CONNECT body", string(rest))
	}

	// a magnet link that is known only to the tracker inside; the udp tracker checks the name lookup
	mag := "magnet:?xt=urn:btih:" + hex.EncodeToString(mi.HashInfoBytes().Bytes()) + "&tr=" + url.QueryEscape("http://tracker.tunnel.test/announce") + "&tr=" + url.QueryEscape("udp://udptracker.tunnel.test:1337/announce")
	body, _ := json.Marshal(map[string]any{"magnet": mag})
	ctx, cancel := context.WithTimeout(context.Background(), 90*time.Second)
	defer cancel()
	q, _ := http.NewRequestWithContext(ctx, "POST", h.base+"/open", bytes.NewReader(body))
	resp, err := http.DefaultClient.Do(q)
	if err != nil {
		t.Fatal(err)
	}
	var o struct{ File, Path, Error string }
	json.NewDecoder(resp.Body).Decode(&o)
	if o.File != "film.mkv" {
		t.Fatal(o)
	}
	root := strings.TrimSuffix(h.base, "/"+h.token)
	q, _ = http.NewRequestWithContext(ctx, "GET", root+o.Path, nil)
	q.Header.Set("Range", fmt.Sprintf("bytes=%d-", len(video)-70000))
	resp, err = http.DefaultClient.Do(q)
	if err != nil || resp.StatusCode != 206 {
		t.Fatal(err, resp)
	}
	if b, _ := io.ReadAll(resp.Body); !bytes.Equal(b, video[len(video)-70000:]) {
		t.Fatal("end of file differs")
	}
	if _, b := get(t, root+o.Path); b != string(video) {
		t.Fatal("video differs")
	}
	if _, b := get(t, h.base+"/stats"); !strings.Contains(b, `"percent":100`) {
		t.Fatal(b)
	}
	http.Post(h.base+"/stop", "", nil)
	mu.Lock()
	for _, n := range []string{"www.tunnel.test", "proxy.tunnel.test", "connect.tunnel.test", "tracker.tunnel.test", "udptracker.tunnel.test"} {
		if !asked[n] {
			t.Errorf("%s was not asked inside the tunnel", n)
		}
	}
	mu.Unlock()

	// kill switch: the VPN server is gone, so nothing may work, not even a page on this computer
	srv.Close()
	l, _ := net.Listen("tcp4", "127.0.0.1:0")
	defer l.Close()
	go http.Serve(l, http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) { t.Error("traffic left outside the tunnel") }))
	for _, x := range []string{"http://www.tunnel.test/hello", "http://" + l.Addr().String() + "/"} {
		cx, stop := context.WithTimeout(context.Background(), 4*time.Second)
		q, _ := http.NewRequestWithContext(cx, "GET", h.base+"/fetch?url="+url.QueryEscape(x), nil)
		if r, err := http.DefaultClient.Do(q); err == nil && r.StatusCode == 200 {
			t.Error("still works without VPN:", x)
		}
		stop()
	}
}

func TestChosenInterface(t *testing.T) {
	list, _ := net.Interfaces()
	name := ""
	for _, i := range list {
		if i.Flags&net.FlagLoopback != 0 {
			name = i.Name
		}
	}
	l, _ := net.Listen("tcp4", "127.0.0.1:0")
	defer l.Close()
	go http.Serve(l, http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) { io.WriteString(w, "ok "+r.RemoteAddr) }))
	h, e := start(t, Config{Mode: "interface", Interface: name})
	if e != "" {
		t.Fatal(e)
	}
	if c, b := get(t, h.base+"/fetch?url="+url.QueryEscape("http://"+l.Addr().String()+"/")); c != 200 || !strings.HasPrefix(b, "ok 127.0.0.1") {
		t.Fatal(c, b)
	}
	// the loopback interface leads nowhere else, so the internet must not answer
	if c, b := get(t, h.base+"/fetch?url="+url.QueryEscape("http://1.1.1.1/")); c != 502 {
		t.Fatal("left through another interface", c, b)
	}
	if _, e := start(t, Config{Mode: "interface", Interface: "no such interface"}); e != "interface" {
		t.Fatal("missing interface accepted", e)
	}
}

// TestRealInterface needs the internet (CINESCOUT_ONLINE=1): the card that has it works, another one does not.
func TestRealInterface(t *testing.T) {
	if os.Getenv("CINESCOUT_ONLINE") != "1" {
		t.Skip("offline")
	}
	c, err := net.Dial("udp4", "1.1.1.1:53")
	if err != nil {
		t.Fatal(err)
	}
	mine := c.LocalAddr().(*net.UDPAddr).IP
	c.Close()
	list, _ := net.Interfaces()
	for _, i := range list {
		as, _ := i.Addrs()
		for _, a := range as {
			ip := a.(*net.IPNet).IP
			if ip.To4() == nil || ip.IsLinkLocalUnicast() || i.Flags&net.FlagUp == 0 {
				continue
			}
			h, e := start(t, Config{Mode: "interface", Interface: i.Name})
			if e != "" {
				t.Fatal(i.Name, e)
			}
			code, b := get(t, h.base+"/check")
			t.Log(i.Name, code)
			if ip.Equal(mine) != (code == 200 && strings.Contains(b, `"ip"`)) {
				t.Errorf("%s: %d %s", i.Name, code, b)
			}
		}
	}
}
