package main

import (
	"bytes"
	"context"
	"fmt"
	"io"
	"net/http"
	"path"
	"regexp"
	"slices"
	"sort"
	"strings"
	"sync"
	"time"
	"unicode"
	"unicode/utf8"

	"github.com/anacrolix/torrent"
	"github.com/anacrolix/torrent/types"
)

// Sub is a subtitle file that came inside the torrent, next to the video.
type Sub struct {
	Name string `json:"name"`
	Lang string `json:"lang"` // as in file names: el, en, pt-BR
	Ext  string `json:"ext"`
	Data []byte `json:"data"`
	rank int
}

// The formats that are text. Pictures (.idx with .sub, .sup) can't be shown by every player.
var subExt = map[string]bool{".srt": true, ".ass": true, ".ssa": true, ".vtt": true}

const subMax = 4 << 20

var subNames = map[string]string{}

func init() {
	for code, names := range map[string]string{
		"el": "ell gre gr greek ελληνικα ελληνικά ελληνικοι ελληνικοί", "en": "eng english", "sq": "sqi alb albanian shqip", "ar": "ara arabic", "bg": "bul bulgarian", "hr": "hrv scr croatian hrvatski",
		"cs": "ces cze czech", "da": "dan danish dansk", "nl": "nld dut dutch nederlands", "fi": "fin finnish suomi", "fr": "fra fre french francais français", "de": "deu ger german deutsch",
		"he": "heb hebrew", "hu": "hun hungarian magyar", "it": "ita italian italiano", "ja": "jpn japanese", "ko": "kor korean", "mk": "mkd mac macedonian", "no": "nor nob norwegian norsk",
		"pl": "pol polish polski", "pt": "por portuguese portugues português", "pt-BR": "pob ptb brazilian brazil", "ro": "ron rum romanian romana română", "ru": "rus russian", "sr": "srp scc serbian srpski",
		"sk": "slk slo slovak", "sl": "slv slovenian", "es": "spa spanish espanol español castellano", "sv": "swe swedish svenska", "tr": "tur turkish turkce türkçe", "uk": "ukr ukrainian", "zh": "zho chi zht chinese",
	} {
		subNames[strings.ToLower(code)] = code
		for _, n := range strings.Fields(names) {
			subNames[n] = code
		}
	}
}

// Words after the language that say what kind of subtitles they are.
var subFlags = map[string]int{"forced": 9, "foreign": 9, "commentary": 9, "sdh": 1, "hi": 1, "cc": 1, "full": 0, "utf": 0, "default": 0, "dialogue": 0, "subs": 0, "sub": 0, "subtitles": 0, "subtitle": 0}

func words(s string) []string {
	return strings.FieldsFunc(strings.ToLower(s), func(r rune) bool { return !unicode.IsLetter(r) && !unicode.IsMark(r) })
}

func bare(p string) string { b := path.Base(p); return strings.TrimSuffix(b, path.Ext(b)) }

// subLang reads the language from the name: "film.el.srt", "2_English.srt", "Greek.srt". Empty when the name does not say it.
func subLang(name, video string) (lang string, rank int) {
	b := bare(name)
	if v := bare(video); len(b) >= len(v) && strings.EqualFold(b[:len(v)], v) {
		b = b[len(v):]
	}
	w := words(b)
	if strings.HasSuffix(strings.ToLower(b), "pt-br") {
		return "pt-BR", 0
	}
	for len(w) > 0 {
		f, ok := subFlags[w[len(w)-1]]
		if !ok {
			break
		}
		rank = max(rank, f)
		w = w[:len(w)-1]
	}
	if len(w) == 0 {
		return "", rank
	}
	for _, x := range w {
		if subNames[x] == "pt-BR" {
			return "pt-BR", rank
		}
	}
	if c := subNames[w[len(w)-1]]; c != "" {
		return c, rank
	}
	for _, x := range w { // "English SDH - something"; short codes would be found in titles too
		if c := subNames[x]; c != "" && len([]rune(x)) > 3 {
			return c, rank
		}
	}
	return "", rank
}

// textLang knows only Greek and English, by their letters and commonest words. The rest stays unknown.
func textLang(b []byte) string {
	if utf8.Valid(b) {
		greek, other := 0, 0
		for _, r := range string(b) {
			if unicode.Is(unicode.Greek, r) {
				greek++
			} else if unicode.IsLetter(r) {
				other++
			}
		}
		if greek > 100 && greek > other {
			return "el"
		}
	} else if bytes.Count(b, []byte{0xEA, 0xE1, 0xE9}) > 5 && bytes.Count(b, []byte{0xF4, 0xEF}) > 5 { // και, το in Windows-1253
		return "el"
	}
	l := bytes.ToLower(b)
	if bytes.Count(l, []byte(" the ")) > 10 && bytes.Count(l, []byte("you")) > 10 {
		return "en"
	}
	return ""
}

// ownSubs finds the subtitle files that belong to the video, and not to another episode of the same torrent.
func ownSubs(files []entry, video, season, episode int) (res []int) {
	videos := 0
	for _, f := range files {
		if videoExt[strings.ToLower(path.Ext(f.path))] && f.size > files[video].size/5 {
			videos++
		}
	}
	name := strings.ToLower(bare(files[video].path))
	var exact *regexp.Regexp
	if episode > 0 {
		exact = regexp.MustCompile(fmt.Sprintf(`(?i)(?:^|[^a-z0-9])(?:s0*%d\W?e0*%d|0*%dx0*%d)(?:\D|$)`, season, episode, season, episode))
	}
	for i, f := range files {
		if !subExt[strings.ToLower(path.Ext(f.path))] || f.size <= 0 || f.size > subMax {
			continue
		}
		// next to the video under its name, or in a folder that has its name
		mine := videos == 1 || strings.HasPrefix(strings.ToLower(path.Base(f.path)), name) || strings.EqualFold(path.Base(path.Dir(f.path)), name)
		if !mine && exact != nil {
			mine = exact.MatchString(path.Base(f.path)) || exact.MatchString(path.Base(path.Dir(f.path)))
		}
		if mine {
			res = append(res, i)
		}
	}
	return
}

// loadSubs brings the subtitle files in the wanted languages. What did not come before ctx ends is left out.
func loadSubs(ctx context.Context, t *torrent.Torrent, video *torrent.File, season, episode int, langs []string, once bool) []Sub {
	var list []entry
	at := -1
	for i, f := range t.Files() {
		list = append(list, entry{f.Path(), f.Length()})
		if f == video {
			at = i
		}
	}
	if at < 0 || len(langs) == 0 {
		return nil
	}
	var mu sync.Mutex
	var wg sync.WaitGroup
	var res []Sub
	n := 0
	for _, i := range ownSubs(list, at, season, episode) {
		f := t.Files()[i]
		lang, rank := subLang(f.Path(), video.Path())
		if rank == 9 || (lang != "" && !slices.Contains(langs, lang)) {
			continue
		}
		if n++; n > 24 {
			break
		}
		// Asked for like the rest of the file, so what the player reads goes first.
		f.SetPriority(types.PiecePriorityNormal)
		wg.Add(1)
		go func() {
			defer wg.Done()
			if once { // a small storage throws it out later, and must not load it again
				defer f.SetPriority(types.PiecePriorityNone)
			}
			r := f.NewReader()
			defer r.Close()
			r.SetReadahead(0)
			r.SetContext(ctx)
			b, err := io.ReadAll(r)
			if err != nil || int64(len(b)) != f.Length() {
				return
			}
			if lang == "" {
				if lang = textLang(b); lang == "" || !slices.Contains(langs, lang) {
					return
				}
			}
			mu.Lock()
			res = append(res, Sub{path.Base(f.Path()), lang, strings.ToLower(path.Ext(f.Path())), b, rank})
			mu.Unlock()
		}()
	}
	wg.Wait()
	sort.SliceStable(res, func(a, b int) bool {
		x, y := res[a], res[b]
		if x.Lang != y.Lang {
			return slices.Index(langs, x.Lang) < slices.Index(langs, y.Lang)
		}
		if x.rank != y.rank {
			return x.rank < y.rank
		}
		return x.Name < y.Name
	})
	if n > 0 {
		logf("subtitles: %d files in the torrent, %d came", n, len(res))
	}
	return res
}

func splitLangs(s string) []string {
	return strings.FieldsFunc(s, func(r rune) bool { return r == ',' })
}

// subs answers with the subtitle files of the video that is being watched. It waits for them, but not for ever.
func (a *App) subs(rw http.ResponseWriter, r *http.Request) {
	res := []Sub{}
	if w := a.current(); w != nil && w.file.Load() != nil && w.id == r.URL.Query().Get("id") {
		ctx, cancel := context.WithTimeout(r.Context(), 90*time.Second)
		defer cancel()
		q := w.ask.Load()
		res = append(res, loadSubs(ctx, w.tor.Load(), w.file.Load(), q.Season, q.Episode, splitLangs(r.URL.Query().Get("langs")), true)...)
	}
	reply(rw, 200, map[string]any{"subs": res})
}
