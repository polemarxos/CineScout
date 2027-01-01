package main

import (
	"bytes"
	"encoding/json"
	"math/rand"
	"net/http/httptest"
	"strings"
	"testing"
)

func TestOdd(t *testing.T) {
	metro := []string{"Metropolis", "Μητρόπολη"}
	for _, c := range []struct {
		files   []string // the first one is the video
		titles  []string
		episode int
		want    string
	}{
		{[]string{"Metropolis 1927 1080p/readme.mkv", "Metropolis 1927 1080p/a.txt"}, metro, 0, "name"},
		{[]string{"X/Play this first.mp4"}, metro, 0, "name"},
		{[]string{"X/Metropolis.mkv", "X/codec setup.exe"}, metro, 0, "program"},
		{[]string{"X/Metropolis.mkv", "X/Metropolis.mkv.lnk"}, metro, 0, "program"},
		{[]string{"X/Metropolis.mkv", "X/RARBG_DO_NOT_MIRROR.exe"}, metro, 0, ""},
		{[]string{"X/Metropolis.1927.1080p.mkv", "X/info.txt", "X/a.srt"}, metro, 0, ""},
		{[]string{"X/metropolis-restored.avi"}, metro, 0, ""},
		{[]string{"X/grp-mtrp.1080p.mkv"}, metro, 0, ""}, // a shortened name of a real release
		{[]string{"X/grp-mtrp-x264.mkv"}, metro, 0, ""},
		{[]string{"X/BDMV/STREAM/00001.m2ts"}, metro, 0, ""},
		{[]string{"X/Μητρόπολη.avi"}, []string{"Metropolis"}, 0, ""}, // another alphabet
		{[]string{"X/readme.mkv"}, []string{"Μητρόπολη"}, 0, ""},
		{[]string{"X/the intro.mkv"}, []string{"The General"}, 0, "name"},
		{[]string{"X/05.mkv"}, metro, 5, ""},
		{[]string{"X/readme.mkv"}, metro, 5, "name"},
		{[]string{"X/12angrymen.avi"}, []string{"12 Angry Men"}, 0, ""},
		{[]string{"X/readme.mkv"}, nil, 0, ""}, // an older app that says no title
	} {
		var l []entry
		for _, f := range c.files {
			l = append(l, entry{f, 100})
		}
		if got := odd(l, 0, c.titles, c.episode); got != c.want {
			t.Errorf("%v: %q, should be %q", c.files, got, c.want)
		}
	}
}

func TestShort(t *testing.T) {
	for _, c := range []struct {
		sec, min int64
		want     bool
	}{{1480, 120, true}, {1480, 0, true}, {1480, 45, false}, {6900, 120, false}, {5000, 153, false}, {5400, 0, false}, {1480, -1, false}, {0, 120, false}, {600, 12, false}} {
		if short(c.sec, c.min) != c.want {
			t.Errorf("%d s of %d min", c.sec, c.min)
		}
	}
}

// TestFakeIsSaid: the whole way as the apps use it, with a torrent that has a wrong name and a wrong length.
func TestFakeIsSaid(t *testing.T) {
	video := make([]byte, 2_000_000)
	rand.New(rand.NewSource(8)).Read(video)
	tor, peers, n := swarm(t, "readme.mkv", video, 2, 1)
	ask := func(q map[string]any) (string, string) {
		a := &App{net: n, jobs: map[string]*Job{}}
		a.cfg.Data = t.TempDir()
		defer a.stopWatch()
		q["torrent"], q["peers"] = tor, peers
		b, _ := json.Marshal(q)
		w, s := httptest.NewRecorder(), httptest.NewRecorder()
		a.open(w, httptest.NewRequest("POST", "/", bytes.NewReader(b)))
		a.stats(s, httptest.NewRequest("GET", "/?length=1480", nil))
		return w.Body.String(), s.Body.String()
	}
	o, s := ask(map[string]any{"titles": []string{"Metropolis"}, "minutes": 153})
	if !strings.Contains(o, `"odd":"name"`) || !strings.Contains(s, `"short":true`) {
		t.Fatal(o, s)
	}
	if o, s = ask(map[string]any{}); !strings.Contains(o, `"odd":""`) || !strings.Contains(s, `"short":false`) {
		t.Fatal("nobody asked for it:", o, s)
	}
}
