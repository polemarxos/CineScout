Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Text.Json.Nodes
Imports System.Text.RegularExpressions

''' <summary>Reads IMDb, Letterboxd and Trakt exports, any CSV with a title column, and plain text.</summary>
Public Module ListParser
    Private ReadOnly TitleCols As String() = {"title", "name", "movie", "film", "show", "τιτλοσ", "ονομα", "ταινια", "σειρα"}
    Private ReadOnly AltCols As String() = {"original title", "originaltitle", "original name"}
    Private ReadOnly YearCols As String() = {"year", "release year", "released year", "ετοσ", "χρονια"}
    Private ReadOnly TypeCols As String() = {"title type", "type", "media type", "kind", "τυποσ", "ειδοσ"}
    Private ReadOnly ImdbCols As String() = {"const", "imdb id", "imdb", "imdbid", "tconst"}
    Private ReadOnly SeasonCols As String() = {"season", "season number", "σεζον", "κυκλοσ"}
    Private ReadOnly EpisodeCols As String() = {"episode", "episode number", "επεισοδιο"}

    Private ReadOnly ReImdb As New Regex("\btt\d{7,9}\b", RegexOptions.IgnoreCase)
    Private ReadOnly ReBullet As New Regex("^\s*(?:(?:[-*•·]|\d{1,4}[.)])\s+)?(?:\[[ xX]?\]\s*)?")
    Private ReadOnly ReYearBr As New Regex("[\(\[]\s*((?:18|19|20)\d\d)\s*(?:[-–]\s*(?:\d{4})?\s*)?[\)\]]")
    Private ReadOnly ReYearEnd As New Regex("(?<=\S)[\s,;|–-]+((?:19|20)\d\d)\s*$")
    Private ReadOnly ReEp As New Regex("\bS(\d{1,2})\s*(?:E(\d{1,3}))?\b", RegexOptions.IgnoreCase)
    Private ReadOnly ReEpX As New Regex("\b(\d{1,2})x(\d{2,3})\b", RegexOptions.IgnoreCase)
    Private ReadOnly ReSeason As New Regex("\b(?:season|σεζόν|σεζον|κύκλος|κυκλος)\s+(\d{1,2})\b", RegexOptions.IgnoreCase)
    Private ReadOnly ReEpisode As New Regex("\b(?:episode|επεισόδιο|επεισοδιο)\s+(\d{1,3})\b", RegexOptions.IgnoreCase)

    Public Function ParseFile(path As String) As List(Of MediaItem)
        Return Parse(Decode(File.ReadAllBytes(path)))
    End Function

    ''' <summary>UTF-8/UTF-16 by BOM, strict UTF-8, otherwise Greek Windows-1253 (old Excel files).</summary>
    Public Function Decode(b As Byte()) As String
        If b.Length >= 2 AndAlso b(0) = &HFF AndAlso b(1) = &HFE Then Return Encoding.Unicode.GetString(b, 2, b.Length - 2)
        If b.Length >= 2 AndAlso b(0) = &HFE AndAlso b(1) = &HFF Then Return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2)
        Try
            Return New UTF8Encoding(False, True).GetString(b).TrimStart(ChrW(&HFEFF))
        Catch ex As DecoderFallbackException
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
            Return Encoding.GetEncoding(1253).GetString(b)
        End Try
    End Function

    Public Function Parse(text As String) As List(Of MediaItem)
        Dim items As List(Of MediaItem) = Nothing
        Dim t = If(text, "").Trim()
        If t.StartsWith("[") OrElse t.StartsWith("{") Then
            Try
                items = ParseJson(JsonNode.Parse(t))
            Catch ex As System.Text.Json.JsonException
            End Try
        End If
        If items Is Nothing Then items = If(ParseCsv(t), ParseText(t))
        Dim seen As New HashSet(Of String)
        Return items.Where(Function(i) i.Title <> "" AndAlso seen.Add(i.Key())).ToList()
    End Function

    Private Function ParseText(t As String) As List(Of MediaItem)
        Return t.Split({vbCrLf, vbLf, vbCr}, StringSplitOptions.None).
            Where(Function(l) l.Trim() <> "" AndAlso Not l.TrimStart().StartsWith("#")).
            Select(Function(l) ParseLine(l)).ToList()
    End Function

    Public Function ParseLine(line As String) As MediaItem
        Dim it As New MediaItem()
        Dim s = ReBullet.Replace(line.Trim(), "", 1)
        Dim m = ReImdb.Match(s)
        If m.Success Then
            it.ImdbId = m.Value.ToLowerInvariant()
            s = Regex.Replace(s, "https?://\S*" & m.Value & "\S*", " ", RegexOptions.IgnoreCase)
            s = ReImdb.Replace(s, " ")
        End If
        m = ReEp.Match(s)
        If Not m.Success Then m = ReEpX.Match(s)
        If m.Success Then
            it.Kind = MediaKind.Series
            it.Season = Num(m.Groups(1).Value) : it.Episode = Num(m.Groups(2).Value)
            s = s.Remove(m.Index, m.Length)
        Else
            m = ReSeason.Match(s)
            If m.Success Then
                it.Kind = MediaKind.Series : it.Season = Num(m.Groups(1).Value)
                s = s.Remove(m.Index, m.Length)
                m = ReEpisode.Match(s)
                If m.Success Then it.Episode = Num(m.Groups(1).Value) : s = s.Remove(m.Index, m.Length)
            End If
        End If
        m = ReYearBr.Match(s)
        If Not m.Success Then m = ReYearEnd.Match(s.TrimEnd())
        If m.Success AndAlso Num(m.Groups(1).Value) <= Date.Now.Year + 3 Then
            it.Year = Num(m.Groups(1).Value)
            s = s.Remove(m.Index, m.Length)
        End If
        it.Title = Clean(s)
        If it.Title = "" AndAlso it.ImdbId <> "" Then it.Title = it.ImdbId
        Return it
    End Function

    Private Function Clean(s As String) As String
        Return Regex.Replace(s, "\s+", " ").Trim(" "c, ","c, ";"c, "|"c, "-"c, "–"c, ControlChars.Tab, """"c)
    End Function

    Private Function Num(s As String) As Integer
        Dim n = 0
        Dim m = Regex.Match(If(s, ""), "\d+")
        If m.Success Then Integer.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, n)
        Return n
    End Function

    Public Function KindOf(s As String) As MediaKind
        Dim t = TextTools.Normalize(s).Replace(" ", "")
        If t.Contains("series") OrElse t.Contains("episode") OrElse t.Contains("show") OrElse t.Contains("season") OrElse
            t = "tv" OrElse t.StartsWith("σειρ") Then Return MediaKind.Series
        Return MediaKind.Movie
    End Function

    Private Function ParseCsv(t As String) As List(Of MediaItem)
        Dim firstLine = t.Split({vbLf, vbCr}, 2, StringSplitOptions.None)(0)
        For Each d In {","c, ";"c, ControlChars.Tab}
            Dim head = CsvRows(firstLine, d).FirstOrDefault()
            If head Is Nothing Then Continue For
            Dim h = head.Select(Function(x) TextTools.Normalize(x)).ToList()
            Dim col = Function(names As String()) names.Select(Function(n) h.IndexOf(n)).FirstOrDefault(Function(i) i >= 0, -1)
            Dim ti = col(TitleCols)
            If ti < 0 OrElse (h.Count = 1 AndAlso d <> ","c) Then Continue For
            Dim ai = col(AltCols), yi = col(YearCols), ki = col(TypeCols), ii = col(ImdbCols), si = col(SeasonCols), ei = col(EpisodeCols)
            Dim res As New List(Of MediaItem)
            For Each r In CsvRows(t, d).Skip(1)
                Dim cell = Function(i As Integer) If(i >= 0 AndAlso i < r.Count, r(i).Trim(), "")
                If cell(ti) = "" Then Continue For
                Dim it As New MediaItem With {
                    .Title = cell(ti), .Year = Num(cell(yi)), .Kind = KindOf(cell(ki)),
                    .Season = Num(cell(si)), .Episode = Num(cell(ei))}
                Dim m = ReImdb.Match(cell(ii))
                If m.Success Then it.ImdbId = m.Value.ToLowerInvariant()
                If TextTools.Normalize(cell(ai)) <> TextTools.Normalize(it.Title) Then it.AltTitle = cell(ai)
                If it.Season > 0 Then it.Kind = MediaKind.Series
                If yi < 0 AndAlso si < 0 Then
                    Dim p = ParseLine(it.Title)
                    it.Title = p.Title : it.Year = p.Year
                    If p.Season > 0 Then it.Kind = MediaKind.Series : it.Season = p.Season : it.Episode = p.Episode
                End If
                res.Add(it)
            Next
            Return res
        Next
        Return Nothing
    End Function

    Private Iterator Function CsvRows(t As String, d As Char) As IEnumerable(Of List(Of String))
        Dim row As New List(Of String), sb As New StringBuilder(), q = False
        For i = 0 To t.Length - 1
            Dim c = t(i)
            If q Then
                If c <> """"c Then
                    sb.Append(c)
                ElseIf i + 1 < t.Length AndAlso t(i + 1) = """"c Then
                    sb.Append(c) : i += 1
                Else
                    q = False
                End If
            ElseIf c = """"c AndAlso sb.Length = 0 Then
                q = True
            ElseIf c = d Then
                row.Add(sb.ToString()) : sb.Clear()
            ElseIf c = vbLf OrElse c = vbCr Then
                If sb.Length > 0 OrElse row.Count > 0 Then
                    row.Add(sb.ToString()) : sb.Clear()
                    Yield row
                    row = New List(Of String)
                End If
            Else
                sb.Append(c)
            End If
        Next
        If sb.Length > 0 OrElse row.Count > 0 Then
            row.Add(sb.ToString())
            Yield row
        End If
    End Function

    Private Function ParseJson(n As JsonNode) As List(Of MediaItem)
        Dim res As New List(Of MediaItem)
        Dim arr = TryCast(n, JsonArray)
        If arr Is Nothing AndAlso TypeOf n Is JsonObject Then
            arr = n.AsObject().Select(Function(p) TryCast(p.Value, JsonArray)).FirstOrDefault(Function(a) a IsNot Nothing)
        End If
        If arr Is Nothing Then Return res
        For Each e In arr
            If TypeOf e Is JsonValue Then res.Add(ParseLine(e.ToString())) : Continue For
            Dim o = TryCast(e, JsonObject)
            If o Is Nothing Then Continue For
            Dim movie = TryCast(o("movie"), JsonObject), show = TryCast(o("show"), JsonObject)
            Dim src = If(movie, If(show, o))
            Dim it As New MediaItem With {
                .Title = If(Str(src, "title") <> "", Str(src, "title"), Str(src, "name")),
                .Year = Num(Str(src, "year")),
                .Kind = If(show IsNot Nothing, MediaKind.Series, KindOf(Str(o, "type")))}
            Dim ids = TryCast(src("ids"), JsonObject)
            Dim m = ReImdb.Match(If(ids IsNot Nothing, Str(ids, "imdb"), Str(src, "imdb") & " " & Str(src, "imdb_id") & " " & Str(src, "imdbId")))
            If m.Success Then it.ImdbId = m.Value.ToLowerInvariant()
            it.Season = Num(Part(o, "season")) : it.Episode = Num(Part(o, "episode"))
            If TypeOf o("episode") Is JsonObject Then it.Season = Num(Str(o("episode").AsObject(), "season"))
            If it.Season > 0 Then it.Kind = MediaKind.Series
            res.Add(it)
        Next
        Return res
    End Function

    Private Function Part(o As JsonObject, name As String) As String
        Dim v = TryCast(o(name), JsonObject)
        Return If(v IsNot Nothing, Str(v, "number"), Str(o, name))
    End Function

    Private Function Str(o As JsonObject, name As String) As String
        Dim v = TryCast(o(name), JsonValue)
        Return If(v Is Nothing, "", v.ToString())
    End Function
End Module
