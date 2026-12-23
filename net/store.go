package main

import (
	"context"
	"io"
	"sync/atomic"
	"time"
)

// store stands between the torrent and the player. At the start, after a jump, and when the picture stood still, it first collects some
// seconds of video and only then hands them over: a player alone starts with the little that came, and stops again a moment later.
type store struct {
	r       io.ReadSeeker
	ctx     context.Context
	set     func(context.Context) // gives the reader a time limit
	now     func() time.Time
	rate    func() int64 // bytes in a second of video
	still   *atomic.Bool // the app saw the picture stand still
	longest time.Duration

	buf  []byte
	pass bool // enough was collected, and what comes goes straight on
}

const storeMax = 24 << 20

func (s *store) Seek(off int64, whence int) (int64, error) {
	if whence == io.SeekCurrent { // the reader is ahead of what was handed over
		off -= int64(len(s.buf))
	}
	s.buf, s.pass = nil, false
	return s.r.Seek(off, whence)
}

func (s *store) Read(b []byte) (int, error) {
	if len(s.buf) == 0 && s.pass {
		n, err := s.r.Read(b)
		if n == 0 || !s.still.CompareAndSwap(true, false) {
			return n, err
		}
		s.buf, s.pass = append([]byte(nil), b[:n]...), false
	}
	if !s.pass {
		if err := s.collect(); err != nil {
			return 0, err
		}
	}
	n := copy(b, s.buf)
	s.buf = s.buf[n:]
	return n, nil
}

// enough says whether the video can begin: with a quick torrent after few seconds of video, with a slow one after more of them.
// came is what arrived in the last time.
func enough(have, rate, came int64, took time.Duration) bool {
	rate = max(rate, 1)
	secs := float64(have) / float64(rate)
	quick := float64(came) / float64(rate) / max(took.Seconds(), 0.001) // how much faster than the video it comes
	switch {
	case have >= storeMax || secs >= 25:
		return true
	case quick >= 2.5:
		return secs >= 6
	case quick >= 1.3:
		return secs >= 12
	}
	return false
}

func (s *store) collect() error {
	began := s.now()
	limit, cancel := context.WithTimeout(s.ctx, s.longest)
	defer cancel()
	s.set(limit)
	defer s.set(s.ctx)
	b := make([]byte, 128<<10)
	type mark struct {
		at   time.Time
		have int64
	}
	marks := []mark{{began, int64(len(s.buf))}}
	for {
		// The speed of the last seconds counts: at the start people are still connecting.
		now, have := s.now(), int64(len(s.buf))
		for len(marks) > 1 && now.Sub(marks[1].at) >= 4*time.Second {
			marks = marks[1:]
		}
		if enough(have, s.rate(), have-marks[0].have, now.Sub(marks[0].at)) {
			break
		}
		if now.Sub(marks[len(marks)-1].at) >= 500*time.Millisecond {
			marks = append(marks, mark{now, have})
		}
		n, err := s.r.Read(b)
		s.buf = append(s.buf, b[:n]...)
		if err == nil {
			continue
		}
		if s.ctx.Err() != nil {
			return s.ctx.Err()
		}
		if limit.Err() != nil && len(s.buf) == 0 { // nothing at all yet: goes on waiting, for the first bytes
			s.set(s.ctx)
			n, err = s.r.Read(b)
			s.buf = append(s.buf, b[:n]...)
		}
		if len(s.buf) == 0 {
			return err
		}
		break // the end of the file, or it took too long
	}
	s.pass = true
	s.still.Store(false)
	if t := s.now().Sub(began); t > time.Second {
		logf("watch: collected %d KB in %.1f s, a second of video is %d KB", len(s.buf)>>10, t.Seconds(), s.rate()>>10)
	}
	return nil
}
