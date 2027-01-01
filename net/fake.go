package main

import (
	"path"
	"regexp"
	"strings"
	"unicode"
)

// Some torrents carry the name of a movie and hold something else. Nothing here is proof, so the apps only warn.

// programs are files that a movie never needs, and that can harm a computer when somebody opens them.
var programs = map[string]bool{".exe": true, ".scr": true, ".lnk": true, ".bat": true, ".cmd": true, ".com": true, ".pif": true, ".msi": true,
	".vbs": true, ".vbe": true, ".js": true, ".jse": true, ".wsf": true, ".hta": true, ".ps1": true, ".reg": true, ".jar": true, ".apk": true}

// releaseWord is in the names of real releases, also of those with a shortened title.
var releaseWord = regexp.MustCompile(`(?i)(?:^|[^a-z0-9])(?:\d{3,4}[pi]|4k|uhd|[xh][ .]?26[45]|hevc|av1|xvid|divx|blu-?ray|b[dr]rip|web(?:-?dl|-?rip)?|hdtv|dvd(?:rip|scr)?|remux|hdrip|(?:19|20)\d\d|s\d{1,2}[ ._-]?e\d{1,3}|\d{1,2}x\d{2,3}|cd\d)(?:[^a-z0-9]|$)`)

// spaced cuts a name into words of small letters and digits, the way titles are written in file names.
func spaced(s string) []string {
	s = strings.NewReplacer("'", "", "’", "", "`", "").Replace(strings.ToLower(s))
	return strings.FieldsFunc(s, func(r rune) bool { return !unicode.IsLetter(r) && !unicode.IsDigit(r) })
}

var smallWord = map[string]bool{"the": true, "a": true, "an": true, "of": true, "and": true, "in": true, "to": true, "on": true, "at": true, "for": true}

// odd tells why the chosen video may not be what was asked for: "program", "name" or "".
func odd(files []entry, video int, titles []string, episode int) string {
	for _, f := range files {
		b := strings.ToLower(path.Base(f.path))
		// An empty file of this name came with many real torrents.
		if programs[path.Ext(b)] && !(strings.HasPrefix(b, "rarbg") && f.size < 1024) {
			return "program"
		}
	}
	b := path.Base(files[video].path)
	ext := strings.ToLower(path.Ext(b))
	b = strings.TrimSuffix(b, path.Ext(b))
	// The files of a disc have numbers for names, and the files of an episode often have only its number.
	if ext == ".m2ts" || ext == ".ts" || releaseWord.MatchString(b) || (episode > 0 && strings.ContainsAny(b, "0123456789")) {
		return ""
	}
	name := strings.Join(spaced(b), "")
	known := false
	for _, t := range titles {
		for _, w := range spaced(t) {
			if smallWord[w] {
				continue
			}
			known = known || latin(w)
			if strings.Contains(name, w) {
				return ""
			}
		}
	}
	// A title in one alphabet and a name in another one can't be compared.
	if !known || !latin(name) {
		return ""
	}
	return "name"
}

func latin(s string) bool {
	for _, r := range s {
		if unicode.IsLetter(r) && !unicode.Is(unicode.Latin, r) {
			return false
		}
	}
	return s != ""
}

// short tells that a video lasts far less than the movie. minutes: how long the movie is, 0 = not known, below 0 = don't look.
func short(seconds, minutes int64) bool {
	switch {
	case seconds <= 0 || minutes < 0:
		return false
	case minutes == 0:
		return seconds < 30*60
	}
	return seconds*2 < minutes*60
}
