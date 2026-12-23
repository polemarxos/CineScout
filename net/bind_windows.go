package main

import (
	"errors"
	"math/bits"
	"os"
	"syscall"
	"unsafe"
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

var diskFree = syscall.NewLazyDLL("kernel32.dll").NewProc("GetDiskFreeSpaceExW")

// freeSpace says how many bytes this program may still write in the folder.
func freeSpace(dir string) (int64, error) {
	p, err := syscall.UTF16PtrFromString(dir)
	if err != nil {
		return 0, err
	}
	var free int64
	if ok, _, err := diskFree.Call(uintptr(unsafe.Pointer(p)), uintptr(unsafe.Pointer(&free)), 0, 0); ok == 0 {
		return 0, err
	}
	return free, nil
}

// reserve takes the space now, so that nothing else can fill it later.
func reserve(f *os.File, size int64) error { return f.Truncate(size) }

// ERROR_DISK_FULL and ERROR_HANDLE_DISK_FULL
func isFull(err error) bool {
	return errors.Is(err, syscall.Errno(112)) || errors.Is(err, syscall.Errno(39))
}
