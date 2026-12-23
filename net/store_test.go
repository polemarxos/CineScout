package main

import (
	"bytes"
	"context"
	"crypto/rand"
	"io"
	"sync/atomic"
	"testing"
	"time"
)

// line is a torrent whose speed changes, on a clock of its own.
type line struct {
	t     float64
	speed func(t float64) float64
	pos   int64
	size  int64
}

func (l *line) Seek(o int64, _ int) (int64, error) { l.pos = o; return o, nil }
func (l *line) Read(b []byte) (int, error) {
	n := min(int64(len(b)), 16<<10, l.size-l.pos)
	if n == 0 {
		return 0, io.EOF
	}
	l.t += float64(n) / l.speed(l.t)
	l.pos += n
	return int(n), nil
}

// watch plays like VLC: it shows the picture when 2.5 s are there, and waits for as much again when it ran out.
func watch(l *line, r io.Reader, still *atomic.Bool, rate float64) (first float64, stops int, stood float64) {
	b := make([]byte, 16<<10)
	var got, end float64 // seconds of video that came; when they are all shown
	for {
		n, err := r.Read(b)
		if err != nil {
			return
		}
		got += float64(n) / rate
		switch {
		case first == 0:
			if got >= 2.5 {
				first = l.t
				end = l.t + got
			}
		case l.t > end: // ran out
			stops++
			from := end
			if still != nil {
				still.Store(true)
			}
			for more := float64(n) / rate; more < 2.5; {
				if n, err = r.Read(b); err != nil {
					return
				}
				more += float64(n) / rate
				got += float64(n) / rate
				end = l.t + more
			}
			end = max(end, l.t+2.5)
			stood += l.t - from
		default:
			end += float64(n) / rate
		}
	}
}

func TestStoreKeepsThePictureMoving(t *testing.T) {
	const rate = 385 << 10
	for _, c := range []struct {
		name  string
		speed func(float64) float64
		most  int
		wait  float64
	}{
		{"people still connect", func(t float64) float64 { return []float64{170, 170, 250, 250, 1000}[min(4, int(t/6))] * 1024 }, 0, 28},
		{"quick", func(float64) float64 { return 5 << 20 }, 0, 1},
		{"slow at first", func(t float64) float64 { return []float64{200, 1500}[min(1, int(t/20))] * 1024 }, 0, 24},
		{"up and down", func(t float64) float64 { return []float64{300, 1100, 60}[int(t/7)%3] * 1024 }, 0, 16},
		{"slower than the video", func(float64) float64 { return 300 << 10 }, 2, 40},
	} {
		play := func(with bool) (float64, int, float64) {
			l := &line{speed: c.speed, size: 120 * rate}
			var still atomic.Bool
			if !with {
				return watch(l, l, nil, rate)
			}
			s := &store{r: l, ctx: context.Background(), set: func(context.Context) {}, now: func() time.Time { return time.Unix(0, int64(l.t*1e9)) },
				rate: func() int64 { return rate }, still: &still, longest: time.Hour}
			return watch(l, s, &still, rate)
		}
		f0, n0, d0 := play(false)
		f1, n1, d1 := play(true)
		t.Logf("%s: before starts after %.1f s and stops %d times for %.1f s, now %.1f s, %d times, %.1f s", c.name, f0, n0, d0, f1, n1, d1)
		if c.name != "quick" && c.name != "up and down" && n0 == 0 {
			t.Error("this one shows nothing")
		}
		if n1 > c.most || f1 > c.wait {
			t.Error("stands still, or starts too late")
		}
	}
}

// slow gives some bytes and then waits until its context ends.
type slow struct {
	*bytes.Reader
	stop int64
	ctx  context.Context
}

func (s *slow) Read(b []byte) (int, error) {
	at := s.Size() - int64(s.Len())
	if at >= s.stop && s.stop < s.Size() {
		<-s.ctx.Done()
		return 0, s.ctx.Err()
	}
	return s.Reader.Read(b[:max(0, min(int64(len(b)), s.stop-at))])
}

func TestStoreGivesAllBytes(t *testing.T) {
	video := make([]byte, 9<<20)
	rand.Read(video)
	var still atomic.Bool
	src := &slow{Reader: bytes.NewReader(video), stop: int64(len(video)), ctx: context.Background()}
	s := &store{r: src, ctx: src.ctx, set: func(c context.Context) { src.ctx = c }, now: time.Now, rate: func() int64 { return 100 << 10 }, still: &still, longest: 200 * time.Millisecond}
	for _, from := range []int64{0, 5 << 20, int64(len(video)) - 100, int64(len(video))} {
		if _, err := s.Seek(from, io.SeekStart); err != nil {
			t.Fatal(err)
		}
		var got []byte
		b := make([]byte, 30001)
		for i := 0; ; i++ {
			if i%40 == 20 {
				still.Store(true)
			}
			n, err := s.Read(b)
			got = append(got, b[:n]...)
			if err == io.EOF {
				break
			} else if err != nil {
				t.Fatal(err)
			}
		}
		if !bytes.Equal(got, video[from:]) {
			t.Fatal("other bytes from", from)
		}
	}
	// Little came and then nothing: it is handed over when the time is up.
	src.stop = 300 << 10
	s.Seek(0, io.SeekStart)
	if n, err := io.ReadFull(s, make([]byte, 300<<10)); err != nil {
		t.Fatal(n, err)
	}
	// Nothing at all: ends with the player, not before.
	src.stop = 0
	ctx, cancel := context.WithTimeout(context.Background(), 500*time.Millisecond)
	defer cancel()
	s.ctx = ctx
	s.Seek(0, io.SeekStart)
	began := time.Now()
	if _, err := s.Read(make([]byte, 10)); err == nil || time.Since(began) < 400*time.Millisecond {
		t.Fatal(err, time.Since(began))
	}
}
