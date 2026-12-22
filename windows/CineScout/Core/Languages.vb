Imports System.Collections.Generic
Imports System.Linq

''' <summary>Subtitle languages: the code of OpenSubtitles, the ending of the file name, the name.</summary>
Public Module Languages
    Public ReadOnly All As (Code As String, Ext As String, Name As String)() = {
        ("ell", "el", "Ελληνικά"), ("eng", "en", "English"), ("sqi", "sq", "Shqip"), ("ara", "ar", "العربية"), ("bul", "bg", "Български"), ("hrv", "hr", "Hrvatski"), ("ces", "cs", "Čeština"), ("dan", "da", "Dansk"),
        ("nld", "nl", "Nederlands"), ("fin", "fi", "Suomi"), ("fra", "fr", "Français"), ("deu", "de", "Deutsch"), ("heb", "he", "עברית"), ("hun", "hu", "Magyar"), ("ita", "it", "Italiano"), ("jpn", "ja", "日本語"),
        ("kor", "ko", "한국어"), ("mkd", "mk", "Македонски"), ("nor", "no", "Norsk"), ("pol", "pl", "Polski"), ("por", "pt", "Português"), ("pob", "pt-BR", "Português (Brasil)"), ("ron", "ro", "Română"), ("rus", "ru", "Русский"),
        ("srp", "sr", "Srpski"), ("slk", "sk", "Slovenčina"), ("slv", "sl", "Slovenščina"), ("spa", "es", "Español"), ("swe", "sv", "Svenska"), ("tur", "tr", "Türkçe"), ("ukr", "uk", "Українська"), ("zho", "zh", "中文")}
    Private ReadOnly Other As New Dictionary(Of String, String) From {{"gre", "ell"}, {"alb", "sqi"}, {"cze", "ces"}, {"dut", "nld"}, {"fre", "fra"}, {"ger", "deu"}, {"mac", "mkd"}, {"nob", "nor"}, {"rum", "ron"}, {"scc", "srp"}, {"scr", "hrv"}, {"slo", "slk"}, {"chi", "zho"}, {"zht", "zho"}, {"ptb", "pob"}}

    Public Function Same(code As String) As String
        Dim c = If(code, "").ToLowerInvariant(), o = ""
        Return If(Other.TryGetValue(c, o), o, c)
    End Function

    Public Function Ext(code As String) As String
        Dim x = All.FirstOrDefault(Function(l) l.Code = code)
        Return If(x.Ext, code)
    End Function

    Public Function Name(code As String) As String
        Dim x = All.FirstOrDefault(Function(l) l.Code = code)
        Return If(x.Name, code)
    End Function

    ''' <summary>film.el.srt → Ελληνικά</summary>
    Public Function OfFile(path As String) As String
        Dim p = IO.Path.GetFileName(path).Split("."c)
        Dim x = If(p.Length < 3, Nothing, All.FirstOrDefault(Function(l) l.Ext = p(p.Length - 2)))
        Return If(x.Name, "?")
    End Function
End Module
