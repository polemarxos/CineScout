package main

import (
	"bufio"
	"context"
	"encoding/base64"
	"encoding/hex"
	"errors"
	"fmt"
	"net"
	"net/netip"
	"strconv"
	"strings"
	"sync/atomic"
	"time"

	"golang.zx2c4.com/wireguard/conn"
	"golang.zx2c4.com/wireguard/device"
	"golang.zx2c4.com/wireguard/tun/netstack"
)

// Network is the only door to the internet in this program.
type Network interface {
	Dial(ctx context.Context, network, addr string) (net.Conn, error)
	ListenPacket(network, addr string) (net.PacketConn, error)
	Direct() bool
	Up() (bool, string)
	Close()
}

var fallbackDNS = []string{"1.1.1.1", "9.9.9.9"}

// NewNetwork also redirects Go's own name lookups, so that a library that resolves
// a name by itself can't ask outside the chosen way.
func NewNetwork(cfg Config) (Network, string, error) {
	switch cfg.Mode {
	case "", "direct":
		return direct{}, "", nil
	case "interface":
		b := &bound{name: cfg.Interface}
		if ok, why := b.Up(); !ok {
			return nil, "interface", errors.New(why)
		}
		useDNS(b, cfg.DNS)
		return b, "", nil
	case "wireguard":
		t, code, err := newTunnel(cfg.WireGuard)
		return t, code, err
	}
	return nil, "config", fmt.Errorf("unknown mode %q", cfg.Mode)
}

func useDNS(n Network, servers []string) {
	var list []string
	for _, s := range servers {
		if ip, err := netip.ParseAddr(s); err == nil && !ip.IsLoopback() {
			list = append(list, ip.String())
		}
	}
	if len(list) == 0 {
		list = fallbackDNS
	}
	var turn atomic.Uint32
	net.DefaultResolver = &net.Resolver{PreferGo: true, Dial: func(ctx context.Context, network, _ string) (net.Conn, error) {
		s := list[int(turn.Add(1)-1)%len(list)]
		return n.Dial(ctx, network, net.JoinHostPort(s, "53"))
	}}
}

// dialName resolves through the resolver set above and tries each address.
func dialName(ctx context.Context, family, addr string, one func(netip.AddrPort) (net.Conn, error)) (net.Conn, error) {
	host, p, err := net.SplitHostPort(addr)
	if err != nil {
		return nil, err
	}
	pn, err := strconv.ParseUint(p, 10, 16)
	if err != nil {
		return nil, err
	}
	ips := []netip.Addr{}
	if ip, err := netip.ParseAddr(host); err == nil {
		ips = append(ips, ip)
	} else if ips, err = net.DefaultResolver.LookupNetIP(ctx, family, host); err != nil {
		return nil, err
	}
	err = fmt.Errorf("no usable address for %s", host)
	for _, ip := range ips {
		var c net.Conn
		if c, err = one(netip.AddrPortFrom(ip.Unmap(), uint16(pn))); err == nil {
			return c, nil
		}
		if ctx.Err() != nil {
			break
		}
	}
	return nil, err
}

// ---- the normal connection

type direct struct{}

func (direct) Dial(ctx context.Context, network, addr string) (net.Conn, error) {
	return (&net.Dialer{Timeout: 20 * time.Second}).DialContext(ctx, network, addr)
}
func (direct) ListenPacket(network, addr string) (net.PacketConn, error) {
	return net.ListenPacket(network, addr)
}
func (direct) Direct() bool       { return true }
func (direct) Up() (bool, string) { return true, "" }
func (direct) Close()             {}

// ---- one network interface (IPv4)

type bound struct{ name string }

// address is read every time: a VPN that reconnects can get a new one.
func (b *bound) address() (net.IP, int, error) {
	i, err := net.InterfaceByName(b.name)
	if err != nil {
		return nil, 0, fmt.Errorf("network interface %q not found", b.name)
	}
	if i.Flags&net.FlagUp == 0 {
		return nil, 0, fmt.Errorf("network interface %q is down", b.name)
	}
	list, err := i.Addrs()
	if err != nil {
		return nil, 0, err
	}
	for _, a := range list {
		if n, ok := a.(*net.IPNet); ok {
			if ip := n.IP.To4(); ip != nil && !ip.IsLinkLocalUnicast() {
				return ip, i.Index, nil
			}
		}
	}
	return nil, 0, fmt.Errorf("network interface %q has no IPv4 address", b.name)
}

func (b *bound) Dial(ctx context.Context, network, addr string) (net.Conn, error) {
	return dialName(ctx, "ip4", addr, func(ap netip.AddrPort) (net.Conn, error) {
		if !ap.Addr().Is4() {
			return nil, errors.New("only IPv4 on a chosen interface")
		}
		ip, index, err := b.address()
		if err != nil {
			return nil, err
		}
		d := net.Dialer{Timeout: 20 * time.Second, Control: bindTo(b.name, index)}
		if strings.HasPrefix(network, "udp") {
			d.LocalAddr = &net.UDPAddr{IP: ip}
			return d.DialContext(ctx, "udp4", ap.String())
		}
		d.LocalAddr = &net.TCPAddr{IP: ip}
		return d.DialContext(ctx, "tcp4", ap.String())
	})
}

func (b *bound) ListenPacket(string, string) (net.PacketConn, error) {
	ip, index, err := b.address()
	if err != nil {
		return nil, err
	}
	lc := net.ListenConfig{Control: bindTo(b.name, index)}
	return lc.ListenPacket(context.Background(), "udp4", net.JoinHostPort(ip.String(), "0"))
}
func (b *bound) Direct() bool { return false }
func (b *bound) Close()       {}
func (b *bound) Up() (bool, string) {
	ip, _, err := b.address()
	if err != nil {
		return false, err.Error()
	}
	return true, ip.String()
}

// ---- WireGuard inside this program

type tunnel struct {
	dev    *device.Device
	stack  *netstack.Net
	v4, v6 bool
}

type wgPeer struct {
	public, shared, endpoint string
	allowed                  []string
	keep                     int
}

type wgConfig struct {
	private string
	address []netip.Addr
	dns     []string
	mtu     int
	peers   []wgPeer
}

func key(s string) (string, error) {
	b, err := base64.StdEncoding.DecodeString(s)
	if err != nil || len(b) != 32 {
		return "", errors.New("a key is not valid")
	}
	return hex.EncodeToString(b), nil
}

func parseWG(text string) (*wgConfig, error) {
	c := &wgConfig{mtu: 1420}
	section := ""
	sc := bufio.NewScanner(strings.NewReader(strings.TrimPrefix(text, "\ufeff")))
	for sc.Scan() {
		line, _, _ := strings.Cut(sc.Text(), "#")
		line = strings.TrimSpace(line)
		if line == "" || strings.HasPrefix(line, ";") {
			continue
		}
		if strings.HasPrefix(line, "[") {
			section = strings.ToLower(strings.Trim(line, "[] "))
			if section == "peer" {
				c.peers = append(c.peers, wgPeer{})
			}
			continue
		}
		k, v, ok := strings.Cut(line, "=")
		if !ok {
			return nil, fmt.Errorf("line not understood: %.20s", line)
		}
		k, v = strings.ToLower(strings.TrimSpace(k)), strings.TrimSpace(v)
		var err error
		list := func() (r []string) {
			for _, x := range strings.Split(v, ",") {
				if x = strings.TrimSpace(x); x != "" {
					r = append(r, x)
				}
			}
			return
		}
		if section == "interface" {
			switch k {
			case "privatekey":
				c.private, err = key(v)
			case "address":
				for _, x := range list() {
					h, _, _ := strings.Cut(x, "/")
					ip, e := netip.ParseAddr(h)
					if e != nil {
						return nil, fmt.Errorf("bad Address %s", x)
					}
					c.address = append(c.address, ip)
				}
			case "dns":
				c.dns = append(c.dns, list()...)
			case "mtu":
				if c.mtu, err = strconv.Atoi(v); err == nil && (c.mtu < 576 || c.mtu > 9000) {
					err = errors.New("bad MTU")
				}
			}
		} else if section == "peer" {
			p := &c.peers[len(c.peers)-1]
			switch k {
			case "publickey":
				p.public, err = key(v)
			case "presharedkey":
				p.shared, err = key(v)
			case "endpoint":
				p.endpoint = v
			case "allowedips":
				for _, x := range list() {
					if !strings.Contains(x, "/") {
						if strings.Contains(x, ":") {
							x += "/128"
						} else {
							x += "/32"
						}
					}
					if _, e := netip.ParsePrefix(x); e != nil {
						return nil, fmt.Errorf("bad AllowedIPs %s", x)
					}
					p.allowed = append(p.allowed, x)
				}
			case "persistentkeepalive":
				if v != "off" {
					p.keep, err = strconv.Atoi(v)
				}
			}
		}
		if err != nil {
			return nil, fmt.Errorf("%s: %w", k, err)
		}
	}
	if c.private == "" || len(c.address) == 0 {
		return nil, errors.New("PrivateKey or Address is missing")
	}
	if len(c.peers) == 0 {
		return nil, errors.New("there is no [Peer]")
	}
	for _, p := range c.peers {
		if p.public == "" || len(p.allowed) == 0 {
			return nil, errors.New("a [Peer] has no PublicKey or AllowedIPs")
		}
	}
	return c, nil
}

func newTunnel(text string) (*tunnel, string, error) {
	c, err := parseWG(text)
	if err != nil {
		return nil, "wgconfig", err
	}
	t := &tunnel{}
	for _, a := range c.address {
		t.v4 = t.v4 || a.Is4()
		t.v6 = t.v6 || a.Is6()
	}
	// The address of the VPN server itself is the one thing that must be found outside the tunnel.
	ipc := "private_key=" + c.private + "\nreplace_peers=true\n"
	for _, p := range c.peers {
		ipc += "public_key=" + p.public + "\n"
		if p.shared != "" {
			ipc += "preshared_key=" + p.shared + "\n"
		}
		if p.endpoint != "" {
			ua, err := net.ResolveUDPAddr("udp", p.endpoint)
			if err != nil {
				return nil, "wgendpoint", err
			}
			ipc += "endpoint=" + ua.AddrPort().String() + "\n"
			if a := ua.AddrPort(); a.Addr().Is4In6() {
				ipc = strings.Replace(ipc, "endpoint="+a.String(), "endpoint="+netip.AddrPortFrom(a.Addr().Unmap(), a.Port()).String(), 1)
			}
		}
		if p.keep == 0 {
			p.keep = 25
		}
		ipc += fmt.Sprintf("persistent_keepalive_interval=%d\nreplace_allowed_ips=true\n", p.keep)
		for _, a := range p.allowed {
			ipc += "allowed_ip=" + a + "\n"
		}
	}
	dev, stack, err := netstack.CreateNetTUN(c.address, nil, c.mtu)
	if err != nil {
		return nil, "wgconfig", err
	}
	t.stack = stack
	t.dev = device.NewDevice(dev, conn.NewDefaultBind(), device.NewLogger(device.LogLevelSilent, ""))
	if err = t.dev.IpcSet(ipc); err == nil {
		err = t.dev.Up()
	}
	if err != nil {
		t.dev.Close()
		return nil, "wgconfig", err
	}
	useDNS(t, c.dns)
	return t, "", nil
}

func (t *tunnel) family() string {
	if !t.v6 {
		return "ip4"
	}
	if !t.v4 {
		return "ip6"
	}
	return "ip"
}

func (t *tunnel) Dial(ctx context.Context, network, addr string) (net.Conn, error) {
	return dialName(ctx, t.family(), addr, func(ap netip.AddrPort) (net.Conn, error) {
		if (ap.Addr().Is4() && !t.v4) || (ap.Addr().Is6() && !t.v6) {
			return nil, errors.New("the tunnel has no such address family")
		}
		if strings.HasPrefix(network, "udp") {
			return t.stack.DialUDPAddrPort(netip.AddrPort{}, ap)
		}
		c, cancel := context.WithTimeout(ctx, 20*time.Second)
		defer cancel()
		return t.stack.DialContextTCPAddrPort(c, ap)
	})
}

func (t *tunnel) ListenPacket(network, _ string) (net.PacketConn, error) {
	any := netip.IPv4Unspecified()
	if !t.v4 || (strings.HasSuffix(network, "6") && t.v6) {
		any = netip.IPv6Unspecified()
	}
	return t.stack.ListenUDPAddrPort(netip.AddrPortFrom(any, 0))
}
func (t *tunnel) Direct() bool { return false }
func (t *tunnel) Close()       { t.dev.Close() }

// Up is true when the VPN server answered in the last three minutes.
func (t *tunnel) Up() (bool, string) {
	s, err := t.dev.IpcGet()
	if err != nil {
		return false, err.Error()
	}
	last := int64(0)
	for _, l := range strings.Split(s, "\n") {
		if v, ok := strings.CutPrefix(l, "last_handshake_time_sec="); ok {
			if n, _ := strconv.ParseInt(v, 10, 64); n > last {
				last = n
			}
		}
	}
	if last == 0 {
		return false, "no answer from the VPN server yet"
	}
	age := time.Now().Unix() - last
	return age < 200, fmt.Sprintf("last answer %d s ago", age)
}
