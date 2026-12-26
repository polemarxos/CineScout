Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Net
Imports System.Net.Http
Imports System.Text
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

Public Class ProwlarrException
    Inherits Exception
    Public ReadOnly Property Code As Integer
    Public Sub New(code As Integer, message As String)
        MyBase.New(message)
        Me.Code = code
    End Sub
End Class

''' <summary>What a result opens as: a magnet link or the bytes of a .torrent/.nzb file.</summary>
Public Class DownloadTarget
    Public Property Magnet As String = ""
    Public Property Data As Byte() = Nothing
End Class

''' <summary>What a search has so far: the results in order, the indexers that are still asked, and those that gave only an error.</summary>
Public Class SearchPart
    Public ReadOnly Property List As List(Of Release)
    Public ReadOnly Property Waiting As List(Of String)
    Public ReadOnly Property Broken As List(Of String)
    Public Sub New(list As List(Of Release), waiting As IEnumerable(Of String), broken As IEnumerable(Of String))
        Me.List = list : Me.Waiting = waiting.ToList() : Me.Broken = broken.ToList()
    End Sub
End Class

Public Class ProwlarrClient
    Implements IDisposable

    Private ReadOnly _http As HttpClient
    Private ReadOnly _base As String
    Private ReadOnly _key As String

    Public Sub New(baseUrl As String, apiKey As String)
        _base = CleanUrl(baseUrl)
        _key = If(apiKey, "").Trim()
        _http = New HttpClient(NetEngine.Handler(redirects:=False)) With {.Timeout = TimeSpan.FromSeconds(150)}
    End Sub

    Public Shared Function CleanUrl(u As String) As String
        Dim s = If(u, "").Trim().TrimEnd("/"c)
        If s <> "" AndAlso Not s.Contains("://") Then s = "http://" & s
        Return s
    End Function

    Private Async Function SendAsync(method As HttpMethod, path As String, body As JsonNode, ct As CancellationToken) As Task(Of String)
        Using req As New HttpRequestMessage(method, _base & path)
            req.Headers.Add("X-Api-Key", _key)
            If body IsNot Nothing Then req.Content = New StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
            Using resp = Await _http.SendAsync(req, ct).ConfigureAwait(False)
                Dim text = Await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(False)
                If Not resp.IsSuccessStatusCode Then Throw New ProwlarrException(CInt(resp.StatusCode), ErrorText(text))
                Return text
            End Using
        End Using
    End Function

    Private Shared Function ErrorText(body As String) As String
        Try
            Dim n = JsonNode.Parse(body)
            If TypeOf n Is JsonArray AndAlso n.AsArray().Count > 0 Then n = n(0)
            If TypeOf n Is JsonObject Then Return If(n("message"), If(n("errorMessage"), JsonValue.Create("")))?.ToString()
        Catch ex As System.Text.Json.JsonException
        End Try
        Return ""
    End Function

    Public Async Function VersionAsync(ct As CancellationToken) As Task(Of String)
        Dim text = Await SendAsync(HttpMethod.Get, "/api/v1/system/status", Nothing, ct).ConfigureAwait(False)
        Try
            Return If(JsonNode.Parse(text)?("version")?.ToString(), "?")
        Catch ex As System.Text.Json.JsonException
            Throw New ProwlarrException(404, "")
        End Try
    End Function

    Public Async Function CountAsync(what As String, ct As CancellationToken) As Task(Of Integer)
        Dim a = JsonNode.Parse(Await SendAsync(HttpMethod.Get, "/api/v1/" & what, Nothing, ct).ConfigureAwait(False)).AsArray()
        Return a.Where(Function(x) x("enable") Is Nothing OrElse x("enable").GetValue(Of Boolean)()).Count()
    End Function

    ''' <summary>The queries tried for an item, in order, until one brings a matching result.</summary>
    Public Shared Function Queries(it As MediaItem) As List(Of (Type As String, Query As String))
        Dim q As New List(Of (Type As String, Query As String))
        Dim names = {it.Title, it.AltTitle}.Where(Function(t) Not String.IsNullOrWhiteSpace(t) AndAlso t <> it.ImdbId).ToList()
        For Each t In names
            If it.Kind = MediaKind.Series Then
                q.Add(("search", (t & " " & it.EpisodeCode()).Trim()))
            Else
                q.Add(("search", If(it.Year > 0, t & " " & it.Year.ToString(CultureInfo.InvariantCulture), t)))
            End If
        Next
        If it.ImdbId <> "" Then
            Dim x = "{ImdbId:" & it.ImdbId & "}"
            If it.Kind = MediaKind.Series Then
                If it.Season > 0 Then x &= "{Season:" & it.Season & "}"
                If it.Episode > 0 Then x &= "{Episode:" & it.Episode & "}"
                q.Add(("tvsearch", x))
            Else
                q.Add(("movie", x))
            End If
        End If
        If it.Kind = MediaKind.Series Then
            If it.Episode > 0 AndAlso names.Count > 0 Then q.Add(("search", names(0) & " S" & it.Season.ToString("00", CultureInfo.InvariantCulture)))
        ElseIf it.Year > 0 AndAlso names.Count > 0 Then
            q.Add(("search", names(0)))
        End If
        Return q.Distinct().ToList()
    End Function

    ''' <summary>
    ''' Every indexer is asked by itself, because Prowlarr answers a question to all of them only after the slowest one. Each goes through
    ''' the queries at its own speed, until one of them all has brought a good result. What has come so far goes to part.
    ''' An indexer that fails is left out; the search fails only when all of them do.
    ''' </summary>
    Public Async Function SearchAsync(it As MediaItem, preferred As Integer, ct As CancellationToken, Optional part As IProgress(Of SearchPart) = Nothing) As Task(Of List(Of Release))
        Dim all As New Dictionary(Of String, Release), lock As New Object, broken As New List(Of String), failed As Exception = Nothing
        Dim sorted = Function() all.Values.OrderByDescending(Function(r) Matcher.Rank(r, preferred)).ToList()
        Dim whom = JsonNode.Parse(Await SendAsync(HttpMethod.Get, "/api/v1/indexer", Nothing, ct).ConfigureAwait(False)).AsArray().
            Where(Function(x) x("enable") Is Nothing OrElse x("enable").GetValue(Of Boolean)()).Select(Function(x) (Id:=x("id").GetValue(Of Integer)(), Name:=If(x("name")?.ToString(), ""))).ToList()
        If whom.Count = 0 Then whom.Add((0, "")) ' one question to all
        Dim waiting = whom.ToList()
        Dim tell = Sub() part?.Report(New SearchPart(sorted(), waiting.Select(Function(w) w.Name), broken)) ' only inside the lock
        SyncLock lock
            tell()
        End SyncLock
        Using turns As New SemaphoreSlim(16)
            Dim ask = Async Function(w As (Id As Integer, Name As String)) As Task
                          Dim answered = False
                          For Each q In Queries(it)
                              Dim path = $"/api/v1/search?query={Uri.EscapeDataString(q.Query)}&type={q.Type}&categories={If(it.Kind = MediaKind.Series, 5000, 2000)}&limit=100&offset=0"
                              Await turns.WaitAsync(ct).ConfigureAwait(False)
                              Dim clock = Diagnostics.Stopwatch.StartNew(), got As List(Of Release) = Nothing, problem As Exception = Nothing
                              Try
                                  got = ParseReleases(Await SendAsync(HttpMethod.Get, path & If(w.Id = 0, "", "&indexerIds=" & w.Id), Nothing, ct).ConfigureAwait(False))
                              Catch ex As Exception When Not ct.IsCancellationRequested
                                  problem = ex
                              Finally
                                  turns.Release()
                              End Try
                              DebugLog.Write("search", $"{w.Name}: {If(got Is Nothing, "no answer", got.Count & " results")} after {clock.ElapsedMilliseconds} ms")
                              SyncLock lock
                                  If got Is Nothing Then
                                      If Not answered Then broken.Add(w.Name) : failed = If(failed, problem)
                                      Exit For
                                  End If
                                  answered = True
                                  For Each r In got
                                      r.Match = Matcher.Score(it, r.Title)
                                      If q.Type <> "search" AndAlso r.Match = 0 Then r.Match = 1
                                      Dim k = r.IndexerId & "|" & r.Guid
                                      Dim old As Release = Nothing
                                      If Not all.TryGetValue(k, old) OrElse old.Match < r.Match Then all(k) = r
                                  Next
                                  If all.Values.Any(Function(r) r.Match = 2 AndAlso (r.Seeders > 0 OrElse r.Protocol <> "torrent")) Then Exit For
                                  If got.Count > 0 Then tell()
                              End SyncLock
                          Next
                          SyncLock lock
                              waiting.Remove(w) : tell()
                          End SyncLock
                      End Function
            Await Task.WhenAll(whom.Select(ask).ToList()).ConfigureAwait(False)
        End Using
        If broken.Count = whom.Count AndAlso failed IsNot Nothing Then Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw()
        DebugLog.Write("search", $"{all.Count} results, {all.Values.Where(Function(r) r.Match > 0).Count()} of them fit")
        Return sorted()
    End Function

    Public Shared Function ParseReleases(json As String) As List(Of Release)
        Dim res As New List(Of Release)
        Dim arr = TryCast(JsonNode.Parse(json), JsonArray)
        If arr Is Nothing Then Return res
        For Each n In arr
            Dim s = Function(k As String) If(n(k)?.ToString(), "")
            Dim num = Function(k As String) As Long
                          Dim d = 0.0
                          Double.TryParse(s(k), NumberStyles.Float, CultureInfo.InvariantCulture, d)
                          Return CLng(d)
                      End Function
            Dim magnet = s("magnetUrl"), dl = s("downloadUrl"), guid = s("guid")
            If magnet = "" AndAlso guid.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) Then magnet = guid
            res.Add(New Release With {
                .Guid = guid, .IndexerId = CInt(num("indexerId")), .Indexer = s("indexer"), .Title = s("title"),
                .Size = num("size"), .Seeders = CInt(num("seeders")), .Leechers = CInt(num("leechers")), .AgeDays = CInt(num("age")),
                .Protocol = If(s("protocol") = "", "torrent", s("protocol")), .DownloadUrl = dl, .MagnetUrl = magnet, .InfoUrl = s("infoUrl")})
        Next
        Return res
    End Function

    ''' <summary>Prowlarr hands the release to its own download client (qBittorrent, Transmission…).</summary>
    Public Async Function GrabAsync(r As Release, ct As CancellationToken) As Task
        Dim body As New JsonObject From {{"guid", JsonValue.Create(r.Guid)}, {"indexerId", JsonValue.Create(r.IndexerId)}}
        Await SendAsync(HttpMethod.Post, "/api/v1/search", body, ct).ConfigureAwait(False)
    End Function

    ''' <summary>Follows Prowlarr's link by hand, because it often ends in a magnet: address.</summary>
    Public Async Function ResolveAsync(r As Release, ct As CancellationToken) As Task(Of DownloadTarget)
        Dim u = If(r.MagnetUrl <> "", r.MagnetUrl, r.DownloadUrl)
        For hop = 0 To 6
            If u.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase) Then Return New DownloadTarget With {.Magnet = u}
            Dim target As Uri = Nothing
            If Not Uri.TryCreate(u, UriKind.Absolute, target) OrElse (target.Scheme <> "http" AndAlso target.Scheme <> "https") Then Exit For
            Using req As New HttpRequestMessage(HttpMethod.Get, target)
                If u.StartsWith(_base & "/", StringComparison.OrdinalIgnoreCase) Then req.Headers.Add("X-Api-Key", _key)
                Using resp = Await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(False)
                    Dim code = CInt(resp.StatusCode)
                    If code >= 300 AndAlso code < 400 AndAlso resp.Headers.Location IsNot Nothing Then
                        u = If(resp.Headers.Location.IsAbsoluteUri, resp.Headers.Location.OriginalString, New Uri(target, resp.Headers.Location).ToString())
                        Continue For
                    End If
                    If Not resp.IsSuccessStatusCode Then Throw New ProwlarrException(code, "")
                    If If(resp.Content.Headers.ContentLength, 0) > 50_000_000 Then Exit For
                    Return New DownloadTarget With {.Data = Await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(False)}
                End Using
            End Using
        Next
        Throw New ProwlarrException(0, "")
    End Function

    ''' <summary>Sets the login of the web page. Until this is done nobody can sign in to it.</summary>
    Public Async Function SetLoginAsync(user As String, password As String, ct As CancellationToken) As Task
        Dim cfg = JsonNode.Parse(Await SendAsync(HttpMethod.Get, "/api/v1/config/host", Nothing, ct).ConfigureAwait(False)).AsObject()
        cfg("authenticationMethod") = "forms"
        cfg("authenticationRequired") = "enabled"
        cfg("username") = user
        cfg("password") = password
        cfg("passwordConfirmation") = password
        Await SendAsync(HttpMethod.Put, "/api/v1/config/host/" & cfg("id").ToString(), cfg, ct).ConfigureAwait(False)
    End Function

    ''' <summary>Sends Prowlarr's own traffic through the network engine. It keeps the setting, so with the engine off it can't get out.</summary>
    Public Async Function SetProxyAsync(on_ As Boolean, port As Integer, password As String, ct As CancellationToken) As Task
        Dim cfg = JsonNode.Parse(Await SendAsync(HttpMethod.Get, "/api/v1/config/host", Nothing, ct).ConfigureAwait(False)).AsObject()
        If Not on_ AndAlso Not cfg("proxyEnabled").GetValue(Of Boolean)() Then Return
        cfg("proxyEnabled") = on_
        If on_ Then
            cfg("proxyType") = "http" : cfg("proxyHostname") = "127.0.0.1" : cfg("proxyPort") = port
            cfg("proxyUsername") = "cinescout" : cfg("proxyPassword") = password
            cfg("proxyBypassFilter") = "" : cfg("proxyBypassLocalAddresses") = True
        End If
        cfg("passwordConfirmation") = cfg("password")?.DeepClone()
        Await SendAsync(HttpMethod.Put, "/api/v1/config/host/" & cfg("id").ToString(), cfg, ct).ConfigureAwait(False)
    End Function

    Public Async Function ShutdownAsync(ct As CancellationToken) As Task
        Await SendAsync(HttpMethod.Post, "/api/v1/system/shutdown", Nothing, ct).ConfigureAwait(False)
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        _http.Dispose()
    End Sub
End Class
