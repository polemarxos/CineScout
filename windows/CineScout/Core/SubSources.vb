Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Text.Json.Nodes
Imports System.Text.RegularExpressions

Public Class SubtitleTrack
    Public Property Language As String = ""
    Public Property Name As String = ""
    Public Property Url As String = ""
    ''' <summary>Where it comes from, as shown in the menu. Empty = the torrent itself.</summary>
    Public Property Source As String = ""
    ''' <summary>How many words of its name are also in the name of the release.</summary>
    Public Property Score As Integer
    ''' <summary>Already here: it came with the torrent.</summary>
    Public Property Data As Byte()
    Public Property Ext As String = ".srt"
    Public Property Season As Integer
    Public Property Episode As Integer
End Class

''' <summary>The second site for subtitles, SubDL, and the zip files that such sites give. The same rules as in SubSources.kt.</summary>
Public Module SubSources
    Private ReadOnly Texts As String() = {".srt", ".ass", ".ssa", ".vtt"}
    Private Const MaxSize As Integer = 4 << 20

    ''' <summary>The language codes of SubDL.</summary>
    Public Function SubdlCode(lang As String) As String
        Return If(lang = "pob", "BR_PT", Languages.Ext(lang).ToUpperInvariant())
    End Function

    ''' <summary>SubDL says in words that it does not take the key.</summary>
    Public Function RefusedKey(json As String) As Boolean
        Try
            Dim n = TryCast(JsonNode.Parse(json), JsonObject)
            Return n IsNot Nothing AndAlso If(n("status")?.ToString(), "") = "false" AndAlso Regex.IsMatch(If(n("error")?.ToString(), "") & " " & If(n("message")?.ToString(), ""), "api.?key|unauthori[sz]ed|forbidden", RegexOptions.IgnoreCase)
        Catch ex As System.Text.Json.JsonException
            Return False
        End Try
    End Function

    Public Function Score(name As String, release As HashSet(Of String)) As Integer
        Return TextTools.Normalize(name).Split(" "c, StringSplitOptions.RemoveEmptyEntries).Distinct().Count(Function(w) release.Contains(w))
    End Function

    Public Function WordsOf(release As String) As HashSet(Of String)
        Return TextTools.Normalize(release).Split(" "c, StringSplitOptions.RemoveEmptyEntries).ToHashSet()
    End Function

    ''' <summary>The answer for one language. From a whole season only the file of the wanted episode is taken.</summary>
    Public Function ParseSubdl(json As String, lang As String, season As Integer, episode As Integer, release As String) As List(Of SubtitleTrack)
        Dim want = WordsOf(release), res As New List(Of SubtitleTrack), code = SubdlCode(lang)
        Dim text = Function(n As JsonNode, k As String) If(n?(k)?.ToString(), "")
        Dim num = Function(n As JsonNode, k As String) As Integer
                      Dim v As Integer
                      Return If(Integer.TryParse(text(n, k), v), v, 0)
                  End Function
        Dim add = Sub(names As IEnumerable(Of String), url As String, ext As String)
                      If Not url.StartsWith("/"c) OrElse url.StartsWith("//", StringComparison.Ordinal) Then Return
                      Dim good = names.Where(Function(x) x <> "").ToList()
                      If good.Count = 0 Then good.Add("SubDL")
                      Dim best = good.OrderByDescending(Function(x) Score(x, want)).First()
                      res.Add(New SubtitleTrack With {.Language = lang, .Name = best, .Url = "https://dl.subdl.com" & url, .Source = "SubDL", .Score = Score(best, want), .Ext = ext, .Season = season, .Episode = episode})
                  End Sub
        For Each s In If(TryCast(JsonNode.Parse(json)?("subtitles"), JsonArray), New JsonArray())
            If TypeOf s IsNot JsonObject Then Continue For
            Dim names = {text(s, "release_name"), text(s, "name")}.Concat(If(TryCast(s("releases"), JsonArray), New JsonArray()).Select(Function(x) If(x?.ToString(), "")))
            Dim files = If(TryCast(s("unpack_files"), JsonArray), New JsonArray()).Where(Function(f) TypeOf f Is JsonObject AndAlso Texts.Contains("." & text(f, "format").ToLowerInvariant())).ToList()
            Dim pack = text(s, "full_season") = "true" OrElse num(s, "episode_end") > num(s, "episode_from")
            If episode > 0 AndAlso (pack OrElse files.Count > 1) Then
                For Each f In files.Where(Function(x) num(x, "episode") = episode AndAlso (num(x, "season") = season OrElse num(x, "season") = 0) AndAlso (text(x, "language") = "" OrElse text(x, "language").Equals(code, StringComparison.OrdinalIgnoreCase)))
                    add({text(f, "release_name"), text(f, "name")}, text(f, "url"), "." & text(f, "format").ToLowerInvariant())
                Next
                If files.Count > 0 OrElse (num(s, "episode_end") > 0 AndAlso (episode < num(s, "episode_from") OrElse episode > num(s, "episode_end"))) Then Continue For
            End If
            add(names, text(s, "url"), "")
        Next
        Return res.DistinctBy(Function(x) x.Url).ToList()
    End Function

    ''' <summary>The file to take out of a zip: the wanted episode, otherwise the first one. Nothing when it surely holds other episodes.</summary>
    Public Function PickText(names As IEnumerable(Of String), season As Integer, episode As Integer) As String
        Dim good = names.Where(Function(n) Texts.Contains(Path.GetExtension(n).ToLowerInvariant()) AndAlso Not n.StartsWith("__MACOSX", StringComparison.Ordinal)).ToList()
        If episode > 0 AndAlso good.Count > 0 Then
            Dim mine = $"(?:^|[^a-z0-9])(?:s0*{season}\W?e0*{episode}|0*{season}x0*{episode})(?:\D|$)"
            Dim hit = good.FirstOrDefault(Function(n) Regex.IsMatch(Path.GetFileName(n), mine, RegexOptions.IgnoreCase))
            If hit IsNot Nothing Then Return hit
            If good.Count > 1 Then Return Nothing
        End If
        Return good.FirstOrDefault()
    End Function

    Public Function IsZip(b As Byte()) As Boolean
        Return b.Length > 4 AndAlso b(0) = AscW("P"c) AndAlso b(1) = AscW("K"c) AndAlso b(2) = 3 AndAlso b(3) = 4
    End Function

    ''' <summary>The subtitle itself, also when it comes in a zip.</summary>
    Public Function Open(b As Byte(), ext As String, season As Integer, episode As Integer) As (Text As String, Ext As String)
        If IsZip(b) Then
            Try
                Using z As New ZipArchive(New MemoryStream(b))
                    Dim name = PickText(z.Entries.Select(Function(e) e.FullName), season, episode)
                    If name Is Nothing Then Throw New IOException("no subtitles in the zip")
                    Dim entry = z.Entries.First(Function(e) e.FullName = name)
                    Using s = entry.Open(), m As New MemoryStream()
                        Dim part(65535) As Byte
                        Do
                            Dim n = s.Read(part, 0, part.Length)
                            If n = 0 Then Exit Do
                            m.Write(part, 0, n)
                            If m.Length > MaxSize Then Throw New IOException("too big")
                        Loop
                        b = m.ToArray() : ext = Path.GetExtension(name).ToLowerInvariant()
                    End Using
                End Using
            Catch ex As InvalidDataException
                Throw New IOException("bad zip", ex)
            End Try
        End If
        Dim text = ListParser.Decode(b)
        If String.IsNullOrWhiteSpace(text) Then Throw New IOException("empty")
        Return (text, If(Texts.Contains(ext), ext, ".srt"))
    End Function
End Module
