Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Net.Http
Imports System.Text.Json.Nodes
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks

Public Enum CatalogKind
    Popular
    Newest
    Featured
End Enum

Public Class CatalogEntry
    Public Property Imdb As String = ""
    Public Property Title As String = ""
    Public Property Year As Integer
    Public Property Kind As MediaKind
    Public Property Poster As String = ""
    Public Property Rating As String = ""
    Public Property Description As String = ""
    Public Property Genres As String = ""

    Public Function ToItem() As MediaItem
        Return New MediaItem With {.Title = Title, .Year = Year, .Kind = Kind, .ImdbId = Imdb}
    End Function
End Class

Public Class EpisodeInfo
    Public Property Season As Integer
    Public Property Number As Integer
    Public Property Title As String = ""
    Public Property Aired As Date?
End Class

Public Class SubtitleTrack
    Public Property Language As String = ""
    Public Property Name As String = ""
    Public Property Url As String = ""
End Class

''' <summary>Popular titles, posters and subtitles from Stremio's open add-ons. No account and no key.</summary>
Public Module Catalog
    Private ReadOnly Http As New HttpClient(NetEngine.Handler()) With {.Timeout = TimeSpan.FromSeconds(25)}
    Public Const Base As String = "https://v3-cinemeta.strem.io"
    Public Const SubBase As String = "https://opensubtitles-v3.strem.io"

    Public ReadOnly Genres As String() = {"Action", "Adventure", "Animation", "Biography", "Comedy", "Crime", "Documentary", "Drama", "Family", "Fantasy", "History", "Horror", "Mystery", "Romance", "Sci-Fi", "Sport", "Thriller", "War", "Western"}

    Public Function ListUrl(kind As MediaKind, list As CatalogKind, genre As String, search As String, skip As Integer) As String
        Dim type = If(kind = MediaKind.Series, "series", "movie")
        If search <> "" Then Return $"{Base}/catalog/{type}/top/search={Uri.EscapeDataString(search)}.json"
        Dim id = {"top", "year", "imdbRating"}(CInt(list))
        Dim extra As New List(Of String)
        If list = CatalogKind.Newest Then
            extra.Add("genre=" & Date.Now.Year.ToString(CultureInfo.InvariantCulture))
        ElseIf genre <> "" Then
            extra.Add("genre=" & Uri.EscapeDataString(genre))
        End If
        If skip > 0 Then extra.Add("skip=" & skip.ToString(CultureInfo.InvariantCulture))
        Return $"{Base}/catalog/{type}/{id}" & If(extra.Count > 0, "/" & String.Join("&", extra), "") & ".json"
    End Function

    ''' <summary>Raw is how many the server sent, which is what the next page skips.</summary>
    Public Async Function ListAsync(kind As MediaKind, list As CatalogKind, genre As String, search As String, skip As Integer, ct As CancellationToken) As Task(Of (Items As List(Of CatalogEntry), Raw As Integer))
        Return Parse(Await Http.GetStringAsync(ListUrl(kind, list, genre, search, skip), ct).ConfigureAwait(False), kind, Date.UtcNow)
    End Function

    Public Function Parse(json As String, kind As MediaKind, now As Date) As (Items As List(Of CatalogEntry), Raw As Integer)
        Dim res As New List(Of CatalogEntry)
        Dim arr = TryCast(JsonNode.Parse(json)?("metas"), JsonArray)
        If arr Is Nothing Then Return (res, 0)
        For Each n In arr
            Dim o = TryCast(n, JsonObject)
            If o Is Nothing Then Continue For
            ' Films that are not out yet can't be found anywhere, so they are left out.
            If kind = MediaKind.Movie AndAlso o.ContainsKey("released") Then
                Dim d As Date
                If Not Date.TryParse(If(o("released")?.ToString(), ""), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, d) OrElse d > now Then Continue For
            End If
            Dim e = Entry(o, kind)
            If e.Title <> "" AndAlso e.Imdb.StartsWith("tt", StringComparison.Ordinal) Then res.Add(e)
        Next
        Return (res, arr.Count)
    End Function

    Private Function Entry(o As JsonObject, kind As MediaKind) As CatalogEntry
        Dim s = Function(k As String) If(TypeOf o(k) Is JsonValue, o(k).ToString(), "")
        Dim y = Regex.Match(If(s("year") <> "", s("year"), s("releaseInfo")), "\d{4}")
        Dim g = TryCast(If(o("genres"), o("genre")), JsonArray)
        Dim id = If(s("imdb_id") <> "", s("imdb_id"), s("id"))
        Return New CatalogEntry With {
            .Imdb = id, .Title = s("name"), .Year = If(y.Success, Integer.Parse(y.Value), 0), .Kind = kind, .Poster = PosterUrl(id),
            .Rating = s("imdbRating"), .Description = s("description"), .Genres = If(g Is Nothing, "", String.Join(", ", g.Select(Function(x) x?.ToString())))}
    End Function

    Public Function PosterUrl(imdb As String) As String
        Return "https://images.metahub.space/poster/small/" & imdb & "/img"
    End Function

    Public Async Function MetaAsync(kind As MediaKind, imdb As String, ct As CancellationToken) As Task(Of CatalogEntry)
        Dim o = TryCast(JsonNode.Parse(Await Http.GetStringAsync($"{Base}/meta/{If(kind = MediaKind.Series, "series", "movie")}/{imdb}.json", ct).ConfigureAwait(False))?("meta"), JsonObject)
        Return If(o Is Nothing, Nothing, Entry(o, kind))
    End Function

    ''' <summary>Finds the IMDb number of a title that came from a plain text list. Only a sure match counts.</summary>
    Public Async Function FindImdbAsync(it As MediaItem, ct As CancellationToken) As Task(Of String)
        If it.ImdbId <> "" Then Return it.ImdbId
        Dim found = (Await ListAsync(it.Kind, CatalogKind.Popular, "", it.Title, 0, ct).ConfigureAwait(False)).Items
        Dim t = TextTools.Normalize(it.Title)
        Dim m = found.FirstOrDefault(Function(e) TextTools.Normalize(e.Title) = t AndAlso (it.Year = 0 OrElse Math.Abs(e.Year - it.Year) <= 1))
        Return If(m?.Imdb, "")
    End Function

    ''' <summary>All episodes in order: season 1, 2, 3 … and the specials (season 0) last.</summary>
    Public Async Function EpisodesAsync(imdb As String, ct As CancellationToken) As Task(Of List(Of EpisodeInfo))
        Return ParseEpisodes(Await Http.GetStringAsync($"{Base}/meta/series/{imdb}.json", ct).ConfigureAwait(False))
    End Function

    Public Function ParseEpisodes(json As String) As List(Of EpisodeInfo)
        Dim res As New List(Of EpisodeInfo), seen As New HashSet(Of (Integer, Integer))
        Dim arr = TryCast(JsonNode.Parse(json)?("meta")?("videos"), JsonArray)
        If arr Is Nothing Then Return res
        For Each n In arr
            Dim s = Function(k As String) If(TypeOf n(k) Is JsonValue, n(k).ToString(), "")
            Dim e As New EpisodeInfo With {.Title = If(s("name") <> "", s("name"), s("title"))}
            Dim season, number As Integer, d As Date
            If Not Integer.TryParse(s("season"), season) OrElse Not Integer.TryParse(If(s("episode") <> "", s("episode"), s("number")), number) OrElse number <= 0 OrElse Not seen.Add((season, number)) Then Continue For
            e.Season = season : e.Number = number
            If Date.TryParse(If(s("released") <> "", s("released"), s("firstAired")), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, d) Then e.Aired = d
            res.Add(e)
        Next
        Return res.OrderBy(Function(x) If(x.Season = 0, Integer.MaxValue, x.Season)).ThenBy(Function(x) x.Number).ToList()
    End Function

    ''' <summary>The first aired episode that was not watched. Specials are never chosen by themselves.</summary>
    Public Function NextEpisode(all As List(Of EpisodeInfo), watched As Func(Of Integer, Integer, Boolean), now As Date) As EpisodeInfo
        Dim main = all.Where(Function(x) x.Season > 0 AndAlso (Not x.Aired.HasValue OrElse x.Aired.Value <= now)).ToList()
        Return If(main.FirstOrDefault(Function(x) Not watched(x.Season, x.Number)), main.FirstOrDefault())
    End Function

    ''' <summary>The episode after this one that is already on the air.</summary>
    Public Function Following(all As List(Of EpisodeInfo), season As Integer, number As Integer, now As Date) As EpisodeInfo
        Return all.Where(Function(x) x.Season > 0 AndAlso (Not x.Aired.HasValue OrElse x.Aired.Value <= now) AndAlso (x.Season > season OrElse (x.Season = season AndAlso x.Number > number))).FirstOrDefault()
    End Function

    ''' <summary>The poster, or Nothing when nobody has one. Titles that few people know are often missing from the first source.</summary>
    Public Async Function PosterAsync(imdb As String, ct As CancellationToken) As Task(Of Byte())
        Using r = Await Http.GetAsync(PosterUrl(imdb), ct).ConfigureAwait(False)
            If r.IsSuccessStatusCode Then Return Await r.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(False)
            If r.StatusCode <> Net.HttpStatusCode.NotFound Then r.EnsureSuccessStatusCode()
        End Using
        Dim other = OtherPoster(Await Http.GetStringAsync($"https://v3.sg.media-imdb.com/suggestion/x/{imdb}.json", ct).ConfigureAwait(False), imdb)
        Return If(other = "", Nothing, Await Http.GetByteArrayAsync(other, ct).ConfigureAwait(False))
    End Function

    ''' <summary>The picture of this title in IMDb's answer, in a small size, or "".</summary>
    Public Function OtherPoster(json As String, imdb As String) As String
        Try
            Dim hit = TryCast(JsonNode.Parse(json)?("d"), JsonArray)?.FirstOrDefault(Function(x) x?("id")?.ToString() = imdb)
            Dim u = If(hit?("i")?("imageUrl")?.ToString(), "")
            If Not u.StartsWith("https://m.media-amazon.com/", StringComparison.Ordinal) Then Return ""
            Return u.Replace("._V1_.jpg", "._V1_UX300_.jpg")
        Catch ex As Exception When TypeOf ex Is System.Text.Json.JsonException OrElse TypeOf ex Is InvalidOperationException
            Return ""
        End Try
    End Function

    ''' <summary>The wanted languages in order; the first one shows by itself.</summary>
    Public Property SubtitleLanguages As String() = {"ell", "eng"}

    ''' <summary>Subtitles in the wanted languages, in order. Those made for the same release come first.</summary>
    Public Async Function SubtitlesAsync(it As MediaItem, releaseTitle As String, ct As CancellationToken) As Task(Of List(Of SubtitleTrack))
        Dim id = Await FindImdbAsync(it, ct).ConfigureAwait(False)
        If id = "" OrElse (it.Kind = MediaKind.Series AndAlso (it.Season <= 0 OrElse it.Episode <= 0)) Then Return New List(Of SubtitleTrack)
        Dim u = SubBase & "/subtitles/" & If(it.Kind = MediaKind.Series, $"series/{id}:{it.Season}:{it.Episode}", "movie/" & id) & ".json"
        Return ParseSubtitles(Await Http.GetStringAsync(u, ct).ConfigureAwait(False), releaseTitle)
    End Function

    Public Function ParseSubtitles(json As String, releaseTitle As String) As List(Of SubtitleTrack)
        Dim arr = TryCast(JsonNode.Parse(json)?("subtitles"), JsonArray)
        If arr Is Nothing Then Return New List(Of SubtitleTrack)
        Dim want = TextTools.Normalize(releaseTitle).Split(" "c).ToHashSet()
        Dim all = arr.Select(Function(n) New SubtitleTrack With {.Language = Languages.Same(n("lang")?.ToString()), .Url = If(n("url")?.ToString(), ""), .Name = If(n("subtitleFileName")?.ToString(), "")}).
            Where(Function(s) s.Url.StartsWith("https://", StringComparison.Ordinal)).ToList()
        Dim res As New List(Of SubtitleTrack)
        For Each lang In SubtitleLanguages
            res.AddRange(all.Where(Function(s) s.Language = lang).
                OrderByDescending(Function(s) TextTools.Normalize(s.Name).Split(" "c).Distinct().Count(Function(w) want.Contains(w))).Take(12))
        Next
        Return res
    End Function

    Public Async Function DownloadSubtitleAsync(s As SubtitleTrack, folder As String, ct As CancellationToken) As Task(Of String)
        IO.Directory.CreateDirectory(folder)
        Dim f = IO.Path.Combine(folder, "sub-" & Guid.NewGuid().ToString("N").Substring(0, 8) & "." & s.Language & ".srt")
        Await SaveSubtitleAsync(s, f, ct).ConfigureAwait(False)
        Return f
    End Function

    ''' <summary>Always UTF-8 with a mark, which old players and televisions need for Greek.</summary>
    Public Async Function SaveSubtitleAsync(s As SubtitleTrack, target As String, ct As CancellationToken) As Task
        Dim text = ListParser.Decode(Await Http.GetByteArrayAsync(s.Url, ct).ConfigureAwait(False))
        If String.IsNullOrWhiteSpace(text) Then Throw New IO.IOException("empty")
        Await IO.File.WriteAllTextAsync(target, text, New Text.UTF8Encoding(True), ct).ConfigureAwait(False)
    End Function
End Module
