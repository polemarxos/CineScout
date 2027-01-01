package main

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"os"
	"path"
	"path/filepath"
	"regexp"
	"strings"
	"sync"
	"time"

	"github.com/anacrolix/torrent"
	"github.com/anacrolix/torrent/metainfo"
)

// Job is one video that is downloaded to keep. Its parts wait in a hidden folder next to
// the final place, so a download goes on where it stopped, and finishing is only a rename.
type Job struct {
	ID      string   `json:"id"`
	State   string   `json:"state"` // finding, loading, done, error
	Error   string   `json:"error"`
	Detail  string   `json:"detail"`
	Odd     string   `json:"odd"`  // why the video may not be the movie
	File    string   `json:"file"` // full path when done
	Size    int64    `json:"size"`
	Have    int64    `json:"have"`
	Speed   int64    `json:"speed"`
	Peers   int      `json:"peers"`
	Subs    []JobSub `json:"-"`
	w       *Watch
	dir     string
	stop    chan struct{}
	stopped chan struct{}
	once    sync.Once
}

// JobSub is a subtitle file from the torrent, saved next to the finished video.
type JobSub struct {
	Lang string `json:"lang"`
	File string `json:"file"`
}

type addRequest struct {
	openRequest
	ID     string `json:"id"`
	Folder string `json:"folder"`
	Name   string `json:"name"`   // without extension
	Subs   string `json:"subs"`   // wanted languages: el,en
	SubsTo string `json:"subsTo"` // folder for the subtitles, empty = next to the video
}

var goodID = regexp.MustCompile(`^[a-z0-9]{6,40}$`)

func (a *App) set(j *Job, f func()) { a.mu.Lock(); f(); a.mu.Unlock() }

// add starts a download, or goes on with one whose parts are already there. It answers at once.
func (a *App) add(w http.ResponseWriter, r *http.Request) {
	var q addRequest
	if json.NewDecoder(io.LimitReader(r.Body, 64<<20)).Decode(&q) != nil || !goodID.MatchString(q.ID) || !filepath.IsAbs(q.Folder) ||
		q.Name == "" || q.Name == "." || q.Name == ".." || strings.ContainsAny(q.Name, "/\\\x00") {
		reply(w, 400, map[string]string{"error": "request"})
		return
	}
	a.mu.Lock()
	old := a.jobs[q.ID]
	if old != nil && old.State != "error" {
		a.mu.Unlock()
		reply(w, 200, map[string]bool{"ok": true})
		return
	}
	j := &Job{ID: q.ID, State: "finding", dir: filepath.Join(q.Folder, ".cinescout-"+q.ID), stop: make(chan struct{}), stopped: make(chan struct{})}
	a.jobs[q.ID] = j
	a.mu.Unlock()
	go func() {
		defer close(j.stopped)
		if old != nil {
			<-old.stopped // its files must be free first
		}
		code, err := a.download(j, q)
		if code != "" {
			logf("download %s: %s %v", j.ID, code, err)
			a.set(j, func() {
				j.State, j.Error, j.Speed, j.Peers = "error", code, 0, 0
				if err != nil {
					j.Detail = err.Error()
				}
			})
		}
	}()
	reply(w, 200, map[string]bool{"ok": true})
}

func (a *App) download(j *Job, q addRequest) (string, error) {
	_, err := os.Stat(j.dir)
	resumed := err == nil
	if err := os.MkdirAll(j.dir, 0o755); err != nil {
		return "folder", err
	}
	w, err := newWatch(a.net, j.dir, nil)
	if err != nil {
		return "engine", err
	}
	a.set(j, func() { j.w = w })
	open := true
	end := func() {
		if open {
			open = false
			w.shut()
		}
	}
	defer end()
	var t *torrent.Torrent
	if q.Magnet != "" {
		t, err = w.client.AddMagnet(q.Magnet)
	} else {
		var mi *metainfo.MetaInfo
		if mi, err = metainfo.Load(bytes.NewReader(q.Torrent)); err == nil {
			t, err = w.client.AddTorrent(mi)
		}
	}
	if err != nil {
		return "torrent", err
	}
	broken := make(chan error, 1)
	t.SetOnWriteChunkError(func(err error) {
		select {
		case broken <- err:
		default:
		}
	})
	for _, p := range q.Peers {
		t.AddPeers([]torrent.PeerInfo{{Addr: torrent.StringAddr(p), Trusted: true}})
	}
	tick := time.NewTicker(time.Second)
	defer tick.Stop()
	for found := false; !found; {
		select {
		case <-t.GotInfo():
			found = true
		case <-tick.C:
			a.set(j, func() { j.Peers = t.Stats().ActivePeers })
		case <-j.stop:
			return "", nil
		}
	}
	var list []entry
	for _, f := range t.Files() {
		list = append(list, entry{f.Path(), f.Length()})
	}
	i := pick(list, q.Season, q.Episode)
	if i < 0 {
		return "novideo", nil
	}
	f := t.Files()[i]
	if q.Free <= 0 {
		q.Free = roomIn(j.dir)
	}
	if !resumed && q.Free > 0 && q.Free < f.Length()+200_000_000 {
		return "space", nil
	}
	a.set(j, func() { j.State, j.Size, j.Odd = "loading", f.Length(), odd(list, i, q.Titles, q.Episode) })
	if resumed { // first see which parts are good, so that they are not asked for again
		ctx, cancel := context.WithCancel(context.Background())
		go func() {
			select {
			case <-j.stop:
				cancel()
			case <-ctx.Done():
			}
		}()
		for n := f.BeginPieceIndex(); n < f.EndPieceIndex() && ctx.Err() == nil; n++ {
			t.Piece(n).VerifyDataContext(ctx)
			a.set(j, func() { j.Have = f.BytesCompleted() })
		}
		cancel()
	}
	f.Download()
	// The subtitles come along with the video. When it is done, they get a little more time and then it goes on without them.
	ctx, giveUp := context.WithCancel(context.Background())
	defer giveUp()
	got := make(chan []Sub, 1)
	go func() { got <- loadSubs(ctx, t, f, q.Season, q.Episode, splitLangs(q.Subs), false) }()
	logf("download %s: %d files, takes one of %d MB, has %d MB", j.ID, len(list), f.Length()>>20, f.BytesCompleted()>>20)
	last, at, noted := int64(0), time.Now(), time.Now()
	for f.BytesCompleted() < f.Length() {
		select {
		case <-tick.C:
			s := t.Stats()
			got := s.BytesReadData.Int64()
			a.set(j, func() {
				j.Have, j.Peers = f.BytesCompleted(), s.ActivePeers
				j.Speed = int64(float64(got-last) / time.Since(at).Seconds())
			})
			if time.Since(noted) > time.Minute {
				logf("download %s: %d%%, %d of %d known peers, %d KB/s", j.ID, f.BytesCompleted()*100/f.Length(), s.ActivePeers, s.TotalPeers, int64(float64(got-last)/time.Since(at).Seconds())>>10)
				noted = time.Now()
			}
			last, at = got, time.Now()
		case err := <-broken:
			return "disk", err
		case <-j.stop:
			return "", nil
		}
	}
	time.AfterFunc(30*time.Second, giveUp)
	var subs []Sub
	select {
	case subs = <-got:
	case <-j.stop:
		return "", nil
	}
	from := filepath.Join(j.dir, filepath.FromSlash(f.Path()))
	end()
	if _, err := os.Stat(from); err != nil {
		from += ".part"
	}
	to, err := place(from, q.Folder, q.Name, strings.ToLower(path.Ext(f.Path())))
	if err != nil {
		return "disk", err
	}
	removeAll(j.dir)
	beside := to
	if filepath.IsAbs(q.SubsTo) && len(subs) > 0 && os.MkdirAll(q.SubsTo, 0o755) == nil {
		beside = filepath.Join(q.SubsTo, filepath.Base(to))
	}
	saved := saveSubs(beside, subs)
	logf("download %s: done, %d subtitles from the torrent", j.ID, len(saved))
	a.set(j, func() { j.Subs = saved; j.State, j.File, j.Have, j.Speed, j.Peers = "done", to, j.Size, 0, 0 })
	return "", nil
}

// saveSubs keeps the best file of each language next to the video. It never replaces a file that is already there.
func saveSubs(video string, subs []Sub) []JobSub {
	res := []JobSub{}
	seen := map[string]bool{}
	for _, s := range subs {
		if seen[s.Lang] {
			continue
		}
		to := strings.TrimSuffix(video, filepath.Ext(video)) + "." + s.Lang + s.Ext
		f, err := os.OpenFile(to, os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0o644)
		if err != nil {
			continue
		}
		_, err = f.Write(s.Data)
		if f.Close() != nil || err != nil {
			os.Remove(to)
			continue
		}
		seen[s.Lang] = true
		res = append(res, JobSub{s.Lang, to})
	}
	return res
}

// place gives the finished video its name. It never replaces a file that is already there.
func place(from, folder, name, ext string) (string, error) {
	to := filepath.Join(folder, name+ext)
	for n := 2; ; n++ {
		if _, err := os.Lstat(to); errors.Is(err, os.ErrNotExist) {
			break
		}
		if n > 99 {
			return "", fmt.Errorf("%s exists", to)
		}
		to = filepath.Join(folder, fmt.Sprintf("%s (%d)%s", name, n, ext))
	}
	var err error
	for i := 0; i < 40; i++ { // an antivirus can hold a new file for a moment
		if err = os.Rename(from, to); err == nil {
			return to, nil
		}
		time.Sleep(250 * time.Millisecond)
	}
	return "", err
}

func removeAll(dir string) {
	for i := 0; i < 15; i++ {
		if os.RemoveAll(dir) == nil {
			return
		}
		time.Sleep(200 * time.Millisecond)
	}
}

func (a *App) list(w http.ResponseWriter, r *http.Request) {
	a.mu.Lock()
	all := make([]map[string]any, 0, len(a.jobs))
	for _, j := range a.jobs {
		seen, by, others := "", 0, []string(nil)
		if j.w != nil {
			seen, by, others = j.w.seen.top()
		}
		all = append(all, map[string]any{"subs": append([]JobSub{}, j.Subs...), "seen": seen, "seenBy": by, "others": strings.Join(others, ", "), "id": j.ID, "state": j.State, "error": j.Error, "detail": j.Detail, "odd": j.Odd, "file": j.File, "size": j.Size, "have": j.Have, "speed": j.Speed, "peers": j.Peers})
	}
	a.mu.Unlock()
	reply(w, 200, map[string]any{"jobs": all})
}

// drop stops a download. delete=1 also removes its parts; a finished video stays.
func (a *App) drop(w http.ResponseWriter, r *http.Request) {
	id := r.URL.Query().Get("id")
	a.mu.Lock()
	j := a.jobs[id]
	delete(a.jobs, id)
	a.mu.Unlock()
	if j != nil {
		j.once.Do(func() { close(j.stop) })
		<-j.stopped
	}
	if folder := r.URL.Query().Get("folder"); r.URL.Query().Get("delete") == "1" && goodID.MatchString(id) && filepath.IsAbs(folder) {
		removeAll(filepath.Join(folder, ".cinescout-"+id))
	}
	reply(w, 200, map[string]bool{"ok": true})
}

func (a *App) stopJobs() {
	a.mu.Lock()
	var all []*Job
	for _, j := range a.jobs {
		all = append(all, j)
	}
	a.mu.Unlock()
	for _, j := range all {
		j.once.Do(func() { close(j.stop) })
	}
	late := time.After(3 * time.Second)
	for _, j := range all {
		select {
		case <-j.stopped:
		case <-late:
			return
		}
	}
}
