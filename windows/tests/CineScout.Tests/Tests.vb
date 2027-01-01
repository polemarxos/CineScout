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
    Public Sub FakesAreMarked()
        For Each l In File.ReadAllLines(Data("fakes.txt"))
            Dim p = l.Split("|"c)
            Assert.True(p(0) = Fakes.Sign(New Release With {.Title = p(5), .Size = CLng(p(3)) << 20}, p(2) = "1", CInt(p(4)), p(1) = "1"), l)
        Next
        For Each c In System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(Data("fakes.txt")), "title", "cinema.json"))).AsArray()
            Assert.True(c("want").GetValue(Of Boolean)() = Fakes.OnlyInCinemas(c("movie"), New Date(2027, 1, 1)), c("name").ToString())
        Next
        Assert.Equal({153, 153, 120, 0, 0}, {"153 min", "2h 33min", "2h", "", "N/A"}.Select(AddressOf Fakes.Minutes))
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
                Assert.Equal({"GET /api/v1/indexer", "GET Metropolis 1927", "GET Metropolis"}, seen)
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
        Assert.True(s.IsInstalled) : Assert.True(s.LanAllowed)
        Await s.StartAsync(CancellationToken.None)
        Using c As New ProwlarrClient(s.LocalUrl, s.ApiKey)
            Assert.StartsWith("3.", Await c.VersionAsync(CancellationToken.None))
            Await c.SetLoginAsync("cinescout", "test-pass-123", CancellationToken.None)
            ' the page that signs the browser in: once, and then Prowlarr opens without its sign-in page
            Assert.True(Await SignIn.WorksAsync(s.LocalUrl, "cinescout", "test-pass-123")) : Assert.False(Await SignIn.WorksAsync(s.LocalUrl, "cinescout", "wrong"))
            Using b As New Net.Http.HttpClient(New Net.Http.HttpClientHandler With {.UseProxy = False})
                Assert.Contains("/login", (Await b.GetAsync(s.LocalUrl & "/")).RequestMessage.RequestUri.ToString())
                Dim once = SignIn.Prepare(s.LocalUrl, "cinescout", "test-pass-123")
                Assert.Equal(404, CInt((Await b.GetAsync(once & "x")).StatusCode))
                Dim html = Await b.GetStringAsync(once)
                Dim field = Function(n As String) Net.WebUtility.HtmlDecode(Text.RegularExpressions.Regex.Match(html, n & "=""([^""]*)""").Groups(1).Value)
                Dim fill = Text.RegularExpressions.Regex.Matches(html, "name=""(\w+)"" value=""([^""]*)""").ToDictionary(Function(m) m.Groups(1).Value, Function(m) Net.WebUtility.HtmlDecode(m.Groups(2).Value))
                Dim inside = Await b.PostAsync(field("action"), New Net.Http.FormUrlEncodedContent(fill))
                Assert.Equal(200, CInt(inside.StatusCode)) : Assert.DoesNotContain("login", inside.RequestMessage.RequestUri.ToString())
                Assert.DoesNotContain("/login", (Await b.GetAsync(s.LocalUrl & "/")).RequestMessage.RequestUri.ToString())
                Await Assert.ThrowsAnyAsync(Of Net.Http.HttpRequestException)(Function() b.GetStringAsync(once))
            End Using
            Assert.Equal(0, Await c.CountAsync("indexer", CancellationToken.None))
            Assert.Equal(0, Await c.CountAsync("downloadclient", CancellationToken.None))
            Await SearchThroughRealProwlarr(s, c)
            Await ProwlarrUsesTheProxy(s, c)
        End Using
        Using h As New Net.Http.HttpClient(New Net.Http.HttpClientHandler With {.AllowAutoRedirect = False})
            Dim page = Await h.GetAsync(s.LocalUrl & "/")
            Assert.Contains("login", If(page.Headers.Location?.ToString(), "").ToLowerInvariant())
            Dim good = Await h.PostAsync(s.LocalUrl & "/login", New Net.Http.FormUrlEncodedContent(New Dictionary(Of String, String) From {{"username", "cinescout"}, {"password", "test-pass-123"}}))
            Assert.DoesNotContain("loginFailed", If(good.Headers.Location?.ToString(), ""))
            Dim wrong = Await h.PostAsync(s.LocalUrl & "/login", New Net.Http.FormUrlEncodedContent(New Dictionary(Of String, String) From {{"username", "cinescout"}, {"password", "no"}}))
            Assert.Contains("loginFailed", If(wrong.Headers.Location?.ToString(), ""))
        End Using
        ' open to the home by itself: it answers on the address of this computer, but only with the key
        Dim ip = Home.Address()
        If OperatingSystem.IsWindows() Then Assert.NotEqual("", ip)
        If ip = "" Then ip = Net.Dns.GetHostAddresses(Net.Dns.GetHostName()).First(Function(x) x.AddressFamily = Net.Sockets.AddressFamily.InterNetwork AndAlso Not Net.IPAddress.IsLoopback(x)).ToString() ' a computer without a home network
        Assert.Equal($"http://{ip}:{s.Port}", s.LanUrl(ip))
        Using c As New ProwlarrClient(s.LanUrl(ip), s.ApiKey), bad As New ProwlarrClient(s.LanUrl(ip), New String("0"c, 32))
            Assert.StartsWith("3.", Await c.VersionAsync(CancellationToken.None))
            Assert.Equal(401, (Await Assert.ThrowsAsync(Of ProwlarrException)(Function() bad.VersionAsync(CancellationToken.None))).Code)
        End Using
        Assert.Contains(s.LogFiles(), Function(f) Path.GetFileName(f).StartsWith("prowlarr.debug", StringComparison.Ordinal))
        Await ImportsABackup(s)
        Dim key = s.ApiKey
        Await s.StopAsync()
        Assert.False(Await s.IsRunningAsync())
        ' an older copy that was closed and not talkative: it is settled at the next start, and while it runs
        s.WantLan = False : s.WantDebug = False : Assert.False(s.Settled)
        Await s.StartAsync(CancellationToken.None)
        Assert.Equal(key, s.ApiKey) : Assert.False(s.LanAllowed) : Assert.True(s.Settled)
        Using c As New ProwlarrClient($"http://{ip}:{s.Port}", s.ApiKey)
            Await Assert.ThrowsAsync(Of Net.Http.HttpRequestException)(Function() c.VersionAsync(CancellationToken.None))
        End Using
        s.WantLan = True : s.WantDebug = True
        Await s.SettleAsync()
        Assert.True(s.LanAllowed) : Assert.True(Await s.IsRunningAsync()) : Assert.Equal(key, s.ApiKey)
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

    ''' <summary>The lists keep the order that their name promises; the source mixes them.</summary>
    <Fact>
    Public Sub CatalogOrder()
        Dim n = Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Data("order.json")))
        Dim now = New Date(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc)
        Dim all = Catalog.Parse(n("list").ToJsonString(), MediaKind.Movie, now).Items
        Dim ids = Function(l As IEnumerable(Of CatalogEntry)) String.Join(" ", l.Select(Function(e) e.Imdb.Substring(2)))
        Assert.Equal(n("popular").ToString(), ids(Catalog.Sort(all, CatalogKind.Popular, "", 0)))
        Assert.Equal(n("newest").ToString(), ids(Catalog.Sort(all, CatalogKind.Newest, "", 2026)))
        Assert.Equal(n("newestHorror").ToString(), ids(Catalog.Sort(all, CatalogKind.Newest, "Horror", 2026)))
        Assert.Equal(n("best").ToString(), ids(Catalog.Sort(all, CatalogKind.Best, "", 0)))
        Dim found = Catalog.Parse(n("found").ToJsonString(), MediaKind.Movie, now).Items
        Assert.Equal(n("foundMatch").ToString(), ids(Catalog.SortFound(found, n("search").ToString(), CatalogKind.Popular)))
        Assert.Equal(n("foundNewest").ToString(), ids(Catalog.SortFound(found, n("search").ToString(), CatalogKind.Newest)))
        Assert.Equal(n("foundOldest").ToString(), ids(Catalog.SortFound(found, n("search").ToString(), CatalogKind.Best)))
        Assert.EndsWith("/catalog/movie/year/genre=2025&skip=50.json", Catalog.ListUrl(MediaKind.Movie, CatalogKind.Newest, "Horror", "", 50, 2025))
    End Sub

    ''' <summary>A release also holds a Setup. The app's own update must never take it.</summary>
    <Fact>
    Public Sub UpdatesTakeTheZipAndNotTheSetup()
        Dim u = Function(n As String) "{""name"":""" & n & """,""browser_download_url"":""https://github.com/polemarxos/CineScout/releases/download/v9.0.0/" & n & """}"
        For Each order In {{"CineScout-Setup-9.0.0.exe", "CineScout-win-x64.zip", "CineScout.apk", "SHA256SUMS.txt"}, {"SHA256SUMS.txt", "CineScout.apk", "CineScout-win-x64.zip", "CineScout-Setup-9.0.0.exe"}}.Cast(Of String).Chunk(4)
            Dim i = Updater.Parse("{""tag_name"":""v9.0.0"",""body"":"""",""assets"":[" & String.Join(",", order.Select(u)) & "]}", New Version(1, 10, 0, 0))
            Assert.EndsWith("/CineScout-win-x64.zip", i.FileUrl)
        Next
        Dim a = New String("a"c, 64), b = New String("b"c, 64)
        Assert.Equal(b, Updater.SumOf(a & "  CineScout-Setup-9.0.0.exe" & vbLf & b & "  CineScout-win-x64.zip" & vbLf, Updater.Asset))
    End Sub

    ''' <summary>A TV without a camera: four digits, few tries, and only one device.</summary>
    <Fact>
    Public Async Function TvCode() As Task
        Using s As New SyncServer(New String("a"c, 64), 19790, Function(x) Task.FromResult(x)) With {.CodeText = Function(ip) "cinescout://pair?ip=" & ip}, http As New Net.Http.HttpClient()
            Dim joined = ""
            AddHandler s.Joined, Sub(n) joined = n
            Dim base1 = "http://127.0.0.1:" & s.Port
            Dim meet = Async Function() As Task(Of (Status As Integer, Id As String, Key As String))
                           Using own = System.Security.Cryptography.ECDiffieHellman.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256), p = System.Security.Cryptography.ECDiffieHellman.Create()
                               Dim r = Await http.PostAsync(base1 & "/code1", New Net.Http.StringContent("{""n"":""TV"",""p"":""" & Convert.ToBase64String(own.ExportSubjectPublicKeyInfo()) & """}"))
                               If CInt(r.StatusCode) <> 200 Then Return (CInt(r.StatusCode), "", "")
                               Dim n = Text.Json.Nodes.JsonNode.Parse(Await r.Content.ReadAsStringAsync()), k = 0
                               p.ImportSubjectPublicKeyInfo(Convert.FromBase64String(n("p").ToString()), k)
                               Return (200, n("id").ToString(), Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(own.DeriveRawSecretAgreement(p.PublicKey).Concat(Text.Encoding.ASCII.GetBytes(TempCode.Purpose)).ToArray())).ToLowerInvariant())
                           End Using
                       End Function
            Dim say = Function(id As String, key As String, digits As String) http.PostAsync(base1 & "/code2", New Net.Http.StringContent("{""id"":""" & id & """,""m"":""" & TempCode.Proof(key, digits) & """}"))
            ' the short link for a TV leads to the APK of the newest release
            Using stay As New Net.Http.HttpClient(New Net.Http.HttpClientHandler With {.AllowAutoRedirect = False})
                Dim r = Await stay.GetAsync(base1 & "/")
                Assert.Equal(302, CInt(r.StatusCode)) : Assert.Equal("https://github.com/polemarxos/CineScout/releases/latest/download/CineScout.apk", r.Headers.Location.ToString())
                Assert.Equal(404, CInt((Await stay.GetAsync(base1 & "/x")).StatusCode))
            End Using
            Assert.Equal(410, (Await meet()).Status) ' nothing is shown on the computer
            s.Code = New TempCode()
            Assert.Matches("^\d{4}$", s.Code.Digits)
            Dim wrong = If(s.Code.Digits = "1234", "4321", "1234")
            Dim a = Await meet()
            Assert.Equal(403, CInt((Await say(a.Id, a.Key, wrong)).StatusCode))
            Assert.Equal(403, CInt((Await say(a.Id, a.Key, s.Code.Digits)).StatusCode)) ' the same keys don't count twice
            a = Await meet()
            Dim ok = Await say(a.Id, a.Key, s.Code.Digits)
            Assert.Equal(200, CInt(ok.StatusCode))
            Assert.Equal("cinescout://pair?ip=127.0.0.1", SyncCrypt.Open(a.Key, Await ok.Content.ReadAsByteArrayAsync(), TempCode.Purpose))
            Assert.Equal("TV", joined)
            Assert.Equal(410, (Await meet()).Status) ' used
            s.Code = New TempCode()
            wrong = If(s.Code.Digits = "1234", "4321", "1234")
            For i = 1 To TempCode.Most
                a = Await meet()
                Assert.Equal(If(i < TempCode.Most, 403, 410), CInt((Await say(a.Id, a.Key, wrong)).StatusCode))
            Next
            Assert.Equal(410, (Await meet()).Status)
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

    ''' <summary>The same file as in the Android tests.</summary>
    <Fact>
    Public Async Function SubtitlesFromMoreSites() As Task
        Dim n = Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Data("subs/subdl.json")))
        Dim say = Function(l As List(Of SubtitleTrack)) String.Join(" ", l.Select(Function(x) x.Url.Replace("https://dl.subdl.com", "") & "|" & x.Score))
        Assert.Equal(n("movieWant").ToString(), say(SubSources.ParseSubdl(n("movie").ToJsonString(), "ell", 0, 0, "Night Train 1931 1080p BluRay")))
        Assert.Equal(n("seriesWant").ToString(), say(SubSources.ParseSubdl(n("series").ToJsonString(), "ell", 2, 3, "Show S02E03 1080p WEB")))
        For Each x In n("refused").AsArray()
            Assert.True(SubSources.RefusedKey(x.ToString()), x.ToString())
        Next
        For Each x In n("notRefused").AsArray()
            Assert.False(SubSources.RefusedKey(x.ToString()), x.ToString())
        Next
        Assert.Equal("EL", SubSources.SubdlCode("ell")) : Assert.Equal("BR_PT", SubSources.SubdlCode("pob"))
        Assert.Equal("a/Show.2x03.srt", SubSources.PickText({"read.txt", "Show.S02E02.srt", "a/Show.2x03.srt"}, 2, 3))
        Assert.Null(SubSources.PickText({"Show.S02E02.srt", "Show.S02E04.srt"}, 2, 3)) : Assert.Equal("film.ass", SubSources.PickText({"a.nfo", "film.ass", "b.srt"}, 0, 0))
        ' a zip with old Greek letters becomes a file that every player reads
        Dim dir = Directory.CreateTempSubdirectory("subs").FullName, zip As Byte()
        Using m As New MemoryStream()
            Using z As New IO.Compression.ZipArchive(m, IO.Compression.ZipArchiveMode.Create, True)
                Using w = z.CreateEntry("info.txt").Open() : w.WriteByte(65) : End Using
                Using w = z.CreateEntry("Τρένο.srt").Open() : w.Write({&HEA, &HE1, &HE9}) : End Using
            End Using
            zip = m.ToArray()
        End Using
        Dim f = Await Catalog.SaveSubtitleAsync(New SubtitleTrack With {.Data = zip, .Ext = ""}, Path.Combine(dir, "film.el"), Threading.CancellationToken.None)
        Assert.Equal(Path.Combine(dir, "film.el.srt"), f) : Assert.Equal({&HEF, &HBB, &HBF}, File.ReadAllBytes(f).Take(3).Select(Function(x) CInt(x))) : Assert.Equal("και", File.ReadAllText(f))
        For Each bad In {zip.Take(40).ToArray(), New Byte() {}, Text.Encoding.ASCII.GetBytes("  ")}
            Await Assert.ThrowsAsync(Of IOException)(Function() Catalog.SaveSubtitleAsync(New SubtitleTrack With {.Data = bad}, Path.Combine(dir, "bad"), Threading.CancellationToken.None))
        Next
        Directory.Delete(dir, True)
    End Function

    <Fact>
    Public Sub HomeAddresses()
        For Each h In {"127.0.0.1", "localhost", "192.168.1.5", "10.1.2.3", "172.20.0.1", "[::1]", "nas", "pc.local"}
            Assert.True(NetEngine.IsHome(h), h)
        Next
        For Each h In {"1.1.1.1", "172.32.0.1", "example.org", "192.169.1.1"}
            Assert.False(NetEngine.IsHome(h), h)
        Next
    End Sub

    Private Shared Function EnginePath() As String
        Dim name = If(OperatingSystem.IsWindows(), "windows\CineScout\tools\cinescout-net.exe", "net/build/cinescout-net")
        Dim d = New DirectoryInfo(AppContext.BaseDirectory)
        While d IsNot Nothing AndAlso Not Directory.Exists(Path.Combine(d.FullName, "windows", "CineScout"))
            d = d.Parent
        End While
        Return Path.Combine(d.FullName, name)
    End Function

    ''' <summary>The engine is started like the app does it; the chosen card is this computer's own loopback.</summary>
    <Fact>
    Public Async Function EngineStartsBindsAndBlocks() As Task
        NetEngine.ExePath = EnginePath()
        Dim lo = NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().First(Function(n) n.NetworkInterfaceType = NetworkInformation.NetworkInterfaceType.Loopback).Name
        Dim data = Directory.CreateTempSubdirectory("cs-net").FullName
        Try
            Await NetEngine.StartAsync(NetMode.Direct, "", "", data, False)
            Assert.True((Await NetEngine.StatusAsync()).Up)
            Dim e = Await Assert.ThrowsAsync(Of NetException)(Function() NetEngine.OpenAsync(New DownloadTarget With {.Data = {1, 2, 3}}, 0, 0, 0, Nothing, CancellationToken.None))
            Assert.Equal("torrent", e.Code)
            ' A client that was used before the change of network goes on working after it, instead of being turned away by the engine.
            Dim old As New Net.Http.HttpClient(NetEngine.Handler()) With {.Timeout = TimeSpan.FromSeconds(60)}
            Await Record.ExceptionAsync(Function() old.GetAsync("http://1.1.1.1/"))
            Await DownloadsWork(Directory.CreateTempSubdirectory("cs down ").FullName)
            Await NetEngine.StartAsync(NetMode.NetworkCard, lo, "", data, False)
            Assert.True((Await NetEngine.StatusAsync()).Up)
            Using h As New Net.Http.HttpClient(NetEngine.Handler()) With {.Timeout = TimeSpan.FromSeconds(40)}
                ' Loopback leads nowhere, so a public address must fail even though this computer is online.
                Dim r = Await Record.ExceptionAsync(Async Function()
                                                        Dim x = Await h.GetAsync("http://1.1.1.1/")
                                                        x.EnsureSuccessStatusCode()
                                                    End Function)
                Assert.IsType(Of Net.Http.HttpRequestException)(r)
                Assert.Contains("502", r.Message)
                Assert.Equal(502, CInt((Await old.GetAsync("http://1.1.1.1/")).StatusCode))
                old.Dispose()
                Await NetEngine.StopAsync()
                Assert.IsType(Of Net.Http.HttpRequestException)(Await Record.ExceptionAsync(Function() h.GetAsync("http://1.1.1.1/")))
            End Using
            Assert.Equal("interface", (Await Assert.ThrowsAsync(Of NetException)(Function() NetEngine.StartAsync(NetMode.NetworkCard, "no such card", "", data, False))).Code)
            Assert.Equal("wgconfig", (Await Assert.ThrowsAsync(Of NetException)(Function() NetEngine.StartAsync(NetMode.WireGuard, "", "[Interface]", data, False))).Code)
        Finally
            NetEngine.Mode = NetMode.Direct
        End Try
        Await NetEngine.StopAsync()
    End Function

    Private Shared Function Lib1(root As String) As Library
        Return New Library(New HashSet(Of String), New Dictionary(Of String, Integer), New List(Of ContinueEntry), root)
    End Function

    <Fact> Public Sub ContinueWatching()
        Dim root = Directory.CreateTempSubdirectory("cs lib ").FullName, l = Lib1(root), now = New Date(2026, 1, 1)
        Dim film As New MediaItem With {.Title = "Metropolis", .Year = 1927, .ImdbId = "tt0017136"}
        Dim ep = Function(n As Integer) New MediaItem With {.Title = "The Lone Ranger", .Kind = MediaKind.Series, .Season = 1, .Episode = n}
        l.Played(film, 40, 9000, "r", New DownloadTarget With {.Magnet = "m"}, Nothing, now)
        Assert.Empty(l.Entries)
        l.Played(film, 3000, 9000, "r", New DownloadTarget With {.Data = {1, 2, 3}}, Nothing, now)
        Assert.Equal(3000, l.Positions(film.Key())) : Assert.True(l.Entries(0).HasTarget) : Assert.Equal({1, 2, 3}, l.Target(l.Entries(0)).Data.Select(Function(b) CInt(b)))
        l.Played(ep(1), 1000, 1500, "e1", Nothing, Nothing, now.AddDays(1))
        l.Played(ep(2), 1490, 1500, "e2", Nothing, ep(3), now.AddDays(2))
        Assert.Contains(ep(2).Key(), l.Watched)
        Assert.Equal({"The Lone Ranger S01E03", "Metropolis (1927)"}, l.Latest().Select(Function(e) e.Item.Display()))
        l.Forget(ep(3))
        Assert.Single(l.Entries) : Assert.False(l.Positions.ContainsKey(ep(1).Key())) : Assert.Contains(ep(2).Key(), l.Watched)
        l.Played(film, 8900, 9000, "r", Nothing, Nothing, now.AddDays(3))
        Assert.Empty(l.Entries) : Assert.Empty(Directory.GetFiles(root))
        Directory.Delete(root, True)
    End Sub

    ''' <summary>The phone app has the same test with the same texts: both must write the same thing.</summary>
    <Fact> Public Sub SyncTextIsTheSameOnBothApps()
        Dim it As New MediaItem With {.Title = "Στέλλα", .AltTitle = "Stella", .Year = 1955, .Kind = MediaKind.Series, .ImdbId = "", .Season = 2, .Episode = 7}
        Assert.Equal("Στέλλα|Stella|1955|1||2|7", Library.Pack(it).Replace(ChrW(31), "|"c))
        Assert.Equal("στελλα|1955|1|2|7", it.Key())
        Assert.Equal(it.Key(), Library.Unpack(Library.Pack(it)).Key())
        Dim key = New String("0"c, 62) & "ff"
        Assert.Equal("Στέλλα ok", SyncCrypt.Open(key, Convert.FromBase64String("AAECAwQFBgcICQoLbOZlkLXiRYDPJMwxc4r5ifzFUIf9ibSHANh+wYINkQ=="), "test"))
    End Sub

    <Fact> Public Sub SyncJoinsBothSides()
        Dim pc = Lib1(""), phone = Lib1(""), pcItems As New List(Of MediaItem), phoneItems As New List(Of MediaItem), a As New SyncTable, b As New SyncTable
        Dim m = Function(t As String) New MediaItem With {.Title = t, .Year = 1950}
        Dim trade = Sub(now As Long)
                        a.Track(pc.Snapshot(pcItems), now) : b.Track(phone.Snapshot(phoneItems), now)
                        If a.Merge(SyncTable.FromJson(b.ToJson()), now) Then pc.Apply(a, pcItems)
                        If b.Merge(SyncTable.FromJson(a.ToJson()), now) Then phone.Apply(b, phoneItems)
                        Assert.Equal(pc.Snapshot(pcItems).OrderBy(Function(x) x.Key), phone.Snapshot(phoneItems).OrderBy(Function(x) x.Key))
                        Assert.False(a.Track(pc.Snapshot(pcItems), now + 1)) : Assert.False(b.Track(phone.Snapshot(phoneItems), now + 1))
                    End Sub
        pcItems.AddRange({m("One"), m("Two")}) : phoneItems.AddRange({m("Two"), m("Three")})
        pc.Played(m("One"), 500, 5000, "", Nothing, Nothing, Date.UtcNow)
        trade(1000)
        Assert.Equal(3, pcItems.Count) : Assert.Equal(500, phone.Positions(m("One").Key()))
        phoneItems.RemoveAll(Function(x) x.Title = "Two") ' removed on the phone, so it must go here too and not come back
        phone.Played(m("One"), 4990, 5000, "", Nothing, Nothing, Date.UtcNow)
        trade(2000)
        Assert.Equal({"One", "Three"}, pcItems.Select(Function(x) x.Title).Order()) : Assert.Empty(pc.Entries) : Assert.Empty(pc.Positions) : Assert.Contains(m("One").Key(), pc.Watched)
        pcItems.Add(m("Two")) ' added again later
        trade(3000)
        Assert.Equal(3, phoneItems.Count)
        Dim open = pcItems(0)
        phoneItems.Add(m("Four")) : trade(4000)
        Assert.Same(open, pcItems(0))
        ' a clock far in the future must not win for ever
        b.Entries("W:x|0|0|0") = New SyncTable.Mark With {.Time = 99_000_000_000_000, .Text = "1"}
        a.Merge(b, 5000) : Assert.Equal(65000, a.Entries("W:x|0|0|0").Time)
    End Sub

    ''' <summary>By hand, next to the test "syncWithTheWindowsApp" of the phone app.</summary>
    <Fact> Public Async Function SyncWithThePhoneApp() As Task
        Dim f = Environment.GetEnvironmentVariable("CINESCOUT_SYNC_CODE")
        If f = "" Then Return
        Dim l = Lib1(""), items As New List(Of MediaItem) From {New MediaItem With {.Title = "Στέλλα", .Year = 1955}, New MediaItem With {.Title = "From the computer"}}, t As New SyncTable, asked = 0, paired = False
        l.Watched.Add(New MediaItem With {.Title = "Seen", .Year = 2000}.Key())
        Dim key = SyncCrypt.NewKey()
        Using s As New SyncServer(key, 9870, Function(json)
                                                 t.Track(l.Snapshot(items), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                                                 If t.Merge(SyncTable.FromJson(json), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) Then l.Apply(t, items)
                                                 asked += 1
                                                 Return Task.FromResult(t.ToJson())
                                             End Function) With {.Find = Function(x) Home.Answer(x, key, "PC", 9696, 9870), .Pair = Function(name, code, ip)
                                                                                                                        paired = True
                                                                                                                        Return Task.FromResult("cinescout://pair?u=http%3A%2F%2F127.0.0.1%3A9696&k=" & code)
                                                                                                                    End Function}, beacon As New HomeBeacon(Function(x) Home.Answer(x, key, "PC", 9696, s.Port))
            s.Code = New TempCode() : s.CodeText = Function(ip) "cinescout://pair?u=http%3A%2F%2F" & ip & "&k=four"
            File.WriteAllText(f, Pairing.Create("", "", "127.0.0.1:" & s.Port, key) & "&d=" & s.Code.Digits)
            For i = 1 To 400
                If asked >= 2 AndAlso paired Then Exit For
                Await Task.Delay(500)
            Next
            Await Task.Delay(3000)
        End Using
        Assert.Equal({"From the computer", "From the phone", "Στέλλα"}, items.Select(Function(x) x.Title).Order(StringComparer.Ordinal))
        Assert.Equal(777, l.Entries.Single().At) : Assert.Equal("tt0017136", l.Entries(0).Item.ImdbId)
    End Function

    <Fact> Public Sub TheLogHasNoSecrets()
        DebugLog.Hide("my secret word")
        For Each x In {
            ("GET http://1.2.3.4:9696/1/download?apikey=abc123&link=xyz&file=a", "GET http://1.2.3.4:9696/1/download?apikey=***&link=xyz&file=a"),
            ("X-Api-Key: 0123abcd", "X-Api-Key: ***"),
            ("PrivateKey = aGVsbG8=", "PrivateKey = ***"),
            ("magnet:?xt=urn:btih:ABCDEF0123456789ABCDEF0123456789ABCDEF01&tr=x", "magnet:***ABCDEF"),
            ("http://127.0.0.1:5/0123456789abcdef0123456789abcdef01234567/stats", "http://127.0.0.1:5/0123***/stats"),
            ("C:\Users\Maria\Videos\a.mkv", "C:\Users\***\Videos\a.mkv"),
            ("it is my secret word here", "it is *** here"),
            ("Searching 3/9: The Kid (1921)", "Searching 3/9: The Kid (1921)")}
            Assert.Equal(x.Item2, DebugLog.Clean(x.Item1))
        Next
        Dim root = Directory.CreateTempSubdirectory("cs log ").FullName, old = DebugLog.Folder
        Try
            DebugLog.Folder = Path.Combine(root, "logs")
            DebugLog.Write("test", "hello token=abcdef")
            File.WriteAllText(Path.Combine(root, "prowlarr.debug.txt"), "url?passkey=zzz9")
            Dim zip = Path.Combine(root, "x.zip")
            DebugLog.Save(zip, "about apikey=abc", {Path.Combine(root, "prowlarr.debug.txt"), Path.Combine(root, "missing.txt")})
            Using z = IO.Compression.ZipFile.OpenRead(zip)
                Assert.Equal(3, z.Entries.Count)
                For Each e In z.Entries
                    Using t As New StreamReader(e.Open())
                        Dim all = t.ReadToEnd()
                        Assert.Contains("***", all) : Assert.DoesNotContain("abc", all) : Assert.DoesNotContain("zzz9", all)
                    End Using
                Next
            End Using
            DebugLog.Folder = Path.Combine(root, "many")
            For i = 1 To 1200
                DebugLog.Write("test", New String("x"c, 5000))
            Next
            Assert.Equal(3, Directory.GetFiles(DebugLog.Folder).Length)
            Assert.True(Directory.GetFiles(DebugLog.Folder).Sum(Function(f) New FileInfo(f).Length) < 7_000_000)
        Finally
            DebugLog.Folder = old
            Directory.Delete(root, True)
        End Try
    End Sub

    <Fact> Public Sub TheHomeAddressIsTheRealOne()
        Dim eth = Net.NetworkInformation.NetworkInterfaceType.Ethernet, s = Function(ip As String, router As Boolean, name As String) Home.Score(Net.IPAddress.Parse(ip), router, eth, name)
        Dim real = s("192.168.1.20", True, "Intel(R) Wi-Fi 6E")
        For Each other In {s("172.25.0.1", False, "Hyper-V Virtual Ethernet Adapter vEthernet (WSL)"), s("10.8.0.2", True, "TAP-Windows Adapter V9"), s("192.168.56.1", False, "VirtualBox Host-Only"), s("169.254.3.3", False, "x"), s("93.184.216.34", True, "PPP")}
            Assert.True(real > other)
        Next
        Assert.True(s("192.168.1.20", True, "Hyper-V Virtual Ethernet Adapter") > s("10.8.0.2", False, "TAP-Windows")) ' the only way out may be a virtual card
        Assert.Equal(-1, s("169.254.3.3", False, "x"))
        ' the phone app has the same numbers in its test
        Dim key = New String("0"c, 62) & "ff"
        Assert.Contains("ce1250c1f3ce88e781f057888cf11fdaa7c5184e87921ec1a4ad3d5599663bcf", Home.Answer("abcdefgh", key, "PC", 9696, 9797))
        Assert.Equal("827750", PhonePairing.Digits({1, 2}, {3}))
        Assert.Equal("", Home.Nonce("{""cinescout"":""find"",""x"":""short""}")) : Assert.Equal("", Home.Nonce("nonsense")) : Assert.Equal("", Home.Nonce("[]")) : Assert.Equal("12345678", Home.Nonce("{""cinescout"":""find"",""x"":""12345678""}"))
    End Sub

    <Fact> Public Async Function APhoneIsFoundAndAllowed() As Task
        Using b As New HomeBeacon(Function(x) "me " & x, 9799), u As New Net.Sockets.UdpClient(0, Net.Sockets.AddressFamily.InterNetwork)
            Await u.SendAsync(Text.Encoding.UTF8.GetBytes("nonsense"), New Net.IPEndPoint(Net.IPAddress.Loopback, 9799))
            Await u.SendAsync(Text.Encoding.UTF8.GetBytes("{""cinescout"":""find"",""x"":""12345678""}"), New Net.IPEndPoint(Net.IPAddress.Loopback, 9799))
            Dim r = Await u.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(10))
            Assert.Equal("me 12345678", Text.Encoding.UTF8.GetString(r.Buffer))
        End Using
        Dim shown = "", allow = True
        Using s As New SyncServer(SyncCrypt.NewKey(), 9895, Function(t) Task.FromResult(t)) With {.Find = Function(x) "found " & x, .Pair = Function(name, code, ip)
                                                                                                                                                                      shown = name & "|" & code & "|" & ip
                                                                                                                                                                      Return Task.FromResult(If(allow, "cinescout://pair?x", ""))
                                                                                                                                                                  End Function}, h As New Net.Http.HttpClient()
            Dim post = Async Function(path As String, body As String) Await h.PostAsync($"http://127.0.0.1:{s.Port}{path}", New Net.Http.StringContent(body))
            Assert.Equal("found 12345678", Await (Await post("/find", "{""cinescout"":""find"",""x"":""12345678""}")).Content.ReadAsStringAsync())
            Dim start = Async Function() As Task(Of (Net.Http.HttpResponseMessage, String, System.Security.Cryptography.ECDiffieHellman, Byte()))
                            Dim mine = System.Security.Cryptography.ECDiffieHellman.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256), salt = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)
                            Dim promise = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(mine.ExportSubjectPublicKeyInfo().Concat(salt).ToArray()))
                            Dim a = Await post("/pair1", New Text.Json.Nodes.JsonObject From {{"n", "Κινητό"}, {"c", promise}}.ToJsonString())
                            Return (a, Await a.Content.ReadAsStringAsync(), mine, salt)
                        End Function
            Dim one = Await start()
            Assert.Equal(200, CInt(one.Item1.StatusCode))
            Assert.Equal(429, CInt((Await start()).Item1.StatusCode)) ' one at a time
            Dim n = Text.Json.Nodes.JsonNode.Parse(one.Item2), pc = Convert.FromBase64String(n("p").ToString()), my = one.Item3.ExportSubjectPublicKeyInfo()
            Dim b2 = Await post("/pair2", New Text.Json.Nodes.JsonObject From {{"id", n("id").ToString()}, {"p", Convert.ToBase64String(my)}, {"r", Convert.ToHexString(one.Item4)}}.ToJsonString())
            Assert.Equal(200, CInt(b2.StatusCode))
            Assert.Equal("Κινητό|" & PhonePairing.Digits(my, pc) & "|127.0.0.1", shown)
            Using p = System.Security.Cryptography.ECDiffieHellman.Create()
                Dim used As Integer
                p.ImportSubjectPublicKeyInfo(pc, used)
                Dim key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(one.Item3.DeriveRawSecretAgreement(p.PublicKey).Concat(Text.Encoding.ASCII.GetBytes(PhonePairing.Purpose)).ToArray()))
                Assert.Equal("cinescout://pair?x", SyncCrypt.Open(key, Await b2.Content.ReadAsByteArrayAsync(), PhonePairing.Purpose))
            End Using
            ' another key than the promised one is refused without a question, and then there is a pause
            shown = ""
            Dim two = Await start(), n2 = Text.Json.Nodes.JsonNode.Parse(two.Item2)
            Dim c2 = Await post("/pair2", New Text.Json.Nodes.JsonObject From {{"id", n2("id").ToString()}, {"p", Convert.ToBase64String(my)}, {"r", Convert.ToHexString(two.Item4)}}.ToJsonString())
            Assert.Equal(403, CInt(c2.StatusCode)) : Assert.Equal("", shown)
            Assert.Equal(429, CInt((Await start()).Item1.StatusCode))
            Assert.Equal(404, CInt((Await post("/pair2", "{""id"":""x"",""p"":"""",""r"":""""}")).StatusCode))
            Assert.Equal(400, CInt((Await post("/pair1", "nonsense")).StatusCode))
        End Using
    End Function

    <Fact> Public Sub TitleDetailsLikeThePhone()
        Dim read = Function(n As String) File.ReadAllText(Path.Combine(Path.GetDirectoryName(Data("matches.txt")), "title", n))
        Dim a As New TitleInfo(), b As New TitleInfo()
        TitleInfos.AddMeta(a, read("meta.json")) : TitleInfos.AddMaze(a, read("maze.json"))
        TitleInfos.AddMeta(b, read("meta.json")) : TitleInfos.AddTmdb(b, read("tmdb.json")) : TitleInfos.AddReviews(b, read("reviews.json"))
        Assert.Equal(read("expected.txt").ReplaceLineEndings(vbLf).TrimEnd(), TitleInfos.Flat(a) & vbLf & "====" & vbLf & TitleInfos.Flat(b))
        Dim none As New TitleInfo()
        TitleInfos.AddMeta(none, "{}") : TitleInfos.AddTmdb(none, "{}") : TitleInfos.AddReviews(none, "{}") : TitleInfos.AddMaze(none, "{}")
        Assert.Empty(none.Pictures)
    End Sub

    <Fact> Public Sub PostersFromTheSecondSource()
        Dim j = "{""d"":[{""id"":""tt1"",""i"":{""imageUrl"":""https://m.media-amazon.com/images/M/A@._V1_.jpg""}},{""id"":""tt2""}]}"
        Assert.Equal("https://m.media-amazon.com/images/M/A@._V1_UX300_.jpg", Catalog.OtherPoster(j, "tt1"))
        Assert.Equal("", Catalog.OtherPoster(j, "tt2")) : Assert.Equal("", Catalog.OtherPoster(j, "tt3")) : Assert.Equal("", Catalog.OtherPoster("<html>", "tt1"))
        Assert.Equal("", Catalog.OtherPoster(j.Replace("m.media-amazon.com", "example.org"), "tt1"))
    End Sub

    <Fact> Public Sub TheAddressFromOutside()
        Assert.Equal(("", "", True), Home.Outside(" ", 9696, "", 9797))
        Assert.Equal(("http://100.101.102.103:9696", "http://100.101.102.103:9797/sync", True), Home.Outside("100.101.102.103", 9696, "", 9797))
        Assert.Equal(("http://pc.tail1.ts.net:9696/p", "", True), Home.Outside("pc.tail1.ts.net", 9696, "/p", 0))
        Assert.Equal(("https://a.example.com", "https://a.example.com/sync", True), Home.Outside("https://a.example.com/", 9696, "", 9797))
        Assert.False(Home.Outside("http://a.example.com:9696", 9696, "", 9797).Safe)
        Assert.False(Home.Outside("203.0.113.7", 9696, "", 9797).Safe)
        Assert.Equal("", Home.Outside("not an address", 9696, "", 9797).Server)
        Assert.True(NetEngine.IsHome("100.64.0.1")) : Assert.False(NetEngine.IsHome("100.128.0.1"))
        Dim code = Pairing.Create("http://192.168.1.10:9696", "k", "192.168.1.10:9797", "s", "https://a.example.com", "https://a.example.com/sync")
        Assert.EndsWith("&o=https%3A%2F%2Fa.example.com&os=https%3A%2F%2Fa.example.com%2Fsync", code)
    End Sub

    <Fact> Public Sub ProwlarrNeverUpdatesItself()
        Dim dir = Directory.CreateTempSubdirectory("cs settle ").FullName, s As New PortableServer(dir)
        s.WriteFirstConfig(9896)
        Assert.False(s.UpdatesItself) : Assert.True(s.Settled)
        ' a copy from before has no such line, and then Prowlarr takes it as yes
        Dim f = Path.Combine(s.DataDir, "config.xml"), x = System.Xml.Linq.XDocument.Load(f)
        x.Root.Element("UpdateAutomatically").Remove() : x.Save(f)
        Assert.True(s.UpdatesItself) : Assert.False(s.Settled)
        Assert.True(PortableServer.IsNewer("3.2.1.5871", "3.2.1.900")) : Assert.False(PortableServer.IsNewer("3.2.1.5871", "3.2.1.5871")) : Assert.False(PortableServer.IsNewer("x", "3.2.1"))
        Directory.Delete(dir, True)
    End Sub

    ''' <summary>One slow and one broken indexer: the results of the quick one are there at once.</summary>
    <Fact> Public Async Function SlowIndexersHoldNobodyUp() As Task
        Dim port = PortableServer.FreePort(19900), onlyBroken = False, asked As New Concurrent.ConcurrentQueue(Of String)
        Using l As New HttpListener(), slowOne As New ManualResetEventSlim()
            l.Prefixes.Add($"http://127.0.0.1:{port}/") : l.Start()
            Dim serve = Sub(x As HttpListenerContext)
                            Dim id = x.Request.QueryString("indexerIds"), body = "[]"
                            If id IsNot Nothing Then asked.Enqueue(id & " " & x.Request.QueryString("query"))
                            If x.Request.Url.AbsolutePath = "/api/v1/indexer" Then
                                body = If(onlyBroken, "[{""id"":3,""name"":""Broken""}]", "[{""id"":1,""name"":""Quick"",""enable"":true},{""id"":2,""name"":""Slow""},{""id"":3,""name"":""Broken""},{""id"":4,""name"":""Off"",""enable"":false}]")
                            ElseIf id = "3" Then
                                x.Response.StatusCode = 400 : body = "{""message"":""unavailable""}"
                            Else
                                If id = "2" Then slowOne.Wait(20000)
                                body = $"[{{""guid"":""g{id}"",""indexerId"":{id},""indexer"":""i"",""title"":""Metropolis.1927.{If(id = "2", "1080p", "720p")}"",""size"":1,""seeders"":7,""protocol"":""torrent""}}]"
                            End If
                            Dim b = Text.Encoding.UTF8.GetBytes(body)
                            x.Response.OutputStream.Write(b, 0, b.Length) : x.Response.Close()
                        End Sub
            Dim loops = Task.Run(Sub()
                                     Try
                                         While l.IsListening
                                             Dim x = l.GetContext()
                                             Task.Run(Sub() serve(x))
                                         End While
                                     Catch ex As Exception When TypeOf ex Is HttpListenerException OrElse TypeOf ex Is ObjectDisposedException
                                     End Try
                                 End Sub)
            Dim film As New MediaItem With {.Title = "Metropolis", .Year = 1927}
            Using c As New ProwlarrClient("127.0.0.1:" & port, "k")
                Dim early As New TaskCompletionSource(Of SearchPart)
                Dim search = c.SearchAsync(film, 1080, CancellationToken.None, New Direct(Sub(p) If p.List.Count = 1 AndAlso p.Waiting.Count = 1 AndAlso p.Broken.Count = 1 Then early.TrySetResult(p)))
                Dim first = Await early.Task.WaitAsync(TimeSpan.FromSeconds(15))
                Assert.False(search.IsCompleted)
                Assert.Equal("g1", first.List.Single().Guid) : Assert.Equal({"Slow"}, first.Waiting) : Assert.Equal({"Broken"}, first.Broken)
                slowOne.Set()
                Assert.Equal({"g2", "g1"}, (Await search).Select(Function(r) r.Guid)) ' the wanted 1080p goes on top
                ' nothing fits: the quick one goes on to its other queries while the slow one still sits at its first
                slowOne.Reset() : asked.Clear()
                search = c.SearchAsync(New MediaItem With {.Title = "Nosferatu", .Year = 1922}, 1080, CancellationToken.None)
                Assert.True(SpinWait.SpinUntil(Function() asked.Contains("1 Nosferatu"), 15000))
                Assert.Contains("2 Nosferatu 1922", asked) : Assert.DoesNotContain("2 Nosferatu", asked)
                slowOne.Set() : Await search
                Assert.Contains("2 Nosferatu", asked) : Assert.DoesNotContain("3 Nosferatu", asked) ' the broken one is asked once
                onlyBroken = True
                Assert.Equal(400, (Await Assert.ThrowsAsync(Of ProwlarrException)(Function() c.SearchAsync(film, 1080, CancellationToken.None))).Code)
            End Using
            l.Stop() : Await loops
        End Using
    End Function

    Private Class Direct
        Implements IProgress(Of SearchPart)
        Private ReadOnly _do As Action(Of SearchPart)
        Public Sub New(a As Action(Of SearchPart))
            _do = a
        End Sub
        Public Sub Report(value As SearchPart) Implements IProgress(Of SearchPart).Report
            _do(value)
        End Sub
    End Class

    ''' <summary>Cleaning a folder that the person chose takes away only what the app itself wrote.</summary>
    <Fact> Public Sub StreamFolderKeepsOtherFiles()
        Dim chosen = Directory.CreateTempSubdirectory("cs films ").FullName, ours = StreamFolder.Inside(chosen)
        Assert.StartsWith(Path.GetTempPath(), StreamFolder.Inside(""))
        Assert.Equal("", StreamFolder.Problem("")) : Assert.Equal("", StreamFolder.Problem(chosen))
        Assert.Equal((ours, False), StreamFolder.Ready(chosen))
        File.WriteAllText(Path.Combine(chosen, "mine.mkv"), "x") : Directory.CreateDirectory(Path.Combine(chosen, "w1234567890123"))
        For Each d In {"w1234567890123", "subs", "wedding", "w12"}
            Directory.CreateDirectory(Path.Combine(ours, d)) : File.WriteAllText(Path.Combine(ours, d, "a.mkv"), "x")
        Next
        StreamFolder.Clean(ours)
        Assert.Equal({"w12", "wedding"}, Directory.GetDirectories(ours).Select(Function(d) Path.GetFileName(d)).Order())
        Assert.True(File.Exists(Path.Combine(chosen, "mine.mkv"))) : Assert.True(Directory.Exists(Path.Combine(chosen, "w1234567890123")))
        Directory.Delete(ours, True) : Directory.CreateDirectory(Path.Combine(ours, "subs"))
        StreamFolder.Clean(ours)
        Assert.False(Directory.Exists(ours)) ' nothing left, so the folder goes too
        Directory.Delete(chosen, True)
        ' the drive was pulled out: the temp folder, and nothing is made in the old place
        Assert.Equal((StreamFolder.Inside(""), True), StreamFolder.Ready(chosen)) : Assert.False(Directory.Exists(chosen))
    End Sub

    <Fact> Public Sub BrokenOffUpdateGoesBack()
        Dim dir = Directory.CreateTempSubdirectory("cs back ").FullName, old = Path.Combine(dir, "Prowlarr.old")
        Directory.CreateDirectory(old) : File.WriteAllText(Path.Combine(old, PortableServer.ExeName), "old")
        Dim s As New PortableServer(dir)
        Assert.True(s.IsInstalled) : Assert.False(Directory.Exists(old))
        Directory.Delete(dir, True)
    End Sub

    ''' <summary>Two Prowlarr on one computer: updating ours, also with a version that does not start, never ends the other one.</summary>
    <Fact> Public Async Function LiveUpdateLeavesOtherProwlarrAlone() As Task
        If Environment.GetEnvironmentVariable("PROWLARR_LIVE") <> "1" Then Return
        Dim dir = Directory.CreateTempSubdirectory("cs update ").FullName, dir2 = Directory.CreateTempSubdirectory("cs other ").FullName, s As New PortableServer(dir)
        Await s.InstallAsync(Nothing, CancellationToken.None)
        CopyFolder(s.ProgramDir, Path.Combine(dir2, "Prowlarr"))
        Dim other As New PortableServer(dir2)
        other.WriteFirstConfig(PortableServer.FreePort(9896))
        Await other.StartAsync(CancellationToken.None)
        Dim others = Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(PortableServer.ExeName)).
            First(Function(p) p.MainModule.FileName.Equals(other.ExePath, StringComparison.OrdinalIgnoreCase))
        ' ours is one from before, which updates itself and runs: settling it once is enough
        Dim f = Path.Combine(s.DataDir, "config.xml"), x = System.Xml.Linq.XDocument.Load(f)
        x.Root.Element("UpdateAutomatically").Remove() : x.Save(f)
        Await s.StartAsync(CancellationToken.None)
        Assert.False(s.UpdatesItself)
        Dim key = s.ApiKey, port = s.Port
        Using c As New ProwlarrClient(s.LocalUrl, key)
            Await c.SetLoginAsync("cinescout", "test-pass-123", CancellationToken.None)
        End Using
        Assert.True(s.Settled) ' Prowlarr wrote its settings again and kept the line
        Assert.Equal("", Await s.NewerAsync(CancellationToken.None))
        Await Assert.ThrowsAsync(Of InvalidOperationException)(Function() s.ApplyAsync()) ' nothing is prepared, so nothing stops
        Assert.True(Await s.IsRunningAsync())
        Assert.NotEqual("", Await s.PrepareAsync(Nothing, CancellationToken.None))
        File.WriteAllText(Path.Combine(s.ProgramDir, "old.txt"), "old")
        Dim t = s.ApplyAsync()
        Assert.True(s.Applying)
        Await t
        Assert.False(s.Applying) : Assert.False(File.Exists(Path.Combine(s.ProgramDir, "old.txt")))
        Assert.True(Await s.IsRunningAsync()) : Assert.Equal(key, s.ApiKey) : Assert.Equal(port, s.Port)
        Assert.True(Await SignIn.WorksAsync(s.LocalUrl, "cinescout", "test-pass-123"))
        ' a version that ends at once: the old program and its database come back
        Directory.CreateDirectory(s.FreshDir)
        Dim bad = Path.Combine(s.FreshDir, PortableServer.ExeName)
        If OperatingSystem.IsWindows() Then
            File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), bad)
        Else
            File.WriteAllText(bad, "#!/bin/sh" & vbLf & "exit 1" & vbLf)
            File.SetUnixFileMode(bad, UnixFileMode.UserRead Or UnixFileMode.UserWrite Or UnixFileMode.UserExecute)
        End If
        File.WriteAllText(Path.Combine(s.ProgramDir, "old.txt"), "old")
        Await Assert.ThrowsAsync(Of InvalidOperationException)(Function() s.ApplyAsync())
        Assert.True(File.Exists(Path.Combine(s.ProgramDir, "old.txt"))) : Assert.True(Await s.IsRunningAsync())
        Assert.True(Await SignIn.WorksAsync(s.LocalUrl, "cinescout", "test-pass-123"))
        Assert.False(Directory.Exists(s.FreshDir) OrElse Directory.Exists(s.ProgramDir & ".old")) : Assert.Empty(Directory.GetFiles(s.DataDir, "before-update*"))
        others.Refresh()
        Assert.False(others.HasExited) : Assert.True(Await other.IsRunningAsync())
        Await s.StopAsync()
        Assert.True(Await other.IsRunningAsync())
        Await other.StopAsync()
        Directory.Delete(dir, True) : Directory.Delete(dir2, True)
    End Function

    ''' <summary>With a chosen network, not even the first request of a fresh Prowlarr may go another way.</summary>
    <Fact> Public Async Function LiveFirstRequestUsesTheChosenNetwork() As Task
        If Environment.GetEnvironmentVariable("PROWLARR_LIVE") <> "1" Then Return
        Dim dir = Directory.CreateTempSubdirectory("cs first ").FullName, srv As New PortableServer(Path.Combine(dir, "tools")), seen As New Concurrent.ConcurrentQueue(Of String)
        Dim l As New Net.Sockets.TcpListener(Net.IPAddress.Loopback, 0)
        l.Start()
        Dim t = Task.Run(Async Function()
                             While True
                                 Using c = Await l.AcceptTcpClientAsync()
                                     Dim r As New StreamReader(c.GetStream()), head = "", row As String
                                     Do
                                         row = Await r.ReadLineAsync()
                                         head &= row & vbLf
                                     Loop Until String.IsNullOrEmpty(row)
                                     seen.Enqueue(head)
                                     Await c.GetStream().WriteAsync(Text.Encoding.ASCII.GetBytes(If(head.Contains("Proxy-Authorization"), "HTTP/1.1 502 No", "HTTP/1.1 407 Who" & vbCrLf & "Proxy-Authenticate: Basic realm=""x""") & vbCrLf & "Content-Length: 0" & vbCrLf & "Connection: close" & vbCrLf & vbCrLf))
                                 End Using
                             End While
                         End Function)
        Try
            Await srv.InstallAsync(Nothing, CancellationToken.None)
            ServerNet.Own = True : ServerNet.Mode = NetMode.NetworkCard : ServerNet.ProxyPort = CType(l.LocalEndpoint, Net.IPEndPoint).Port
            NetEngine.Token = NetEngine.NewToken()
            Await srv.FirstStartAsync("first-pass-1", CancellationToken.None)
            Assert.True(Await SignIn.WorksAsync(srv.LocalUrl, PortableServer.User, "first-pass-1"))
            For i = 1 To 120
                If seen.Any(Function(x) x.Contains("Proxy-Authorization")) Then Exit For
                Await Task.Delay(500)
            Next
            Assert.Contains(seen, Function(x) x.StartsWith("CONNECT ") AndAlso x.Contains("Proxy-Authorization"))
            Assert.True(srv.Settled)
            ServerNet.Own = False
            Assert.False(srv.Settled) ' another way: it has to start again
        Finally
            ServerNet.Own = False : ServerNet.ProxyPort = 0 : ServerNet.Mode = NetMode.Direct
        End Try
        Await srv.StopAsync()
        l.Stop()
    End Function

    <Fact> Public Async Function SyncServerNeedsTheKey() As Task
        Dim key = SyncCrypt.NewKey(), calls = 0
        Using s As New SyncServer(key, 9890, Function(t)
                                                 calls += 1
                                                 Return Task.FromResult(t & "!")
                                             End Function), h As New Net.Http.HttpClient()
            Dim post = Async Function(body As Byte()) Await h.PostAsync($"http://127.0.0.1:{s.Port}/sync", New Net.Http.ByteArrayContent(body))
            Dim r = Await post(SyncCrypt.Seal(key, "Γεια", SyncCrypt.Ask))
            Assert.Equal("Γεια!", SyncCrypt.Open(key, Await r.Content.ReadAsByteArrayAsync(), SyncCrypt.Answer))
            Assert.Equal(403, CInt((Await post(SyncCrypt.Seal(SyncCrypt.NewKey(), "x", SyncCrypt.Ask))).StatusCode))
            Assert.Equal(403, CInt((Await post(SyncCrypt.Seal(key, "x", SyncCrypt.Answer))).StatusCode))
            Assert.Equal(403, CInt((Await post({1, 2, 3})).StatusCode))
            Assert.Equal(404, CInt((Await h.GetAsync($"http://127.0.0.1:{s.Port}/other")).StatusCode))
            Dim big = SyncCrypt.Seal(key, New String("x"c, 3000000), SyncCrypt.Ask)
            Assert.Equal(big.Length + 1, (Await (Await post(big)).Content.ReadAsByteArrayAsync()).Length)
            Assert.Equal(2, calls)
        End Using
    End Function

    <Fact> Public Sub SeasonsAlertsAndLanguages()
        Assert.True(Chooser.IsPack("Show.S01.1080p.WEB")) : Assert.True(Chooser.IsPack("Show Season 1 Complete")) : Assert.False(Chooser.IsPack("Show.S01E02.1080p")) : Assert.False(Chooser.IsPack("Show 1x02"))
        Dim r = Function(t As String, seeds As Integer) New Release With {.Title = t, .Match = 2, .Seeders = seeds}
        Assert.Equal("Show.S01.720p", Chooser.Best({r("Show.S01E01.1080p", 9), r("Show.S01.2160p", 0), r("Show.S01.HDCAM", 9), r("Show.S01.720p", 3)}, True).Title)
        Dim now = New Date(2026, 5, 5), e = Function(s As Integer, n As Integer, d As Integer) New EpisodeInfo With {.Season = s, .Number = n, .Aired = now.AddDays(d)}
        Dim all As New List(Of EpisodeInfo) From {e(1, 1, -30), e(1, 2, -1), e(1, 3, 6), e(0, 9, -1)}
        Dim last = EpisodeAlerts.Newest(all, now)
        Assert.Equal("1|2", EpisodeAlerts.Code(last))
        Assert.False(EpisodeAlerts.IsNews(last, "")) : Assert.True(EpisodeAlerts.IsNews(last, "1|1")) : Assert.False(EpisodeAlerts.IsNews(last, "1|2")) : Assert.False(EpisodeAlerts.IsNews(last, "2|1"))
        Assert.Equal(2, Catalog.Following(all, 1, 1, now).Number) : Assert.Null(Catalog.Following(all, 1, 2, now))
        Assert.Equal("fra", Languages.Same("fre")) : Assert.Equal("Français", Languages.OfFile("a.b.fr.srt")) : Assert.Equal("Português (Brasil)", Languages.OfFile("a.pt-BR.srt"))
        Assert.Equal(Languages.All.Length, Languages.All.Select(Function(x) x.Ext).Distinct().Count())
        Assert.Equal("cinescout://pair?s=1.2.3.4%3A97&sk=ab", Pairing.Create("", "secret", "1.2.3.4:97", "ab"))
    End Sub

    <Fact> Public Sub FileNamesAreSafe()
        For Each x In {("Face/Off (1997)", "Face Off (1997)"), ("Mission: Impossible?", "Mission Impossible"), ("CON", "Video CON"), ("..", "Video"), ("Στέλλα (1955)", "Στέλλα (1955)"), ("a. ", "a")}
            Assert.Equal(x.Item2, DownloadManager.CleanName(x.Item1))
        Next
        Assert.Equal(120, DownloadManager.CleanName(New String("x"c, 300)).Length)
    End Sub

    ''' <summary>A download with the real engine: its parts are on the disk, so it needs no other people to finish.</summary>
    Private Shared Async Function DownloadsWork(root As String) As Task
        Dim video(700000) As Byte
        Random.Shared.NextBytes(video)
        Dim pieces As New List(Of Byte)
        ' The torrent also holds Greek subtitles with old letters.
        Dim subs As Byte() = Text.Encoding.ASCII.GetBytes("1" & vbLf & "00:00:01,000 --> 00:00:02,000" & vbLf).Concat({&HEA, &HE1, &HE9}).Select(Function(x) CByte(x)).ToArray()
        Dim both = video.Concat(subs).ToArray()
        For at = 0 To both.Length - 1 Step 262144
            pieces.AddRange(System.Security.Cryptography.SHA1.HashData(both.AsSpan(at, Math.Min(262144, both.Length - at))))
        Next
        Dim tor = Text.Encoding.ASCII.GetBytes($"d4:infod5:filesld6:lengthi{video.Length}e4:pathl8:film.mkveed6:lengthi{subs.Length}e4:pathl12:film.gre.srteee4:name4:film12:piece lengthi262144e6:pieces{pieces.Count}:").Concat(pieces).Concat(Text.Encoding.ASCII.GetBytes("ee")).ToArray()
        Dim list As New List(Of DownloadItem), saved = 0, done As DownloadItem = Nothing
        Dim man As New DownloadManager(list, Path.Combine(root, "torrents"))
        AddHandler man.Changed, Sub() saved += 1
        AddHandler man.Finished, Sub(x) done = x
        Dim film = New MediaItem With {.Title = "Metropolis", .Year = 1927, .ImdbId = "tt0017136"}
        Dim d = man.Add(film, "Metropolis.1927.1080p.BluRay", New DownloadTarget With {.Data = tor}, Path.Combine(root, "Οι ταινίες μου"))
        Dim bad = man.Add(New MediaItem With {.Title = "Bad", .Kind = MediaKind.Series, .Season = 1, .Episode = 2}, "Bad", New DownloadTarget With {.Data = {1, 2, 3}}, root)
        Dim wait1 = man.Add(New MediaItem With {.Title = "Third"}, "Third", New DownloadTarget With {.Magnet = "magnet:?xt=urn:btih:" & New String("a"c, 40)}, root)
        Dim wait2 = man.Add(New MediaItem With {.Title = "Fourth"}, "Fourth", New DownloadTarget With {.Magnet = "magnet:?xt=urn:btih:" & New String("b"c, 40)}, root)
        Assert.Equal(Path.Combine(root, "Bad"), bad.Folder) : Assert.Equal("Bad S01E02", bad.Name) : Assert.Same(d, man.Find(film))
        Directory.CreateDirectory(Path.Combine(DownloadManager.Parts(d), "film"))
        File.WriteAllBytes(Path.Combine(DownloadManager.Parts(d), "film", "film.mkv"), video)
        File.WriteAllBytes(Path.Combine(DownloadManager.Parts(d), "film", "film.gre.srt"), subs)
        For i = 1 To 300
            Await man.TickAsync()
            If done IsNot Nothing AndAlso bad.State = DownloadState.Failed AndAlso wait1.State = DownloadState.Finding AndAlso wait2.State = DownloadState.Finding Then Exit For
            Await Task.Delay(100)
        Next
        Assert.Same(d, done) : Assert.Equal("torrent", bad.ErrorCode) : Assert.Equal(DownloadState.Finding, wait2.State)
        Assert.Equal(Path.Combine(root, "Οι ταινίες μου", "Metropolis (1927).mkv"), d.File)
        Assert.Equal(video, File.ReadAllBytes(d.File))
        Dim greek = Path.Combine(root, "Οι ταινίες μου", "Metropolis (1927).el.srt")
        Assert.Equal({greek}, d.Subtitles) : Assert.EndsWith("και", File.ReadAllText(greek)) : Assert.Equal(CByte(&HEF), File.ReadAllBytes(greek)(0))
        Assert.False(Directory.Exists(DownloadManager.Parts(d)))
        ' the engine ends and starts again: what is not finished is given to it once more
        Await NetEngine.StartAsync(NetMode.Direct, "", "", Path.Combine(root, "stream"), False)
        For i = 1 To 50
            Await man.TickAsync()
            If (Await NetEngine.JobsAsync()).Count = 2 Then Exit For
            Await Task.Delay(100)
        Next
        Assert.Equal(2, (Await NetEngine.JobsAsync()).Count)
        Await man.PauseAsync(wait1) : Await man.TickAsync()
        Assert.Single(Await NetEngine.JobsAsync()) : Assert.Equal(DownloadState.Paused, wait1.State)
        Await man.RemoveAsync(wait2, False)
        Assert.Empty(Await NetEngine.JobsAsync()) : Assert.False(Directory.Exists(DownloadManager.Parts(wait2)))
        Dim copy = Text.Json.JsonSerializer.Deserialize(Of List(Of DownloadItem))(Text.Json.JsonSerializer.Serialize(list))
        Assert.Equal(3, copy.Count) : Assert.Equal(DownloadState.Done, copy(2).State) : Assert.Equal(d.File, copy(2).File)
        Assert.True(saved > 5)
        If Environment.GetEnvironmentVariable("PROWLARR_LIVE") = "1" Then
            For i = 1 To 40
                Await man.TickAsync()
                If d.SubtitleTries >= 6 Then Exit For
                Await Task.Delay(1000)
            Next
            Assert.Contains(Path.Combine(root, "Οι ταινίες μου", "Metropolis (1927).en.srt"), d.Subtitles)
            Assert.All(d.Subtitles, Sub(f) Assert.Contains("-->", File.ReadAllText(f)))
        End If
        Await man.RemoveAsync(d, True)
        Assert.False(File.Exists(d.File))
    End Function

    ''' <summary>A name that exists nowhere: only a request that goes to the proxy can carry it.</summary>
    Private Shared Async Function ProwlarrUsesTheProxy(s As PortableServer, c As ProwlarrClient) As Task
        Dim l As New Sockets.TcpListener(IPAddress.Loopback, 0) : l.Start()
        Dim port = CType(l.LocalEndpoint, IPEndPoint).Port, got As New List(Of String)
        Dim fake = Task.Run(Async Function()
                                Do
                                    Dim t As Sockets.TcpClient
                                    Try
                                        t = Await l.AcceptTcpClientAsync()
                                    Catch ex As Exception
                                        Return
                                    End Try
                                    Using t
                                        Dim b(8191) As Byte
                                        Dim n = Await t.GetStream().ReadAsync(b)
                                        Dim head = Text.Encoding.ASCII.GetString(b, 0, n)
                                        SyncLock got
                                            got.Add(head)
                                        End SyncLock
                                        Dim a = If(head.Contains("Proxy-Authorization"), "HTTP/1.1 502 Bad Gateway", "HTTP/1.1 407 Proxy Authentication Required" & vbCrLf & "Proxy-Authenticate: Basic realm=""x""")
                                        Await t.GetStream().WriteAsync(Text.Encoding.ASCII.GetBytes(a & vbCrLf & "Content-Length: 0" & vbCrLf & "Connection: close" & vbCrLf & vbCrLf))
                                    End Using
                                Loop
                            End Function)
        Await c.SetProxyAsync(True, port, "secret-token", CancellationToken.None)
        Using h As New Net.Http.HttpClient()
            h.DefaultRequestHeaders.Add("X-Api-Key", s.ApiKey)
            Dim schema = Text.Json.Nodes.JsonNode.Parse(Await h.GetStringAsync(s.LocalUrl & "/api/v1/indexer/schema")).AsArray()
            Dim ix = schema.First(Function(n) n("implementation").ToString() = "Torznab" AndAlso n("name").ToString().Contains("Generic")).DeepClone().AsObject()
            ix("name") = "Far" : ix("enable") = True : ix("appProfileId") = 1 : ix("priority") = 25
            For Each f In ix("fields").AsArray()
                If f("name").ToString() = "baseUrl" Then f("value") = "http://indexer.invalid"
                If f("name").ToString() = "apiPath" Then f("value") = "/api"
            Next
            Await h.PostAsync(s.LocalUrl & "/api/v1/indexer", New Net.Http.StringContent(ix.ToJsonString(), Text.Encoding.UTF8, "application/json"))
        End Using
        SyncLock got
            Assert.Contains(got, Function(x) x.StartsWith("GET http://indexer.invalid/") AndAlso x.Contains("Proxy-Authorization: Basic " & Convert.ToBase64String(Text.Encoding.ASCII.GetBytes("cinescout:secret-token"))))
        End SyncLock
        Await c.SetProxyAsync(False, 0, "", CancellationToken.None)
        l.Stop()
        Await fake
    End Function

    <Fact>
    Public Sub UpdatesAreRecognised()
        Dim j = Function(v As String, host As String) $"{{""tag_name"":""v{v}"",""body"":""x"",""assets"":[{{""name"":""{Updater.Asset}"",""browser_download_url"":""{host}/{Updater.Asset}""}},{{""name"":""SHA256SUMS.txt"",""browser_download_url"":""{host}/SHA256SUMS.txt""}}]}}"
        Dim ours = "https://github.com/polemarxos/CineScout/releases/download/v"
        Assert.Equal(New Version(1, 10, 0), Updater.Parse(j("1.10.0", ours), New Version(1, 9, 2, 0)).Version)
        Assert.Null(Updater.Parse(j("1.2.0", ours), New Version(1, 2, 0, 0))) : Assert.Null(Updater.Parse(j("1.1.9", ours), New Version(1, 2, 0, 0)))
        Assert.Null(Updater.Parse(j("9.0.0", "https://example.org"), New Version(1, 2, 0, 0)))
        Dim h As New String("a"c, 64)
        Assert.Equal(h, Updater.SumOf(New String("b"c, 64) & "  other" & vbLf & h & "  " & Updater.Asset & vbLf, Updater.Asset))
    End Sub

    <Fact>
    Public Sub UpdateKeepsListAndProwlarr()
        Dim root = Directory.CreateTempSubdirectory("cs-up").FullName
        Dim put = Sub(p As String, t As String)
                      Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, p))) : File.WriteAllText(Path.Combine(root, p), t)
                  End Sub
        put("app/CineScout.exe", "old") : put("app/data/cinescout.json", "my list") : put("app/tools/Prowlarr-data/config.xml", "my key") : put("app/tools/cinescout-net.exe", "old")
        put("new/CineScout.exe", "new") : put("new/tools/cinescout-net.exe", "new") : put("new/libvlc/a.dll", "new") : put("new/data/cinescout.json", "wrong")
        Updater.Replace(Path.Combine(root, "new"), Path.Combine(root, "app"))
        Dim read = Function(p As String) File.ReadAllText(Path.Combine(root, "app", p))
        Assert.Equal({"new", "my list", "my key", "new", "new"}, {read("CineScout.exe"), read("data/cinescout.json"), read("tools/Prowlarr-data/config.xml"), read("tools/cinescout-net.exe"), read("libvlc/a.dll")})
        Assert.Empty(Directory.GetFiles(root, "*.new", SearchOption.AllDirectories))
        Directory.Delete(root, True)
    End Sub

    ''' <summary>The first server makes a backup by itself; a second, empty one takes it, with a chosen network on.</summary>
    Private Shared Async Function ImportsABackup(first As PortableServer) As Task
        Dim zip = ""
        Using h As New Net.Http.HttpClient()
            h.DefaultRequestHeaders.Add("X-Api-Key", first.ApiKey)
            Await h.PostAsync(first.LocalUrl & "/api/v1/command", New Net.Http.StringContent("{""name"":""Backup""}", Text.Encoding.UTF8, "application/json"))
            For i = 1 To 60
                zip = If(Directory.Exists(Path.Combine(first.DataDir, "Backups")), Directory.GetFiles(Path.Combine(first.DataDir, "Backups"), "*.zip", SearchOption.AllDirectories).FirstOrDefault(), "")
                If zip <> "" Then Exit For
                Await Task.Delay(500)
            Next
        End Using
        Assert.NotEqual("", zip)
        Await Task.Delay(1500)
        Dim dir = Directory.CreateTempSubdirectory("cs import ").FullName
        CopyFolder(first.ProgramDir, Path.Combine(dir, "Prowlarr"))
        Dim s As New PortableServer(dir)
        s.WantLan = False : s.WriteFirstConfig(PortableServer.FreePort(9800))
        Await s.StartAsync(CancellationToken.None)
        Dim key = s.ApiKey, port = s.Port
        Using c As New ProwlarrClient(s.LocalUrl, key)
            Assert.Equal(0, Await c.CountAsync("indexer", CancellationToken.None))
            File.WriteAllText(Path.Combine(dir, "wrong.zip"), "x")
            Assert.Equal("notbackup", (Await Assert.ThrowsAsync(Of ImportException)(Function() s.ImportAsync(Path.Combine(dir, "wrong.zip"), 0, "", True, CancellationToken.None))).Code)
            Assert.True(Await s.IsRunningAsync())
            Dim n = Await s.ImportAsync(zip, 45678, "secret", False, CancellationToken.None)
            Assert.True(n.Indexers >= 1)
            Assert.Equal(n.Indexers, Await c.CountAsync("indexer", CancellationToken.None))
            Assert.Equal(key, s.ApiKey) : Assert.Equal(port, s.Port) : Assert.False(s.LanAllowed)
            Assert.True(File.Exists(s.DefaultsPath))
            Using h As New Net.Http.HttpClient()
                h.DefaultRequestHeaders.Add("X-Api-Key", key)
                Dim host = Text.Json.Nodes.JsonNode.Parse(Await h.GetStringAsync(s.LocalUrl & "/api/v1/config/host"))
                Assert.Equal("True|http|127.0.0.1|45678|cinescout|secret|True", String.Join("|", {"proxyEnabled", "proxyType", "proxyHostname", "proxyPort", "proxyUsername", "proxyPassword", "proxyBypassLocalAddresses"}.Select(Function(k) If(host(k).ToString() = "true", "True", host(k).ToString()))))
            End Using
            Await c.SetLoginAsync("cinescout", "after-import-1", CancellationToken.None)
            Using h As New Net.Http.HttpClient(New Net.Http.HttpClientHandler With {.AllowAutoRedirect = False})
                Dim ok = Await h.PostAsync(s.LocalUrl & "/login", New Net.Http.FormUrlEncodedContent(New Dictionary(Of String, String) From {{"username", "cinescout"}, {"password", "after-import-1"}}))
                Assert.DoesNotContain("loginFailed", If(ok.Headers.Location?.ToString(), ""))
            End Using
            ' our own backup, made while the server runs: the API key goes away and comes back, the proxy of the other network does not
            Dim mine = Path.Combine(dir, "mine.zip")
            s.SaveBackup(mine)
            Assert.Equal(key, PortableServer.BackupKey(mine))
            Await s.ImportAsync(zip, 0, "", True, CancellationToken.None)
            Assert.Equal(first.ApiKey, s.ApiKey) : Assert.NotEqual(key, s.ApiKey) : Assert.Equal(port, s.Port)
            Using other As New ProwlarrClient(s.LocalUrl, first.ApiKey)
                Assert.Equal(n.Indexers, Await other.CountAsync("indexer", CancellationToken.None))
            End Using
            Await Assert.ThrowsAsync(Of ProwlarrException)(Function() c.CountAsync("indexer", CancellationToken.None))
            Dim stale = Path.Combine(s.DataDir, "before-import.db-wal")
            File.WriteAllText(stale, "old")
            Await s.ImportAsync(mine, 0, "", True, CancellationToken.None)
            Assert.False(File.Exists(stale) AndAlso New FileInfo(stale).Length = 3)
            Assert.Equal(key, s.ApiKey)
            Assert.Equal(n.Indexers, Await c.CountAsync("indexer", CancellationToken.None))
            Using h As New Net.Http.HttpClient()
                h.DefaultRequestHeaders.Add("X-Api-Key", key)
                Assert.Equal("false", Text.Json.Nodes.JsonNode.Parse(Await h.GetStringAsync(s.LocalUrl & "/api/v1/config/host"))("proxyEnabled").ToString())
            End Using
            Await OnlyIndexers(s, c, zip, dir)
            ' settings that Prowlarr can't open: the working ones must come back
            Dim broken = Path.Combine(dir, "broken")
            Directory.CreateDirectory(broken)
            IO.Compression.ZipFile.ExtractToDirectory(zip, broken)
            Using db As New Microsoft.Data.Sqlite.SqliteConnection("Pooling=False;Data Source=" & Directory.GetFiles(broken, "prowlarr.db", SearchOption.AllDirectories)(0))
                db.Open()
                Using q = db.CreateCommand()
                    q.CommandText = "DROP TABLE ""VersionInfo"""
                    q.ExecuteNonQuery()
                End Using
            End Using
            IO.Compression.ZipFile.CreateFromDirectory(broken, Path.Combine(dir, "broken.zip"))
            Assert.Equal("start", (Await Assert.ThrowsAsync(Of ImportException)(Function() s.ImportAsync(Path.Combine(dir, "broken.zip"), 0, "", True, CancellationToken.None))).Code)
            Assert.Equal(key, s.ApiKey)
            Assert.Equal(n.Indexers, Await c.CountAsync("indexer", CancellationToken.None))
        End Using
        Await s.StopAsync()
        Try
            Directory.Delete(dir, True)
        Catch ex As IOException
        End Try
    End Function

    ''' <summary>Save Indexers and Import Indexers, with the real Prowlarr: tags, profile and FlareSolverr follow, nothing else changes.</summary>
    Private Shared Async Function OnlyIndexers(s As PortableServer, c As ProwlarrClient, zip As String, dir As String) As Task
        Dim none = CancellationToken.None, key = s.ApiKey, file1 = Path.Combine(dir, "indexers.json")
        Using h As New Net.Http.HttpClient()
            h.DefaultRequestHeaders.Add("X-Api-Key", key)
            Dim ask = Async Function(p As String) CType(Text.Json.Nodes.JsonNode.Parse(Await h.GetStringAsync(s.LocalUrl & "/api/v1/" & p)), Text.Json.Nodes.JsonNode)
            Dim send = Async Function(m As Net.Http.HttpMethod, p As String, body As Text.Json.Nodes.JsonNode) As Task(Of Text.Json.Nodes.JsonNode)
                           Using q As New Net.Http.HttpRequestMessage(m, s.LocalUrl & "/api/v1/" & p)
                               If body IsNot Nothing Then q.Content = New Net.Http.StringContent(body.ToJsonString(), Text.Encoding.UTF8, "application/json")
                               Dim r = Await h.SendAsync(q), t = Await r.Content.ReadAsStringAsync()
                               Assert.True(r.IsSuccessStatusCode, t)
                               Return If(t = "", Nothing, Text.Json.Nodes.JsonNode.Parse(t))
                           End Using
                       End Function
            ' a tag, and a FlareSolverr that uses it
            Dim tag = (Await send(Net.Http.HttpMethod.Post, "tag", New Text.Json.Nodes.JsonObject From {{"label", "flare"}}))("id").ToString()
            ' (written straight into the database: Prowlarr itself wants to reach a FlareSolverr first)
            Using db As New Microsoft.Data.Sqlite.SqliteConnection("Pooling=False;Data Source=" & Path.Combine(s.DataDir, "prowlarr.db")), q = db.CreateCommand()
                db.Open()
                q.CommandText = "INSERT INTO IndexerProxies (Name, Settings, Implementation, ConfigContract, Tags) VALUES ('Flare', '{""host"":""http://localhost:8191/"",""requestTimeout"":60}', 'FlareSolverr', 'FlareSolverrSettings', '[" & tag & "]')"
                q.ExecuteNonQuery()
            End Using
            Dim before = (Await ask("indexer")).AsArray()(0).DeepClone(), id = before("id").ToString(), title = before("name").ToString()
            Dim n = s.SaveIndexers(file1)
            Assert.Equal((Await ask("indexer")).AsArray().Count, n)
            Dim o = Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file1))
            o("Indexers")(0)("Tags") = "[" & tag & "]" : File.WriteAllText(file1, o.ToJsonString())
            ' the indexer, its tag and the proxy go away; other tags take the old numbers
            Await send(Net.Http.HttpMethod.Delete, "indexer/" & id, Nothing)
            Await send(Net.Http.HttpMethod.Delete, "indexerproxy/" & (Await ask("indexerproxy"))(0)("id").ToString(), Nothing)
            Await send(Net.Http.HttpMethod.Delete, "tag/" & tag, Nothing)
            Await send(Net.Http.HttpMethod.Post, "tag", New Text.Json.Nodes.JsonObject From {{"label", "other"}})
            Assert.Equal(n - 1, Await c.CountAsync("indexer", none))
            If n = 1 Then Assert.Equal(0, s.SaveIndexers(Path.Combine(dir, "none.json"))) : Assert.False(File.Exists(Path.Combine(dir, "none.json")))
            Dim host = (Await ask("config/host")).ToJsonString()
            Dim r1 = Await s.ImportIndexersAsync(file1, none)
            Assert.Equal((1, n - 1), (r1.Added, r1.Replaced))
            Dim back = (Await ask("indexer")).AsArray().First(Function(x) x("name").ToString() = title)
            Assert.Equal(before("fields").ToJsonString(), back("fields").ToJsonString()) : Assert.Equal(before("enable").ToString(), back("enable").ToString())
            Dim flare = (Await ask("tag")).AsArray().First(Function(x) x("label").ToString() = "flare")("id").ToString()
            Assert.Equal("[" & flare & "]", back("tags").ToJsonString())
            Assert.Equal("[" & flare & "]", (Await ask("indexerproxy")).AsArray().Single()("tags").ToJsonString())
            Assert.Equal(host, (Await ask("config/host")).ToJsonString()) : Assert.Equal(key, s.ApiKey)
            ' once more, and out of a whole backup: nothing doubles
            r1 = Await s.ImportIndexersAsync(file1, none) : Assert.Equal((0, n), (r1.Added, r1.Replaced))
            r1 = Await s.ImportIndexersAsync(zip, none) : Assert.Equal((0, n), (r1.Added, r1.Replaced))
            Assert.Equal(n, Await c.CountAsync("indexer", none)) : Assert.Single((Await ask("indexerproxy")).AsArray())
            Assert.Equal(host, (Await ask("config/host")).ToJsonString())
            ' other files: refused, and Prowlarr goes on
            For Each t In {"x", "{}", "{""file"":""cinescout-indexers""}"}
                File.WriteAllText(Path.Combine(dir, "bad.json"), t)
                Dim ex = Await Assert.ThrowsAsync(Of ImportException)(Function() s.ImportIndexersAsync(Path.Combine(dir, "bad.json"), none))
                Assert.Equal(If(t.Contains("cinescout"), "noindexers", "notindexers"), ex.Code)
            Next
            Assert.True(Await s.IsRunningAsync()) : Assert.False(File.Exists(Path.Combine(s.DataDir, "import.db")))
        End Using
    End Function

    Private Shared Sub CopyFolder(a As String, b As String)
        For Each f In Directory.GetFiles(a, "*", SearchOption.AllDirectories)
            Dim t = Path.Combine(b, Path.GetRelativePath(a, f))
            Directory.CreateDirectory(Path.GetDirectoryName(t))
            File.Copy(f, t)
        Next
    End Sub

    <Fact>
    Public Sub EpisodesAreInOrder()
        Dim l = Catalog.ParseEpisodes("{""meta"":{""videos"":[{""season"":0,""number"":1,""name"":""Extra""},{""season"":2,""episode"":1,""name"":""C"",""released"":""2999-01-01T00:00:00.000Z""},{""season"":1,""episode"":10,""name"":""B""},{""season"":1,""episode"":2,""name"":""A2""},{""season"":1,""episode"":1,""name"":""A1""},{""season"":1,""episode"":1,""name"":""again""},{""season"":1,""name"":""no number""}]}}")
        Assert.Equal({"1x1 A1", "1x2 A2", "1x10 B", "2x1 C", "0x1 Extra"}, l.Select(Function(x) $"{x.Season}x{x.Number} {x.Title}"))
        Assert.Equal("A2", Catalog.NextEpisode(l, Function(s, e) s = 1 AndAlso e = 1, Date.UtcNow).Title)
        Assert.Equal("A1", Catalog.NextEpisode(l, Function(s, e) s = 1, Date.UtcNow).Title)
        Assert.Empty(Catalog.ParseEpisodes("{""meta"":{}}"))
    End Sub

    <Fact>
    Public Sub FirewallRulesThatBlock()
        Dim me1 = {"C:\Apps\CineScout\CineScout.exe"}, app = "App=c:\apps\cinescout\cinescout.exe|"
        Dim one = Function(t As String) String.Join(",", FirewallRules.Blocking({"v2.33|" & t}, me1))
        Assert.Equal("Mine", one("Action=Block|Active=TRUE|Dir=In|" & app & "Name=Mine|EmbedCtxt=x|"))
        Assert.Equal("Mine", one("Action=Block|Active=TRUE|Dir=In|Protocol=17|Profile=Private|Profile=Public|" & app & "Name=Mine|"))
        Assert.Equal("c:\apps\cinescout\cinescout.exe", one("Action=Block|Active=TRUE|Dir=In|" & app & "Name=@x.dll,-1|"))
        For Each t In {"Action=Allow|Active=TRUE|Dir=In|" & app, "Action=Block|Active=FALSE|Dir=In|" & app, "Action=Block|Active=TRUE|Dir=Out|" & app, "Action=Block|Active=TRUE|Dir=In|Profile=Public|" & app,
                       "Action=Block|Active=TRUE|Dir=In|RA4=192.168.1.50|" & app, "Action=Block|Active=TRUE|Dir=In|LPort=80|" & app, "Action=Block|Active=TRUE|Dir=In|App=C:\Other\CineScout.exe|", "Action=Block|Active=TRUE|Dir=In|", "", "|=|"}
            Assert.Equal("", one(t & "Name=Mine|"))
        Next
        Assert.Single(FirewallRules.Blocking({"Action=Block|Active=TRUE|Dir=In|Protocol=6|" & app & "Name=A|", "Action=Block|Active=TRUE|Dir=In|Protocol=17|" & app & "Name=A|"}, me1))
    End Sub

    <Fact>
    Public Sub UpdateFromThePage()
        Dim at = Function(u As String) Updater.FromPage(New Uri(u), New Version(1, 9, 2, 0))
        Dim x = at("https://github.com/polemarxos/CineScout/releases/tag/v1.10.0")
        Assert.Equal(New Version(1, 10, 0), x.Version)
        Assert.Equal("https://github.com/polemarxos/CineScout/releases/download/v1.10.0/CineScout-win-x64.zip", x.FileUrl)
        For Each u In {"https://github.com/polemarxos/CineScout/releases/tag/v1.9.2", "https://github.com/polemarxos/CineScout/releases", "https://example.org/polemarxos/CineScout/releases/tag/v9.0.0", "https://github.com/polemarxos/CineScout/releases/tag/v9.0.0/../../x"}
            Assert.Null(at(u))
        Next
    End Sub
End Class
