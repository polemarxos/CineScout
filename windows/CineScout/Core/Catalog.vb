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
    Best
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
    Public Property Released As Date?
    Public Property Popularity As Double
    ''' <summary>Only for my list: the title it stands for, the line below it and its state.</summary>
    Public Property Item As MediaItem
    Public Property Note As String = ""
    Public Property Badge As String = ""
    Public Property BadgeKind As Integer

    ''' <summary>Titles from a plain text list have no IMDb number yet.</summary>
    Public ReadOnly Property Key As String
        Get
            Return If(Imdb <> "", Imdb, Title & "|" & Year)
        End Get
    End Property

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

''' <summary>Popular titles, posters and subtitles from Stremio's open add-ons. No account and no key.</summary>
Public Module Catalog
    Private ReadOnly Http As New HttpClient(NetEngine.Handler()) With {.Timeout = TimeSpan.FromSeconds(25)}
    Public Const Base As String = "https://v3-cinemeta.strem.io"
    Public Const SubBase As String = "https://opensubtitles-v3.strem.io"

    Public ReadOnly Genres As String() = {"Action", "Adventure", "Animation", "Biography", "Comedy", "Crime", "Documentary", "Drama", "Family", "Fantasy", "History", "Horror", "Mystery", "Romance", "Sci-Fi", "Sport", "Thriller", "War", "Western"}

    Private Const PageSize As Integer = 50

    Public Function ListUrl(kind As MediaKind, list As CatalogKind, genre As String, search As String, skip As Integer, Optional year As Integer = 0) As String
        Dim type = If(kind = MediaKind.Series, "series", "movie")
        If search <> "" Then Return $"{Base}/catalog/{type}/top/search={Uri.EscapeDataString(search)}.json"
        Dim extra As New List(Of String)
        If list = CatalogKind.Newest Then
            extra.Add("genre=" & year.ToString(CultureInfo.InvariantCulture))
        ElseIf genre <> "" Then
            extra.Add("genre=" & Uri.EscapeDataString(genre))
        End If
        If skip > 0 Then extra.Add("skip=" & skip.ToString(CultureInfo.InvariantCulture))
        Return $"{Base}/catalog/{type}/{If(list = CatalogKind.Newest, "year", "top")}" & If(extra.Count > 0, "/" & String.Join("&", extra), "") & ".json"
    End Function

    ''' <summary>
    ''' One part of a list, really in order, and whether there is more. The source sends its pages in an order of its own, so enough pages are read
    ''' together and sorted here: popular in parts of 200, best rated among the 500 most watched, newest one whole year after the other.
    ''' </summary>
    Public Async Function ListAsync(kind As MediaKind, list As CatalogKind, genre As String, search As String, part As Integer, ct As CancellationToken) As Task(Of (Items As List(Of CatalogEntry), More As Boolean))
        Dim now = Date.UtcNow
        If search <> "" Then Return (SortFound((Await PageAsync(ListUrl(kind, list, "", search, 0), kind, now, ct).ConfigureAwait(False)).Items, search, list), False)
        Dim year = Date.Now.Year - part, count = {4, 12, 10}(CInt(list)), first = If(list = CatalogKind.Popular, part * count, 0)
        Dim all As New List(Of CatalogEntry), more = True
        ' Four at a time; a page with nothing in it is the end.
        For i = first To first + count - 1 Step 4
            Dim some = Enumerable.Range(i, Math.Min(4, first + count - i)).Select(Function(n) PageAsync(ListUrl(kind, list, genre, "", n * PageSize, year), kind, now, ct)).ToArray()
            For Each p In Await Task.WhenAll(some).ConfigureAwait(False)
                all.AddRange(p.Items)
                If p.Raw = 0 Then more = False
            Next
            If Not more Then Exit For
        Next
        If list = CatalogKind.Newest Then more = part < 40
        If list = CatalogKind.Best Then more = False
        Return (Sort(all, list, genre, year), more)
    End Function

    ''' <summary>The order that the name of the list promises.</summary>
    Public Function Sort(all As IEnumerable(Of CatalogEntry), list As CatalogKind, genre As String, year As Integer) As List(Of CatalogEntry)
        Dim one = all.DistinctBy(Function(e) e.Imdb)
        Select Case list
            Case CatalogKind.Newest
                ' The source also sends a few of other years. What has no day comes last in its year.
                Return one.Where(Function(e) e.Year = year AndAlso (genre = "" OrElse e.Genres.Split(", ").Contains(genre))).
                    OrderByDescending(Function(e) If(e.Released, Date.MinValue)).ThenByDescending(Function(e) e.Popularity).ToList()
            Case CatalogKind.Best
                Return one.Where(Function(e) Stars(e) > 0).OrderByDescending(Function(e) Stars(e)).ThenByDescending(Function(e) e.Popularity).ToList()
            Case Else
                Return one.OrderByDescending(Function(e) e.Popularity).ToList()
        End Select
    End Function

    ''' <summary>A search: as the source sends it (best match first), newest first, or oldest first. What only resembles the words comes last.</summary>
    Public Function SortFound(all As List(Of CatalogEntry), search As String, list As CatalogKind) As List(Of CatalogEntry)
        If list = CatalogKind.Popular Then Return all
        Dim q = TextTools.Normalize(search).Replace(" ", "")
        Dim o = all.OrderBy(Function(e) If(TextTools.Normalize(e.Title).Replace(" ", "").Contains(q), 0, 1))
        Return If(list = CatalogKind.Newest, o.ThenByDescending(Function(e) e.Year), o.ThenBy(Function(e) If(e.Year = 0, 9999, e.Year))).ToList()
    End Function

    Private Function Stars(e As CatalogEntry) As Double
        Dim d As Double
        Return If(Double.TryParse(e.Rating, NumberStyles.Float, CultureInfo.InvariantCulture, d), d, 0)
    End Function

    Private ReadOnly Pages As New Concurrent.ConcurrentDictionary(Of String, (At As Date, Items As List(Of CatalogEntry), Raw As Integer))

    ''' <summary>Raw is how many the server sent. A page is kept for half an hour, so changing between lists is quick.</summary>
    Private Async Function PageAsync(url As String, kind As MediaKind, now As Date, ct As CancellationToken) As Task(Of (Items As List(Of CatalogEntry), Raw As Integer))
        Dim have As (At As Date, Items As List(Of CatalogEntry), Raw As Integer) = Nothing
        If Pages.TryGetValue(url, have) AndAlso (now - have.At).TotalMinutes < 30 Then Return (have.Items, have.Raw)
        Dim p = Parse(Await Http.GetStringAsync(url, ct).ConfigureAwait(False), kind, now)
        If Pages.Count > 300 Then Pages.Clear()
        Pages(url) = (now, p.Items, p.Raw)
        Return p
    End Function

    Public Function Parse(json As String, kind As MediaKind, now As Date) As (Items As List(Of CatalogEntry), Raw As Integer)
        Dim res As New List(Of CatalogEntry)
        Dim arr = TryCast(JsonNode.Parse(json)?("metas"), JsonArray)
        If arr Is Nothing Then Return (res, 0)
        For Each n In arr
            Dim o = TryCast(n, JsonObject)
            If o Is Nothing Then Continue For
            Dim e = Entry(o, kind)
            ' What is not out yet can't be found anywhere, so it is left out.
            If (e.Released.HasValue AndAlso e.Released.Value > now) OrElse e.Year > now.Year Then Continue For
            If kind = MediaKind.Movie AndAlso o.ContainsKey("released") AndAlso Not e.Released.HasValue Then Continue For
            If e.Title <> "" AndAlso e.Imdb.StartsWith("tt", StringComparison.Ordinal) Then res.Add(e)
        Next
        Return (res, arr.Count)
    End Function

    Private Function Entry(o As JsonObject, kind As MediaKind) As CatalogEntry
        Dim s = Function(k As String) If(TypeOf o(k) Is JsonValue, o(k).ToString(), "")
        Dim y = Regex.Match(If(s("year") <> "", s("year"), s("releaseInfo")), "\d{4}")
        Dim g = TryCast(If(o("genres"), o("genre")), JsonArray)
        Dim id = If(s("imdb_id") <> "", s("imdb_id"), s("id"))
        Dim day As Date, pop As Double
        Dim known = Date.TryParse(s("released"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, day)
        Double.TryParse(If(TryCast(o("popularities"), JsonObject)?("moviedb")?.ToString(), ""), NumberStyles.Float, CultureInfo.InvariantCulture, pop)
        Return New CatalogEntry With {
            .Imdb = id, .Title = s("name"), .Year = If(y.Success, Integer.Parse(y.Value), 0), .Kind = kind, .Poster = PosterUrl(id),
            .Released = If(known, day, CType(Nothing, Date?)), .Popularity = pop,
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

    ''' <summary>The person's own free key of subdl.com, a second place to look.</summary>
    Public Property SubdlKey As String = ""
    ''' <summary>SubDL did not take the key.</summary>
    Public Property SubdlRefused As Boolean

    ''' <summary>Subtitles in the wanted languages, in order, from every site. Those made for the same release come first. One site that is down does not matter.</summary>
    Public Async Function SubtitlesAsync(it As MediaItem, releaseTitle As String, ct As CancellationToken) As Task(Of List(Of SubtitleTrack))
        Dim id = Await FindImdbAsync(it, ct).ConfigureAwait(False)
        If id = "" OrElse (it.Kind = MediaKind.Series AndAlso (it.Season <= 0 OrElse it.Episode <= 0)) Then Return New List(Of SubtitleTrack)
        Dim all As New List(Of Task(Of List(Of SubtitleTrack))) From {OpenSubtitlesAsync(id, it, releaseTitle, ct)}
        If SubdlKey <> "" Then
            For Each lang In SubtitleLanguages
                all.Add(SubdlAsync(id, it, lang, releaseTitle, ct))
            Next
        End If
        Dim res As New List(Of SubtitleTrack), failed As Exception = Nothing
        For Each t In all
            Try
                res.AddRange(Await t.ConfigureAwait(False))
            Catch ex As Exception When Not ct.IsCancellationRequested AndAlso (TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is System.Text.Json.JsonException OrElse TypeOf ex Is InvalidOperationException)
                DebugLog.Write("subtitles", ex.GetType().Name & " " & ex.Message)
                failed = If(failed, ex)
            End Try
        Next
        ' Told only when nothing was found, so that a download asks again later.
        If res.Count = 0 AndAlso failed IsNot Nothing Then Throw New HttpRequestException(failed.Message, failed)
        Return SortSubtitles(res)
    End Function

    Public Function SortSubtitles(all As List(Of SubtitleTrack)) As List(Of SubtitleTrack)
        Return SubtitleLanguages.SelectMany(Function(lang) all.Where(Function(s) s.Language = lang).OrderByDescending(Function(s) s.Score).Take(20)).ToList()
    End Function

    Private Async Function OpenSubtitlesAsync(id As String, it As MediaItem, releaseTitle As String, ct As CancellationToken) As Task(Of List(Of SubtitleTrack))
        Dim u = SubBase & "/subtitles/" & If(it.Kind = MediaKind.Series, $"series/{id}:{it.Season}:{it.Episode}", "movie/" & id) & ".json"
        Return ParseSubtitles(Await Http.GetStringAsync(u, ct).ConfigureAwait(False), releaseTitle)
    End Function

    Private Async Function SubdlAsync(id As String, it As MediaItem, lang As String, releaseTitle As String, ct As CancellationToken) As Task(Of List(Of SubtitleTrack))
        Dim one = it.Kind = MediaKind.Series
        Dim u = $"https://api.subdl.com/api/v1/subtitles?api_key={Uri.EscapeDataString(SubdlKey)}&imdb_id={id}&type={If(one, "tv", "movie")}{If(one, $"&season_number={it.Season}&episode_number={it.Episode}&unpack=1", "")}&languages={SubSources.SubdlCode(lang)}&subs_per_page=30&releases=1&client=custom_integration"
        Using r = Await Http.GetAsync(u, ct).ConfigureAwait(False)
            If r.StatusCode = Net.HttpStatusCode.Unauthorized OrElse r.StatusCode = Net.HttpStatusCode.Forbidden Then SubdlRefused = True : Return New List(Of SubtitleTrack)
            Dim json = Await r.Content.ReadAsStringAsync(ct).ConfigureAwait(False)
            If SubSources.RefusedKey(json) Then SubdlRefused = True : Return New List(Of SubtitleTrack)
            If r.StatusCode <> Net.HttpStatusCode.NotFound Then r.EnsureSuccessStatusCode()
            SubdlRefused = False
            Return SubSources.ParseSubdl(json, lang, If(one, it.Season, 0), If(one, it.Episode, 0), releaseTitle)
        End Using
    End Function

    Public Function ParseSubtitles(json As String, releaseTitle As String) As List(Of SubtitleTrack)
        Dim arr = TryCast(JsonNode.Parse(json)?("subtitles"), JsonArray)
        If arr Is Nothing Then Return New List(Of SubtitleTrack)
        Dim want = SubSources.WordsOf(releaseTitle)
        Return SortSubtitles(arr.Select(Function(n) New SubtitleTrack With {.Language = Languages.Same(n("lang")?.ToString()), .Url = If(n("url")?.ToString(), ""), .Name = If(n("subtitleFileName")?.ToString(), ""), .Source = "OpenSubtitles"}).
            Where(Function(s) s.Url.StartsWith("https://", StringComparison.Ordinal)).Select(Function(s)
                                                                                                s.Score = SubSources.Score(s.Name, want)
                                                                                                Return s
                                                                                            End Function).ToList())
    End Function

    Public Function DownloadSubtitleAsync(s As SubtitleTrack, folder As String, ct As CancellationToken) As Task(Of String)
        IO.Directory.CreateDirectory(folder)
        Return SaveSubtitleAsync(s, IO.Path.Combine(folder, "sub-" & Guid.NewGuid().ToString("N").Substring(0, 8) & "." & Languages.Ext(s.Language)), ct)
    End Function

    ''' <summary>Always UTF-8 with a mark, which old players and televisions need for Greek. Adds the ending and returns the whole name.</summary>
    Public Async Function SaveSubtitleAsync(s As SubtitleTrack, target As String, ct As CancellationToken) As Task(Of String)
        Dim b = s.Data
        If b Is Nothing Then b = Await Http.GetByteArrayAsync(s.Url, ct).ConfigureAwait(False)
        Dim r = SubSources.Open(b, s.Ext, s.Season, s.Episode)
        Await IO.File.WriteAllTextAsync(target & r.Ext, r.Text, New Text.UTF8Encoding(True), ct).ConfigureAwait(False)
        Return target & r.Ext
    End Function
End Module
