package main

import (
	"bytes"
	"encoding/json"
	"fmt"
	"math/rand"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/anacrolix/torrent"
	"github.com/anacrolix/torrent/bencode"
	"github.com/anacrolix/torrent/metainfo"
)

func TestSubLang(t *testing.T) {
	v := "Night Train/Night.Train.1931.1080p.mkv"
	for name, want := range map[string]string{
		"Night.Train.1931.1080p.el.srt": "el 0", "Night.Train.1931.1080p.gre.srt": "el 0", "Greek.srt": "el 0", "Ελληνικά.srt": "el 0", "2_English.srt": "en 0", "3_English SDH.srt": "en 1",
		"Night.Train.1931.1080p.en.forced.srt": "en 9", "Night.Train.1931.1080p.srt": " 0", "4_French.srt": "fr 0", "Brazilian Portuguese.srt": "pt-BR 0", "Night.Train.1931.1080p.pt-BR.srt": "pt-BR 0",
		"English (US).srt": "en 0", "The Man of La Mancha.srt": " 0", "el.srt": "el 0", "Night.Train.1931.1080p.English.HI.srt": "en 1",
	} {
		l, r := subLang("Subs/"+name, v)
		if got := fmt.Sprintf("%s %d", l, r); got != want {
			t.Errorf("%s: %q, not %q", name, got, want)
		}
	}
	greek := strings.Repeat("1\n00:00:01,000 --> 00:00:02,000\nκαι το βράδυ\n", 20)
	old := bytes.Repeat([]byte("1 \xEA\xE1\xE9 \xF4\xEF \xE2\xF1\xDC\xE4\xF5\n"), 20)
	if textLang([]byte(greek)) != "el" || textLang(old) != "el" || textLang([]byte(strings.Repeat("And you see the train.\n", 20))) != "en" || textLang([]byte(strings.Repeat("Der Zug kommt.\n", 50))) != "" {
		t.Error("languages by their text")
	}
}

func TestOwnSubs(t *testing.T) {
	pack := []entry{{"S/Show.S01E01.mkv", 900}, {"S/Show.S01E02.mkv", 1000}, {"S/Show.S01E01.el.srt", 9}, {"S/Show.S01E02.el.srt", 9}, {"S/Subs/Show.S01E02/2_English.srt", 9}, {"S/Subs/Show.S01E01/2_English.srt", 9}, {"S/subs/1x02 greek.srt", 9}, {"S/Show.S01E02.idx", 9}, {"S/Greek.srt", 9}}
	if got := fmt.Sprint(ownSubs(pack, 1, 1, 2)); got != "[3 4 6]" {
		t.Error("episode", got)
	}
	film := []entry{{"F/film.mkv", 1000}, {"F/sample.mkv", 10}, {"F/Subs/Greek.srt", 9}, {"F/film.srt", 9}, {"F/big.srt", 9 << 20}}
	if got := fmt.Sprint(ownSubs(film, 0, 0, 0)); got != "[2 3]" {
		t.Error("film", got)
	}
}

// A torrent with subtitles inside: they come while the video plays, and are saved next to a download.
func TestSubtitlesInTheTorrent(t *testing.T) {
	src := t.TempDir()
	dir := filepath.Join(src, "Night.Train")
	os.MkdirAll(filepath.Join(dir, "Subs"), 0o755)
	video := make([]byte, 12<<20)
	rand.Read(video)
	greek := []byte("1\n00:00:01,000 --> 00:00:02,000\n\xEA\xE1\xE9 \xF4\xEF\n")
	for n, b := range map[string][]byte{"Night.Train.mkv": video, "Subs/2_Greek.srt": greek, "Subs/3_English SDH.srt": []byte("sdh"), "Subs/4_English.srt": []byte("english"), "Subs/5_French.srt": []byte("french"), "Night.Train.en.forced.srt": []byte("forced")} {
		os.WriteFile(filepath.Join(dir, n), b, 0o644)
	}
	info := metainfo.Info{PieceLength: 256 << 10}
	if err := info.BuildFromFilePath(dir); err != nil {
		t.Fatal(err)
	}
	mi := metainfo.MetaInfo{InfoBytes: bencode.MustMarshal(info)}
	var tor bytes.Buffer
	mi.Write(&tor)
	sc := torrent.TestingConfig(t)
	sc.DataDir, sc.Seed, sc.NoUpload, sc.MaxAllocPeerRequestDataPerConn = src, true, false, 1<<20
	seeder, err := torrent.NewClient(sc)
	if err != nil {
		t.Fatal(err)
	}
	defer seeder.Close()
	st, _ := seeder.AddTorrent(&mi)
	st.VerifyData()
	n := fakeNet{map[string]string{"10.1.1.1": fmt.Sprintf("127.0.0.1:%d", seeder.LocalPort())}}
	a := &App{net: n, jobs: map[string]*Job{}}
	a.cfg.Data, a.cfg.Token = t.TempDir(), "x"
	defer a.stopWatch()
	b, _ := json.Marshal(map[string]any{"torrent": tor.Bytes(), "peers": []string{"10.1.1.1:7000"}})
	rec := httptest.NewRecorder()
	a.open(rec, httptest.NewRequest("POST", "/open", bytes.NewReader(b)))
	ask := func(id string) string {
		rec := httptest.NewRecorder()
		a.subs(rec, httptest.NewRequest("GET", "/subs?langs=el,en&id="+id, nil))
		var r struct{ Subs []Sub }
		json.Unmarshal(rec.Body.Bytes(), &r)
		s := ""
		for _, x := range r.Subs {
			s += x.Lang + x.Ext + ":" + string(x.Data) + "|"
		}
		return s
	}
	if got := ask(a.watch.id); got != "el.srt:"+string(greek)+"|en.srt:english|en.srt:sdh|" {
		t.Fatalf("%q", got)
	}
	if ask("other") != "" {
		t.Fatal("subtitles of another video")
	}
	folder := t.TempDir()
	os.WriteFile(filepath.Join(folder, "Night Train.en.srt"), []byte("mine"), 0o644)
	b, _ = json.Marshal(map[string]any{"id": "abc123", "torrent": tor.Bytes(), "peers": []string{"10.1.1.1:7000"}, "folder": folder, "name": "Night Train", "subs": "el,en"})
	rec = httptest.NewRecorder()
	a.add(rec, httptest.NewRequest("POST", "/add", bytes.NewReader(b)))
	if rec.Code != http.StatusOK {
		t.Fatal(rec.Body)
	}
	for i := 0; ; i++ {
		rec = httptest.NewRecorder()
		a.list(rec, httptest.NewRequest("GET", "/jobs", nil))
		var r struct {
			Jobs []struct {
				State, File string
				Subs        []JobSub
			}
		}
		json.Unmarshal(rec.Body.Bytes(), &r)
		if r.Jobs[0].State == "done" {
			if len(r.Jobs[0].Subs) != 1 || r.Jobs[0].Subs[0].Lang != "el" {
				t.Fatal(rec.Body)
			}
			break
		}
		if i > 300 {
			t.Fatal(rec.Body)
		}
		time.Sleep(100 * time.Millisecond)
	}
	if g, _ := os.ReadFile(filepath.Join(folder, "Night Train.el.srt")); !bytes.Equal(g, greek) {
		t.Fatalf("%q", g)
	}
	// Android 11 takes no subtitles in the folder of the video
	other := filepath.Join(t.TempDir(), "new")
	b, _ = json.Marshal(map[string]any{"id": "abc124", "torrent": tor.Bytes(), "peers": []string{"10.1.1.1:7000"}, "folder": folder, "name": "Second", "subs": "el,en", "subsTo": other})
	a.add(httptest.NewRecorder(), httptest.NewRequest("POST", "/add", bytes.NewReader(b)))
	for i := 0; ; i++ {
		if _, err := os.Stat(filepath.Join(other, "Second.en.srt")); err == nil {
			break
		}
		if i > 300 {
			t.Fatal("no subtitles in the other folder")
		}
		time.Sleep(100 * time.Millisecond)
	}
	if _, err := os.Stat(filepath.Join(folder, "Second.el.srt")); err == nil {
		t.Fatal("subtitles in both folders")
	}
	if e, _ := os.ReadFile(filepath.Join(folder, "Night Train.en.srt")); string(e) != "mine" {
		t.Fatalf("replaced a file: %q", e)
	}
}
