Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Net
Imports System.Net.Http
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

Public Class TitlePicture
    Public Property Small As String = ""
    Public Property Large As String = ""
End Class

Public Class TitleTrailer
    Public Property Id As String = ""
    Public Property Name As String = ""
    Public ReadOnly Property Url As String
        Get
            Return "https://www.youtube.com/watch?v=" & Id
        End Get
    End Property
    Public ReadOnly Property Thumb As String
        Get
            Return "https://i.ytimg.com/vi/" & Id & "/mqdefault.jpg"
        End Get
    End Property
End Class

Public Class TitleReview
    Public Property Author As String = ""
    ''' <summary>0 to 10, 0 = none given.</summary>
    Public Property Rating As Integer
    Public Property Written As String = ""
    Public Property Text As String = ""
End Class

''' <summary>Everything the page of a title shows. The phone app fills the same fields by the same rules.</summary>
Public Class TitleInfo
    Public Property Description As String = ""
    Public Property Genres As String = ""
    Public Property Rating As String = ""
    Public Property Runtime As String = ""
    Public Property Year As String = ""
    Public Property Cast As String = ""
    Public Property Director As String = ""
    Public Property Writer As String = ""
    Public Property Country As String = ""
    Public Property Awards As String = ""
    Public Property Backdrop As String = ""
    Public ReadOnly Property Trailers As New List(Of TitleTrailer)
    Public ReadOnly Property Pictures As New List(Of TitlePicture)
    Public ReadOnly Property Reviews As New List(Of TitleReview)
    ''' <summary>The film is not out for home viewing yet. Only TMDB tells this.</summary>
    Public Property OnlyCinema As Boolean
    ''' <summary>TMDB did not accept the key.</summary>
    Public Property BadKey As Boolean
End Class

''' <summary>Description, cast, trailers, pictures and reviews. Without a key from Cinemeta and TVmaze; with the person's own free TMDB key also from there.</summary>
Public Module TitleInfos
    Private ReadOnly Http As New HttpClient(NetEngine.Handler()) With {.Timeout = TimeSpan.FromSeconds(25)}
    Private Const Tmdb As String = "https://api.themoviedb.org/3"
    Private Const TmdbPictures As String = "https://image.tmdb.org/t/p/"

    Public Async Function LoadAsync(kind As MediaKind, imdb As String, greek As Boolean, key As String, ct As CancellationToken) As Task(Of TitleInfo)
        Dim i As New TitleInfo(), problem As Exception = Nothing, type = If(kind = MediaKind.Series, "series", "movie")
        Try
            AddMeta(i, Await Http.GetStringAsync($"{Catalog.Base}/meta/{type}/{imdb}.json", ct).ConfigureAwait(False))
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is JsonException
            problem = ex
        End Try
        If key <> "" Then
            Try
                Dim found = JsonNode.Parse(Await AskAsync($"/find/{imdb}?external_source=imdb_id", key, ct).ConfigureAwait(False)), tv = kind = MediaKind.Series
                Dim id = TryCast(found(If(tv, "tv_results", "movie_results")), JsonArray)?.FirstOrDefault()?("id")?.ToString()
                If id IsNot Nothing Then
                    Dim path = $"/{If(tv, "tv", "movie")}/{id}"
                    AddTmdb(i, Await AskAsync($"{path}?append_to_response=videos,images,credits{If(tv, "", ",release_dates,watch/providers")}&language={If(greek, "el-GR", "en-US")}&include_image_language=en,null&include_video_language=el,en", key, ct).ConfigureAwait(False))
                    AddReviews(i, Await AskAsync(path & "/reviews", key, ct).ConfigureAwait(False))
                End If
                problem = Nothing
            Catch ex As HttpRequestException When ex.StatusCode.HasValue AndAlso ex.StatusCode.Value = HttpStatusCode.Unauthorized
                i.BadKey = True
            Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is JsonException OrElse TypeOf ex Is InvalidOperationException
                DebugLog.Write("title", "TMDB: " & ex.Message)
            End Try
        End If
        If kind = MediaKind.Series AndAlso i.Pictures.Count < 2 Then
            Try
                Dim show = JsonNode.Parse(Await Http.GetStringAsync("https://api.tvmaze.com/lookup/shows?imdb=" & imdb, ct).ConfigureAwait(False))?("id")?.ToString()
                If show IsNot Nothing Then AddMaze(i, Await Http.GetStringAsync($"https://api.tvmaze.com/shows/{show}/images", ct).ConfigureAwait(False))
            Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is JsonException OrElse TypeOf ex Is InvalidOperationException
            End Try
        End If
        If problem IsNot Nothing Then Throw New HttpRequestException(problem.Message, problem)
        Return i
    End Function

    ' The short key goes into the address, the long "read access token" into a header.
    Private Async Function AskAsync(path As String, key As String, ct As CancellationToken) As Task(Of String)
        Using q As New HttpRequestMessage(HttpMethod.Get, Tmdb & path & If(key.Length > 60, "", If(path.Contains("?"c), "&", "?") & "api_key=" & Uri.EscapeDataString(key)))
            If key.Length > 60 Then q.Headers.TryAddWithoutValidation("Authorization", "Bearer " & key)
            Using r = Await Http.SendAsync(q, ct).ConfigureAwait(False)
                r.EnsureSuccessStatusCode()
                Return Await r.Content.ReadAsStringAsync(ct).ConfigureAwait(False)
            End Using
        End Using
    End Function

    Public Function PictureAsync(url As String, ct As CancellationToken) As Task(Of Byte())
        Return Http.GetByteArrayAsync(url, ct)
    End Function

    Private Function S(n As JsonNode, k As String) As String
        Return If(TypeOf n?(k) Is JsonValue, n(k).ToString().Trim(), "")
    End Function

    Private Function A(n As JsonNode, k As String) As IEnumerable(Of JsonNode)
        Return If(TryCast(n?(k), JsonArray), New JsonArray()).Where(Function(x) x IsNot Nothing)
    End Function

    Private Function Names(n As JsonNode, k As String) As String
        Dim l = A(n, k).Select(Function(x) x.ToString()).Where(Function(x) x <> "").ToList()
        Return If(l.Count > 0, String.Join(", ", l), S(n, k))
    End Function

    Public Sub AddMeta(i As TitleInfo, json As String)
        Dim m = JsonNode.Parse(json)?("meta")
        If m Is Nothing Then Return
        i.Description = S(m, "description") : i.Rating = S(m, "imdbRating") : i.Runtime = S(m, "runtime")
        i.Year = If(S(m, "releaseInfo") <> "", S(m, "releaseInfo"), S(m, "year"))
        i.Genres = Names(m, If(m("genres") IsNot Nothing, "genres", "genre"))
        i.Cast = Names(m, "cast") : i.Director = Names(m, "director") : i.Writer = Names(m, "writer")
        i.Country = S(m, "country") : i.Awards = S(m, "awards") : i.Backdrop = S(m, "background")
        If i.Backdrop <> "" Then i.Pictures.Add(New TitlePicture With {.Small = i.Backdrop.Replace("/background/medium/", "/background/small/"), .Large = i.Backdrop})
        For Each t In A(m, "trailers")
            AddTrailer(i, S(t, "source"), "")
        Next
    End Sub

    Private Sub AddTrailer(i As TitleInfo, id As String, name As String)
        If id = "" OrElse Not id.All(Function(c) Char.IsAsciiLetterOrDigit(c) OrElse c = "-"c OrElse c = "_"c) OrElse i.Trailers.Any(Function(t) t.Id = id) OrElse i.Trailers.Count >= 8 Then Return
        i.Trailers.Add(New TitleTrailer With {.Id = id, .Name = name})
    End Sub

    Public Sub AddTmdb(i As TitleInfo, json As String)
        Dim m = JsonNode.Parse(json)
        If S(m, "overview") <> "" Then i.Description = S(m, "overview")
        i.OnlyCinema = Fakes.OnlyInCinemas(m, Date.UtcNow.Date)
        If i.Runtime = "" AndAlso Val(S(m, "runtime")) > 0 Then i.Runtime = S(m, "runtime") & " min"
        Dim g = A(m, "genres").Select(Function(x) S(x, "name")).Where(Function(x) x <> "").ToList()
        If g.Count > 0 Then i.Genres = String.Join(", ", g)
        Dim people = A(m("credits"), "cast").Take(12).Select(Function(x) S(x, "name") & If(S(x, "character") = "", "", " (" & S(x, "character") & ")")).ToList()
        If people.Count > 0 Then i.Cast = String.Join(", ", people)
        ' Official trailers first, then the ones that were known already.
        Dim before = i.Trailers.ToList()
        i.Trailers.Clear()
        For Each t In A(m("videos"), "results").Where(Function(x) S(x, "site") = "YouTube" AndAlso (S(x, "type") = "Trailer" OrElse S(x, "type") = "Teaser")).
            OrderBy(Function(x) If(S(x, "type") = "Trailer", 0, 2) + If(S(x, "official") = "true", 0, 1))
            AddTrailer(i, S(t, "key"), S(t, "name"))
        Next
        For Each t In before
            AddTrailer(i, t.Id, t.Name)
        Next
        Dim pics = A(m("images"), "backdrops").Select(Function(x) S(x, "file_path")).Where(Function(x) x.StartsWith("/"c)).Take(24).ToList()
        If pics.Count > 0 Then
            i.Pictures.Clear()
            i.Pictures.AddRange(pics.Select(Function(p) New TitlePicture With {.Small = TmdbPictures & "w300" & p, .Large = TmdbPictures & "w1280" & p}))
            If i.Backdrop = "" Then i.Backdrop = i.Pictures(0).Large
        End If
    End Sub

    Public Sub AddReviews(i As TitleInfo, json As String)
        For Each r In A(JsonNode.Parse(json), "results").Take(20)
            Dim n As Double, day = S(r, "created_at")
            Double.TryParse(S(r("author_details"), "rating"), NumberStyles.Float, CultureInfo.InvariantCulture, n)
            If S(r, "content") = "" Then Continue For
            i.Reviews.Add(New TitleReview With {.Author = S(r, "author"), .Rating = CInt(Math.Floor(n)), .Written = If(day.Length >= 10, day.Substring(0, 10), ""), .Text = S(r, "content").ReplaceLineEndings(vbLf).Replace("**", "").Replace("__", "")})
        Next
    End Sub

    ''' <summary>Scenes of a series first, posters after them.</summary>
    Public Sub AddMaze(i As TitleInfo, json As String)
        Dim arr = TryCast(JsonNode.Parse(json), JsonArray)
        If arr Is Nothing Then Return
        For Each p In arr.Where(Function(x) S(x, "type") = "background" OrElse S(x, "type") = "poster").OrderBy(Function(x) If(S(x, "type") = "background", 0, 1)).Take(23)
            Dim big = S(p("resolutions")?("original"), "url"), small = S(p("resolutions")?("medium"), "url")
            If big.StartsWith("https://", StringComparison.Ordinal) Then i.Pictures.Add(New TitlePicture With {.Small = If(small = "", big, small), .Large = big})
        Next
    End Sub

    ''' <summary>One text with everything, to compare both apps in the tests.</summary>
    Public Function Flat(i As TitleInfo) As String
        Return String.Join(vbLf, {i.Description, i.Genres, i.Rating, i.Runtime, i.Year, i.Cast, i.Director, i.Writer, i.Country, i.Awards, i.Backdrop}.
            Concat(i.Trailers.Select(Function(t) $"T {t.Id} {t.Name}")).Concat(i.Pictures.Select(Function(p) $"P {p.Small} {p.Large}")).
            Concat(i.Reviews.Select(Function(r) $"R {r.Author} {r.Rating} {r.Written} {r.Text.Replace(vbLf, "/")}")))
    End Function
End Module
