Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Threading
Imports System.Threading.Tasks
Imports Xunit

Public Class CoreTests
    Private Shared Function Data(name As String) As String
        Return Path.Combine(AppContext.BaseDirectory, "data", name)
    End Function

    <Fact>
    Public Sub ListsParseAsExpected()
        Dim got As New List(Of String)
        For Each f In {"imdb.csv", "letterboxd.csv", "trakt.json", "list.txt"}
            got.AddRange(ListParser.ParseFile(Data(f)).Select(Function(i) $"{f}|{i.Title}|{i.Year}|{If(i.Kind = MediaKind.Series, "S", "M")}|{i.Season}|{i.Episode}|{i.ImdbId}"))
        Next
        Assert.Equal(File.ReadAllLines(Data("expected.txt")), got)
    End Sub

    <Fact>
    Public Sub GreekExcelFileIsReadable()
        Text.Encoding.RegisterProvider(Text.CodePagesEncodingProvider.Instance)
        Dim b = Text.Encoding.GetEncoding(1253).GetBytes("Τίτλος;Έτος;Τύπος" & vbCrLf & "Στέλλα;1955;Ταινία" & vbCrLf)
        Dim i = Assert.Single(ListParser.Parse(ListParser.Decode(b)))
        Assert.Equal("Στέλλα", i.Title) : Assert.Equal(1955, i.Year)
    End Sub

    <Fact>
    Public Sub Matching()
        For Each l In File.ReadAllLines(Data("matches.txt"))
            Dim p = l.Split("|"c)
            Dim it As New MediaItem With {.Title = p(1), .Year = CInt(p(2)), .Kind = If(p(3) = "S", MediaKind.Series, MediaKind.Movie), .Season = CInt(p(4)), .Episode = CInt(p(5))}
            Assert.True(CInt(p(0)) = Matcher.Score(it, p(6)), l & " -> " & Matcher.Score(it, p(6)))
        Next
    End Sub

    <Fact>
    Public Sub RankingPrefersQualityAndSeeds()
        Dim a As New Release With {.Title = "X 1080p", .Seeders = 5, .Match = 2}, b As New Release With {.Title = "X 2160p", .Seeders = 900, .Match = 2}
        Dim cam As New Release With {.Title = "X 1080p HDCAM", .Seeders = 9000, .Match = 2}, dead As New Release With {.Title = "X 1080p", .Match = 2}
        Assert.True(Matcher.Rank(a, 1080) > Matcher.Rank(b, 1080))
        Assert.True(Matcher.Rank(b, 0) > Matcher.Rank(a, 0))
        Assert.True(Matcher.Rank(a, 1080) > Matcher.Rank(cam, 1080))
        Assert.True(Matcher.Rank(b, 1080) > Matcher.Rank(dead, 1080))
    End Sub

    ''' <summary>A stand-in server: checks the key, the fallback query and the redirect to a magnet link.</summary>
    <Fact>
    Public Async Function SearchGrabAndResolve() As Task
        Dim port = PortableServer.FreePort(19696), seen As New List(Of String)
        Using l As New HttpListener()
            l.Prefixes.Add($"http://127.0.0.1:{port}/") : l.Start()
            Dim loopTask = Task.Run(Sub()
                                        While l.IsListening
                                            Dim c As HttpListenerContext
                                            Try
                                                c = l.GetContext()
                                            Catch ex As Exception
                                                Return
                                            End Try
                                            Dim body = "[]"
                                            Dim q = c.Request.QueryString("query")
                                            seen.Add(c.Request.HttpMethod & " " & If(q, c.Request.Url.AbsolutePath))
                                            If c.Request.Headers("X-Api-Key") <> "k" Then
                                                c.Response.StatusCode = 401
                                            ElseIf c.Request.Url.AbsolutePath = "/dl" Then
                                                c.Response.StatusCode = 301 : c.Response.AddHeader("Location", "magnet:?xt=urn:btih:abc")
                                            ElseIf q = "Metropolis" Then
                                                body = $"[{{""guid"":""g1"",""indexerId"":3,""title"":""Metropolis.1927.1080p"",""size"":2147483648,""seeders"":7,""protocol"":""torrent"",""downloadUrl"":""http://127.0.0.1:{port}/dl""}}]"
                                            End If
                                            Dim b = Text.Encoding.UTF8.GetBytes(body)
                                            c.Response.OutputStream.Write(b, 0, b.Length) : c.Response.Close()
                                        End While
                                    End Sub)
            Using p As New ProwlarrClient("127.0.0.1:" & port, "k"), bad As New ProwlarrClient("127.0.0.1:" & port, "x")
                Dim r = Assert.Single(Await p.SearchAsync(New MediaItem With {.Title = "Metropolis", .Year = 1927}, 1080, CancellationToken.None))
                Assert.Equal(2, r.Match) : Assert.Equal(1080, r.Resolution)
                Assert.Equal({"GET Metropolis 1927", "GET Metropolis"}, seen)
                Assert.Equal("magnet:?xt=urn:btih:abc", (Await p.ResolveAsync(r, CancellationToken.None)).Magnet)
                Await p.GrabAsync(r, CancellationToken.None)
                Assert.Equal("POST /api/v1/search", seen.Last())
                Assert.Equal(401, (Await Assert.ThrowsAsync(Of ProwlarrException)(Function() bad.VersionAsync(CancellationToken.None))).Code)
            End Using
            l.Stop()
            Await loopTask
        End Using
    End Function

    ''' <summary>Full run with the real Prowlarr. Set PROWLARR_LIVE=1; it downloads about 100 MB.</summary>
    <Fact>
    Public Async Function LivePortableServer() As Task
        If Environment.GetEnvironmentVariable("PROWLARR_LIVE") <> "1" Then Return
        Dim dir = Directory.CreateTempSubdirectory("cinescout test ").FullName
        Dim s As New PortableServer(dir)
        Await s.InstallAsync(Nothing, CancellationToken.None)
        Assert.True(s.IsInstalled) : Assert.False(s.LanAllowed)
        Await s.StartAsync(CancellationToken.None)
        Using c As New ProwlarrClient(s.LocalUrl, s.ApiKey)
            Assert.StartsWith("3.", Await c.VersionAsync(CancellationToken.None))
            Await c.SetLoginAsync("cinescout", "test-pass-123", CancellationToken.None)
            Assert.Equal(0, Await c.CountAsync("indexer", CancellationToken.None))
            Assert.Equal(0, Await c.CountAsync("downloadclient", CancellationToken.None))
            Await SearchThroughRealProwlarr(s, c)
        End Using
        Using h As New Net.Http.HttpClient(New Net.Http.HttpClientHandler With {.AllowAutoRedirect = False})
            Dim page = Await h.GetAsync(s.LocalUrl & "/")
            Assert.Contains("login", If(page.Headers.Location?.ToString(), "").ToLowerInvariant())
            Dim good = Await h.PostAsync(s.LocalUrl & "/login", New Net.Http.FormUrlEncodedContent(New Dictionary(Of String, String) From {{"username", "cinescout"}, {"password", "test-pass-123"}}))
            Assert.DoesNotContain("loginFailed", If(good.Headers.Location?.ToString(), ""))
            Dim wrong = Await h.PostAsync(s.LocalUrl & "/login", New Net.Http.FormUrlEncodedContent(New Dictionary(Of String, String) From {{"username", "cinescout"}, {"password", "no"}}))
            Assert.Contains("loginFailed", If(wrong.Headers.Location?.ToString(), ""))
        End Using
        Dim key = s.ApiKey
        Await s.StopAsync()
        Assert.False(Await s.IsRunningAsync())
        s.SetLan(True) : Assert.True(s.LanAllowed)
        Await s.StartAsync(CancellationToken.None)
        Assert.Equal(key, s.ApiKey) : Assert.True(s.LanAllowed)
        Await s.StopAsync()
        Directory.Delete(dir, True)
    End Function

    ''' <summary>Adds an invented Torznab indexer to the real Prowlarr and searches through it.</summary>
    Private Shared Async Function SearchThroughRealProwlarr(s As PortableServer, c As ProwlarrClient) As Task
        Dim port = PortableServer.FreePort(29696)
        Using l As New HttpListener(), h As New Net.Http.HttpClient()
            l.Prefixes.Add($"http://127.0.0.1:{port}/") : l.Start()
            Dim fake = Task.Run(Sub()
                                    While l.IsListening
                                        Dim x As HttpListenerContext
                                        Try
                                            x = l.GetContext()
                                        Catch ex As Exception
                                            Return
                                        End Try
                                        Dim body = ""
                                        If x.Request.Url.AbsolutePath = "/file" Then
                                            x.Response.StatusCode = 302 : x.Response.AddHeader("Location", "magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=Metropolis")
                                        ElseIf x.Request.QueryString("t") = "caps" Then
                                            body = "<caps><server title=""t""/><limits max=""100"" default=""100""/><searching><search available=""yes"" supportedParams=""q""/><tv-search available=""yes"" supportedParams=""q,season,ep""/><movie-search available=""yes"" supportedParams=""q""/></searching><categories><category id=""2000"" name=""Movies""/><category id=""5000"" name=""TV""/></categories></caps>"
                                        Else
                                            Dim item = Function(t As String, seeds As Integer) $"<item><title>{t}</title><guid>http://127.0.0.1:{port}/{t}</guid><link>http://127.0.0.1:{port}/file</link><pubDate>{Date.UtcNow.AddDays(-9):r}</pubDate><size>2147483648</size><enclosure url=""http://127.0.0.1:{port}/file"" length=""2147483648"" type=""application/x-bittorrent""/><torznab:attr name=""category"" value=""2000""/><torznab:attr name=""seeders"" value=""{seeds}""/><torznab:attr name=""peers"" value=""{seeds + 2}""/></item>"
                                            body = "<rss version=""2.0"" xmlns:torznab=""http://torznab.com/schemas/2015/feed""><channel>" & item("Metropolis.1927.720p.BluRay", 50) & item("Metropolis.1927.1080p.BluRay", 7) & item("Metropolis.2001.1080p.BluRay", 90) & "</channel></rss>"
                                        End If
                                        x.Response.ContentType = "application/xml"
                                        Dim b = Text.Encoding.UTF8.GetBytes(body)
                                        x.Response.OutputStream.Write(b, 0, b.Length) : x.Response.Close()
                                    End While
                                End Sub)
            h.DefaultRequestHeaders.Add("X-Api-Key", s.ApiKey)
            Dim schema = Text.Json.Nodes.JsonNode.Parse(Await h.GetStringAsync(s.LocalUrl & "/api/v1/indexer/schema")).AsArray()
            Dim ix = schema.First(Function(n) n("implementation").ToString() = "Torznab" AndAlso n("name").ToString().Contains("Generic")).DeepClone().AsObject()
            ix("name") = "Test" : ix("enable") = True : ix("appProfileId") = 1 : ix("priority") = 25
            For Each f In ix("fields").AsArray()
                If f("name").ToString() = "baseUrl" Then f("value") = $"http://127.0.0.1:{port}"
                If f("name").ToString() = "apiPath" Then f("value") = "/api"
            Next
            Dim r = Await h.PostAsync(s.LocalUrl & "/api/v1/indexer", New Net.Http.StringContent(ix.ToJsonString(), Text.Encoding.UTF8, "application/json"))
            Assert.True(r.IsSuccessStatusCode, Await r.Content.ReadAsStringAsync())
            Dim got = Await c.SearchAsync(New MediaItem With {.Title = "Metropolis", .Year = 1927}, 1080, CancellationToken.None)
            Assert.Equal({"Metropolis.1927.1080p.BluRay", "Metropolis.1927.720p.BluRay", "Metropolis.2001.1080p.BluRay"}, got.Select(Function(x) x.Title))
            Assert.Equal({2, 2, 0}, got.Select(Function(x) x.Match))
            Assert.Equal(7, got(0).Seeders) : Assert.Equal(2147483648L, got(0).Size) : Assert.Equal(9, got(0).AgeDays) : Assert.Equal("Test", got(0).Indexer)
            Assert.StartsWith("magnet:?xt=urn:btih:0123", (Await c.ResolveAsync(got(0), CancellationToken.None)).Magnet)
            l.Stop()
            Await fake
        End Using
    End Function

    <Fact>
    Public Sub CatalogParsing()
        Dim r = Catalog.Parse("{""metas"":[{""imdb_id"":""tt1"",""name"":""Future"",""released"":""2999-01-01T00:00:00.000Z"",""year"":""2999""},{""imdb_id"":""tt2"",""name"":""None"",""released"":null},{""imdb_id"":""tt0017136"",""name"":""Metropolis"",""released"":""1927-01-10T00:00:00.000Z"",""year"":""1927"",""imdbRating"":""8.3"",""genres"":[""Drama"",""Sci-Fi""],""description"":""x""}]}", MediaKind.Movie, Date.UtcNow)
        Assert.Equal(3, r.Raw)
        Dim e = Assert.Single(r.Items)
        Assert.Equal("Metropolis", e.Title) : Assert.Equal(1927, e.Year) : Assert.Equal("Drama, Sci-Fi", e.Genres)
        Assert.EndsWith("/catalog/series/top/genre=Sci-Fi&skip=50.json", Catalog.ListUrl(MediaKind.Series, CatalogKind.Popular, "Sci-Fi", "", 50))
        Dim s = Catalog.ParseSubtitles("{""subtitles"":[{""lang"":""eng"",""url"":""https://x/1"",""subtitleFileName"":""a""},{""lang"":""ell"",""url"":""https://x/2"",""subtitleFileName"":""Metropolis.DVDRip""},{""lang"":""ell"",""url"":""https://x/3"",""subtitleFileName"":""Metropolis.1927.1080p.BluRay""},{""lang"":""fre"",""url"":""https://x/4""}]}", "Metropolis 1927 1080p BluRay")
        Assert.Equal({"https://x/3", "https://x/2", "https://x/1"}, s.Select(Function(x) x.Url))
    End Sub

    <Fact>
    Public Sub EpisodeFileIsPicked()
        Dim f As New List(Of (Path As String, Length As Long)) From {("Show/Show.S01E03.mkv", 5), ("Show/Show.S01E13.mkv", 9), ("Show/Show.S01E01.mkv", 7), ("Show/readme.txt", 99)}
        Assert.Equal(0, VideoFiles.Pick(f, 1, 3)) : Assert.Equal(2, VideoFiles.Pick(f, 1, 1)) : Assert.Equal(1, VideoFiles.Pick(f, 0, 0)) : Assert.Equal(-1, VideoFiles.Pick(f, 1, 7))
        Assert.Equal(1, VideoFiles.Pick(New List(Of (Path As String, Length As Long)) From {("a/01 - x.avi", 5), ("a/02 - y.avi", 4)}, 1, 2))
        Assert.Equal(-1, VideoFiles.Pick(New List(Of (Path As String, Length As Long)) From {("a.exe", 5)}, 0, 0))
    End Sub

    ''' <summary>A real transfer between two torrent programs on this computer, read through the player's address.</summary>
    <Theory>
    <InlineData(False)>
    <InlineData(True)>
    Public Async Function StreamsFromAnotherPeer(magnet As Boolean) As Task
        Dim root = Directory.CreateTempSubdirectory("cs-stream").FullName
        Dim src = Path.Combine(root, "seed", "Film") : Directory.CreateDirectory(src)
        Dim video(12_345_678) As Byte
        Call New Random(5).NextBytes(video)
        File.WriteAllBytes(Path.Combine(src, "film.mkv"), video) : File.WriteAllText(Path.Combine(src, "info.txt"), "hello")
        Dim tf = Path.Combine(root, "t.torrent")
        Await New MonoTorrent.TorrentCreator(MonoTorrent.TorrentType.V1Only).CreateAsync(New MonoTorrent.TorrentFileSource(src), tf)
        Dim t = Await MonoTorrent.Torrent.LoadAsync(tf)
        Dim es As New MonoTorrent.Client.EngineSettingsBuilder With {.CacheDirectory = Path.Combine(root, "c"), .AllowPortForwarding = False, .AllowLocalPeerDiscovery = False, .DhtEndPoint = Nothing}
        Dim port = PortableServer.FreePort(41000 + If(magnet, 100, 0))
        es.ListenEndPoints.Clear() : es.ListenEndPoints("ipv4") = New IPEndPoint(IPAddress.Loopback, port)
        Using seed As New MonoTorrent.Client.ClientEngine(es.ToSettings())
            Dim sm = Await seed.AddAsync(t, Path.Combine(root, "seed"))
            Await sm.HashCheckAsync(True)
            Dim s As New StreamSession(Path.Combine(root, "play"))
            Await s.PrepareAsync(If(magnet, New DownloadTarget With {.Magnet = "magnet:?xt=urn:btih:" & t.InfoHashes.V1.ToHex()}, New DownloadTarget With {.Data = File.ReadAllBytes(tf)}))
            Await s.Manager.AddPeerAsync(New MonoTorrent.PeerInfo(New Uri($"ipv4://127.0.0.1:{port}")))
            Using cts As New CancellationTokenSource(60000), h As New Net.Http.HttpClient()
                Dim url = Await s.OpenAsync(0, 0, cts.Token)
                Assert.Equal("film.mkv", s.FileName)
                Dim req As New Net.Http.HttpRequestMessage(Net.Http.HttpMethod.Get, url)
                req.Headers.Range = New Net.Http.Headers.RangeHeaderValue(video.Length - 70000, Nothing)
                Dim tail = Await h.SendAsync(req, cts.Token)
                Assert.Equal(HttpStatusCode.PartialContent, tail.StatusCode)
                Assert.Equal(video.AsSpan(video.Length - 70000).ToArray(), Await tail.Content.ReadAsByteArrayAsync(cts.Token))
                Assert.Equal(System.Security.Cryptography.SHA256.HashData(video), System.Security.Cryptography.SHA256.HashData(Await h.GetByteArrayAsync(url, cts.Token)))
                Assert.Equal(HttpStatusCode.NotFound, (Await h.GetAsync(url.Replace("/video", "x/video"), cts.Token)).StatusCode)
            End Using
            Await s.CloseAsync()
            Assert.Empty(Directory.GetDirectories(Path.Combine(root, "play")))
            Await seed.StopAllAsync()
        End Using
        Directory.Delete(root, True)
    End Function
End Class
