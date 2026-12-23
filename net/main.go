// cinescout-net carries all internet traffic of CineScout: torrents, catalogue, subtitles and
// Prowlarr's searches. It uses the normal connection, one chosen network interface, or a
// WireGuard tunnel that lives inside this program. When the chosen way is down nothing is sent.
package main

import (
	"bufio"
	"context"
	"crypto/subtle"
	"encoding/base64"
	"encoding/json"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/url"
	"os"
	"os/signal"
	"runtime"
	"strings"
	"sync"
	"time"
)

type Config struct {
	Token     string   `json:"token"`     // secret part of every address
	Data      string   `json:"data"`      // folder for what is being watched
	Mode      string   `json:"mode"`      // direct, interface, wireguard
	Interface string   `json:"interface"` // name of the network interface
	DNS       []string `json:"dns"`       // name servers of that interface
	WireGuard string   `json:"wireguard"` // text of a WireGuard .conf file
	ProxyPort int      `json:"proxyPort"` // 0 picks a free port
	Log       string   `json:"log"`       // file for the debug log, "" = none
	Detach    bool     `json:"detach"`    // keep running when the app closes
}

type App struct {
	cfg    Config
	net    Network
	client *http.Client
	mu     sync.Mutex
	watch  *Watch
	jobs   map[string]*Job
}

func fail(code string, err error) {
	out, _ := json.Marshal(map[string]string{"error": code, "detail": err.Error()})
	fmt.Println(string(out))
	os.Exit(1)
}

func main() {
	// Plain reads and writes. Mapping files into memory fails for big films on 32-bit phones,
	// and ends the program when the disk is full.
	os.Setenv("TORRENT_STORAGE_DEFAULT_FILE_IO", "classic")
	in := bufio.NewReaderSize(os.Stdin, 1<<20)
	line, err := in.ReadBytes('\n')
	var cfg Config
	if err != nil || json.Unmarshal(line, &cfg) != nil || len(cfg.Token) < 16 {
		fail("config", fmt.Errorf("bad start message"))
	}
	openLog(cfg.Log)
	logf("start: mode %q, interface %q, %s/%s, detached %v", cfg.Mode, cfg.Interface, runtime.GOOS, runtime.GOARCH, cfg.Detach)
	n, code, err := NewNetwork(cfg)
	if err != nil {
		logf("network did not start: %s: %v", code, err)
		fail(code, err)
	}
	a := &App{cfg: cfg, net: n, jobs: map[string]*Job{}}
	a.client = &http.Client{Transport: a.transport(), Timeout: 10 * time.Minute}

	control, err := net.Listen("tcp4", "127.0.0.1:0")
	if err != nil {
		fail("listen", err)
	}
	proxy, err := net.Listen("tcp4", fmt.Sprintf("127.0.0.1:%d", cfg.ProxyPort))
	if err != nil {
		if proxy, err = net.Listen("tcp4", "127.0.0.1:0"); err != nil {
			fail("listen", err)
		}
	}
	go http.Serve(proxy, http.HandlerFunc(a.proxy))
	go http.Serve(control, a.routes())
	out, _ := json.Marshal(map[string]int{"port": port(control), "proxyPort": port(proxy)})
	fmt.Println(string(out))

	end := make(chan os.Signal, 1)
	signal.Notify(end, os.Interrupt)
	if !cfg.Detach {
		go func() { io.Copy(io.Discard, in); end <- os.Interrupt }()
	}
	<-end
	logf("end")
	a.quit()
}

func (a *App) quit() {
	a.stopJobs()
	a.stopWatch()
	a.net.Close()
	os.Exit(0)
}

func port(l net.Listener) int { return l.Addr().(*net.TCPAddr).Port }

// dial notes the addresses that can't be reached.
func (a *App) dial(ctx context.Context, network, addr string) (net.Conn, error) {
	c, err := a.net.Dial(ctx, network, addr)
	if err != nil {
		logSome(addr, "no connection to %s: %v", addr, err)
	}
	return c, err
}

func (a *App) transport() *http.Transport {
	return &http.Transport{Proxy: nil, DialContext: a.dial, ForceAttemptHTTP2: true, MaxIdleConnsPerHost: 6,
		IdleConnTimeout: time.Minute, TLSHandshakeTimeout: 15 * time.Second, ResponseHeaderTimeout: 150 * time.Second}
}

func reply(w http.ResponseWriter, code int, v any) {
	w.Header().Set("Content-Type", "application/json")
	w.WriteHeader(code)
	json.NewEncoder(w).Encode(v)
}

func (a *App) routes() http.Handler {
	m := http.NewServeMux()
	p := "/" + a.cfg.Token
	m.HandleFunc("GET "+p+"/status", func(w http.ResponseWriter, r *http.Request) {
		up, detail := a.net.Up()
		reply(w, 200, map[string]any{"mode": a.cfg.Mode, "up": up, "detail": detail})
	})
	m.HandleFunc("GET "+p+"/check", a.check)
	m.HandleFunc(p+"/fetch", a.fetch)
	m.HandleFunc("POST "+p+"/open", a.open)
	m.HandleFunc("GET "+p+"/stats", a.stats)
	m.HandleFunc("GET "+p+"/subs", a.subs)
	m.HandleFunc("GET "+p+"/tvs", a.tvs)
	m.HandleFunc("GET "+p+"/video/{name}", a.video)
	m.HandleFunc("POST "+p+"/stop", func(w http.ResponseWriter, r *http.Request) {
		// With an id only that video ends, not one that was opened meanwhile.
		if id := r.URL.Query().Get("id"); id == "" {
			a.stopWatch()
		} else if c := a.current(); c != nil && c.id == id {
			a.stopThis(c)
		}
		reply(w, 200, map[string]bool{"ok": true})
	})
	m.HandleFunc("POST "+p+"/add", a.add)
	m.HandleFunc("GET "+p+"/jobs", a.list)
	m.HandleFunc("POST "+p+"/drop", a.drop)
	m.HandleFunc("POST "+p+"/quit", func(w http.ResponseWriter, r *http.Request) {
		reply(w, 200, map[string]bool{"ok": true})
		go func() { time.Sleep(100 * time.Millisecond); a.quit() }()
	})
	return m
}

// check asks a public page which address the world sees, through the chosen way.
func (a *App) check(w http.ResponseWriter, r *http.Request) {
	ctx, cancel := context.WithTimeout(r.Context(), 25*time.Second)
	defer cancel()
	q, _ := http.NewRequestWithContext(ctx, "GET", "https://www.cloudflare.com/cdn-cgi/trace", nil)
	resp, err := a.client.Do(q)
	if err != nil {
		reply(w, 502, map[string]string{"error": err.Error()})
		return
	}
	defer resp.Body.Close()
	res := map[string]string{}
	s := bufio.NewScanner(io.LimitReader(resp.Body, 8192))
	for s.Scan() {
		if k, v, ok := strings.Cut(s.Text(), "="); ok && (k == "ip" || k == "loc") {
			res[k] = v
		}
	}
	reply(w, 200, res)
}

// fetch loads a page for the phone app, or sends a request to a Prowlarr that is out on the internet.
// follow=0 hands redirects back.
func (a *App) fetch(w http.ResponseWriter, r *http.Request) {
	u, err := url.Parse(r.URL.Query().Get("url"))
	if err != nil || (u.Scheme != "http" && u.Scheme != "https") {
		http.Error(w, "bad address", 400)
		return
	}
	var body io.Reader
	if r.Method == http.MethodPost {
		body = io.LimitReader(r.Body, 1<<20)
	}
	q, err := http.NewRequestWithContext(r.Context(), r.Method, u.String(), body)
	if err != nil {
		http.Error(w, "bad address", 400)
		return
	}
	for _, h := range []string{"X-Api-Key", "Content-Type"} {
		if v := r.Header.Get(h); v != "" {
			q.Header.Set(h, v)
		}
	}
	c := *a.client
	if r.URL.Query().Get("follow") == "0" {
		c.CheckRedirect = func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }
	}
	resp, err := c.Do(q)
	if err != nil {
		http.Error(w, err.Error(), 502)
		return
	}
	defer resp.Body.Close()
	for _, h := range []string{"Content-Type", "Location", "Cache-Control"} {
		if v := resp.Header.Get(h); v != "" {
			w.Header().Set(h, v)
		}
	}
	if resp.ContentLength >= 0 {
		w.Header().Set("Content-Length", fmt.Sprint(resp.ContentLength))
	}
	w.WriteHeader(resp.StatusCode)
	io.Copy(w, resp.Body)
}

// proxy is a small HTTP proxy for Prowlarr. The password is the token.
func (a *App) proxy(w http.ResponseWriter, r *http.Request) {
	pass := ""
	if b, err := base64.StdEncoding.DecodeString(strings.TrimPrefix(r.Header.Get("Proxy-Authorization"), "Basic ")); err == nil {
		_, pass, _ = strings.Cut(string(b), ":")
	}
	if subtle.ConstantTimeCompare([]byte(pass), []byte(a.cfg.Token)) != 1 {
		w.Header().Set("Proxy-Authenticate", `Basic realm="CineScout"`)
		http.Error(w, "proxy login needed", 407)
		return
	}
	if r.Method == http.MethodConnect {
		ctx, cancel := context.WithTimeout(r.Context(), 30*time.Second)
		up, err := a.dial(ctx, "tcp", r.Host)
		cancel()
		if err != nil {
			http.Error(w, err.Error(), 502)
			return
		}
		c, buf, err := w.(http.Hijacker).Hijack()
		if err != nil {
			up.Close()
			return
		}
		io.WriteString(c, "HTTP/1.1 200 Connection established\r\n\r\n")
		go func() { io.Copy(up, buf); up.Close() }()
		io.Copy(c, up)
		c.Close()
		up.Close()
		return
	}
	if !r.URL.IsAbs() || r.URL.Scheme != "http" {
		http.Error(w, "not a proxy request", 400)
		return
	}
	q := r.Clone(r.Context())
	q.RequestURI = ""
	for _, h := range []string{"Proxy-Authorization", "Proxy-Connection", "Connection", "Keep-Alive", "Te", "Trailer", "Transfer-Encoding", "Upgrade"} {
		q.Header.Del(h)
	}
	resp, err := a.client.Transport.RoundTrip(q)
	if err != nil {
		http.Error(w, err.Error(), 502)
		return
	}
	defer resp.Body.Close()
	for k, v := range resp.Header {
		w.Header()[k] = v
	}
	w.WriteHeader(resp.StatusCode)
	io.Copy(w, resp.Body)
}
