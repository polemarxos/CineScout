//go:build !windows

package main

import "syscall"

// bindTo ties the socket to the interface.
func bindTo(name string, _ int) func(string, string, syscall.RawConn) error {
	return func(_, _ string, c syscall.RawConn) error {
		var err error
		e := c.Control(func(fd uintptr) {
			err = syscall.SetsockoptString(int(fd), syscall.SOL_SOCKET, syscall.SO_BINDTODEVICE, name)
		})
		if e != nil {
			return e
		}
		return err
	}
}

func setMulticastIP(fd uintptr, ip [4]byte) {
	syscall.SetsockoptInet4Addr(int(fd), syscall.IPPROTO_IP, syscall.IP_MULTICAST_IF, ip)
}
