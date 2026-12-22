package main

import (
	"context"
	"net"
	"net/http"
	"net/netip"
	"sort"
	"strconv"
	"strings"
	"sync"
	"syscall"
	"time"

	"golang.org/x/net/dns/dnsmessage"
)

// TV is a screen with Chromecast in the home network.
type TV struct {
	Name string `json:"name"`
	IP   string `json:"ip"`
	Port int    `json:"port"`
}

const castName = "_googlecast._tcp.local."

// tvs looks for TVs on every given address of this computer or phone, because a home network
// can hide behind virtual cards and VPNs. It talks only to the home network.
func (a *App) tvs(w http.ResponseWriter, r *http.Request) {
	ips := r.URL.Query().Get("ips")
	found := findTVs(r.Context(), strings.Split(ips, ","), 2500*time.Millisecond, "224.0.0.251:5353")
	logSome("tv"+strconv.Itoa(len(found)), "TVs: %d, asked on %s", len(found), ips)
	reply(w, 200, map[string]any{"tvs": found})
}

func findTVs(ctx context.Context, ips []string, wait time.Duration, group string) []TV {
	var mu sync.Mutex
	var all sync.WaitGroup
	found := map[string]TV{}
	q := dnsmessage.Message{Questions: []dnsmessage.Question{{Name: dnsmessage.MustNewName(castName), Type: dnsmessage.TypePTR, Class: dnsmessage.ClassINET | 1<<15}}}
	ask, _ := q.Pack()
	to, _ := net.ResolveUDPAddr("udp4", group)
	for _, s := range ips {
		ip, err := netip.ParseAddr(strings.TrimSpace(s))
		if err != nil || !ip.Is4() || len(ips) > 32 {
			continue
		}
		lc := net.ListenConfig{Control: func(_, _ string, c syscall.RawConn) error {
			c.Control(func(fd uintptr) { setMulticastIP(fd, ip.As4()) })
			return nil
		}}
		pc, err := lc.ListenPacket(ctx, "udp4", netip.AddrPortFrom(ip, 0).String())
		if err != nil {
			continue
		}
		all.Add(1)
		go func() {
			defer all.Done()
			defer pc.Close()
			end := time.Now().Add(wait)
			b := make([]byte, 9000)
			for next := time.Now(); time.Now().Before(end) && ctx.Err() == nil; {
				if !time.Now().Before(next) {
					pc.WriteTo(ask, to)
					next = time.Now().Add(700 * time.Millisecond)
				}
				pc.SetReadDeadline(time.Now().Add(200 * time.Millisecond))
				n, from, err := pc.ReadFrom(b)
				if err != nil {
					continue
				}
				if t, ok := readTV(b[:n], from.(*net.UDPAddr).AddrPort().Addr().Unmap()); ok {
					mu.Lock()
					found[t.IP+":"+strconv.Itoa(t.Port)] = t
					mu.Unlock()
				}
			}
		}()
	}
	all.Wait()
	res := make([]TV, 0, len(found))
	for _, t := range found {
		res = append(res, t)
	}
	sort.Slice(res, func(i, j int) bool { return res[i].Name+res[i].IP < res[j].Name+res[j].IP })
	return res
}

// readTV understands the answer of one device. The address is that of the sender, which is the one that surely works.
func readTV(b []byte, from netip.Addr) (TV, bool) {
	var m dnsmessage.Message
	if m.Unpack(b) != nil || !m.Header.Response || !from.IsPrivate() && !from.IsLoopback() && !from.IsLinkLocalUnicast() {
		return TV{}, false
	}
	t := TV{IP: from.String()}
	video := true
	for _, r := range append(m.Answers, m.Additionals...) {
		if !strings.HasSuffix(strings.ToLower(r.Header.Name.String()), castName) {
			continue
		}
		switch x := r.Body.(type) {
		case *dnsmessage.SRVResource:
			t.Port = int(x.Port)
			if t.Name == "" {
				t.Name, _, _ = strings.Cut(r.Header.Name.String(), ".")
			}
		case *dnsmessage.TXTResource:
			for _, s := range x.TXT {
				k, v, _ := strings.Cut(s, "=")
				if k == "fn" && v != "" {
					t.Name = v
				}
				if n, err := strconv.Atoi(v); k == "ca" && err == nil {
					video = n&1 == 1 // speakers have no picture
				}
			}
		}
	}
	return t, t.Port > 0 && video
}
