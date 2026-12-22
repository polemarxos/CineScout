package main

import (
	"fmt"
	"os"
	"regexp"
	"runtime/debug"
	"sync"
	"time"
)

// A diary for finding faults. Keys, tokens and links never get in: only what the program writes on purpose.
var diary struct {
	sync.Mutex
	path string
	f    *os.File
	size int64
	last map[string]int
}

const diaryMost = 2_000_000

var (
	reQuery = regexp.MustCompile(`\?[^\s"]*`)
	reLong  = regexp.MustCompile(`\b[0-9a-fA-F]{20,}\b`)
)

func openLog(path string) {
	if path == "" {
		return
	}
	diary.path, diary.last = path, map[string]int{}
	diary.Lock()
	turnLog()
	diary.Unlock()
}

func turnLog() {
	if diary.f != nil {
		diary.f.Close()
	}
	if s, err := os.Stat(diary.path); err == nil && s.Size() > diaryMost {
		os.Remove(diary.path + ".1")
		os.Rename(diary.path, diary.path+".1")
	}
	f, err := os.OpenFile(diary.path, os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o600)
	if err != nil {
		diary.f = nil
		return
	}
	diary.f, diary.size = f, 0
	if s, err := f.Stat(); err == nil {
		diary.size = s.Size()
	}
	debug.SetCrashOutput(f, debug.CrashOptions{}) // if the program breaks, the reason is written here
}

func logf(format string, v ...any) {
	diary.Lock()
	defer diary.Unlock()
	if diary.f == nil {
		return
	}
	t := reLong.ReplaceAllStringFunc(reQuery.ReplaceAllString(fmt.Sprintf(format, v...), "?***"), func(s string) string { return s[:4] + "***" })
	n, _ := fmt.Fprintf(diary.f, "%s %s\n", time.Now().Format("2006-01-02 15:04:05.000"), t)
	if diary.size += int64(n); diary.size > diaryMost {
		turnLog()
	}
}

// logSome writes the same kind of trouble at most five times.
func logSome(kind, format string, v ...any) {
	if diary.path == "" {
		return
	}
	diary.Lock()
	diary.last[kind]++
	n := diary.last[kind]
	if len(diary.last) > 500 {
		clear(diary.last)
	}
	diary.Unlock()
	if n <= 5 {
		logf(format, v...)
	}
}
