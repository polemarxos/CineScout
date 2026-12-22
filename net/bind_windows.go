package main

import (
	"math/bits"
	"syscall"
)

// bindTo sets IP_UNICAST_IF: Windows then sends only through this interface.
func bindTo(_ string, index int) func(string, string, syscall.RawConn) error {
	return func(_, _ string, c syscall.RawConn) error {
		var err error
		e := c.Control(func(fd uintptr) {
			err = syscall.SetsockoptInt(syscall.Handle(fd), syscall.IPPROTO_IP, 31, int(int32(bits.ReverseBytes32(uint32(index)))))
		})
		if e != nil {
			return e
		}
		return err
	}
}

func setMulticastIP(fd uintptr, ip [4]byte) {
	syscall.SetsockoptInet4Addr(syscall.Handle(fd), syscall.IPPROTO_IP, syscall.IP_MULTICAST_IF, ip)
}
