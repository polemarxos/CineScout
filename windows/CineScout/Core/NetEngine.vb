Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Net.Http
Imports System.Net.NetworkInformation
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

Public Enum NetMode
    Direct
    NetworkCard
    WireGuard
End Enum

Public Class NetException
    Inherits Exception
    ''' <summary>missing, interface, wgconfig, wgendpoint, start, novideo, space, torrent …</summary>
    Public ReadOnly Property Code As String
    Public Sub New(code As String, detail As String)
        MyBase.New(If(detail = "", code, detail))
        Me.Code = code
    End Sub
End Class

Public Class TvInfo
    Public Property Name As String = ""
    Public Property Address As String = ""
    Public Property Port As Integer
End Class

''' <summary>What the engine says about one download.</summary>
Public Class EngineJob
    Public Property State As String = ""
    Public Property ErrorCode As String = ""
    Public Property Detail As String = ""
    Public Property File As String = ""
    Public Property Size As Long
    Public Property Have As Long
    Public Property Speed As Long
    Public Property Peers As Integer
    Public Property Seen As String = ""
    Public Property SeenBy As Integer
    Public Property SeenElse As String = ""
    ''' <summary>Why the video may not be the movie: name, program or empty.</summary>
    Public Property Odd As String = ""
    ''' <summary>Subtitles of the torrent, saved next to the finished video.</summary>
    Public Property Subs As New List(Of String)
End Class

''' <summary>
''' Runs tools\cinescout-net.exe, which carries all internet traffic of the app.
''' With a chosen card or WireGuard there is no other way out: if it is down, requests fail.
''' </summary>
Public Module NetEngine
    Public Property Mode As NetMode = NetMode.Direct
    Public Property ExePath As String = Path.Combine(AppContext.BaseDirectory, "tools", "cinescout-net.exe")
    Public Property ProxyPort As Integer
    Public Property Token As String = ""
    Public Property ControlUrl As String = ""

    Private _process As Process
    Private _detached As Boolean
    Private ReadOnly Local As New HttpClient(New HttpClientHandler With {.UseProxy = False}) With {.Timeout = Timeout.InfiniteTimeSpan}

    Public ReadOnly Property Running As Boolean
        Get
            Return _process IsNot Nothing AndAlso Not _process.HasExited
        End Get
    End Property

    Public Function NewToken() As String
        Return Convert.ToHexString(RandomNumberGenerator.GetBytes(20)).ToLowerInvariant()
    End Function

    ''' <summary>Every HttpClient of the app uses this. Home addresses stay in the home.</summary>
    Public Class Route
        Implements IWebProxy

        Private ReadOnly Now1 As New Pass()

        Public Property Credentials As ICredentials Implements IWebProxy.Credentials
            Get
                Return Now1
            End Get
            Set(value As ICredentials)
            End Set
        End Property

        ''' <summary>A HttpClient asks for these only once and keeps them, but the network can change later. So it gets something that looks each time.</summary>
        Private Class Pass
            Implements ICredentials
            Public Function GetCredential(uri As Uri, authType As String) As NetworkCredential Implements ICredentials.GetCredential
                Return If(Mode = NetMode.Direct, HttpClient.DefaultProxy.Credentials?.GetCredential(uri, authType), New NetworkCredential("cinescout", Token))
            End Function
        End Class

        Public Function GetProxy(destination As Uri) As Uri Implements IWebProxy.GetProxy
            If IsHome(destination.Host) Then Return Nothing
            If Mode = NetMode.Direct Then Return HttpClient.DefaultProxy.GetProxy(destination)
            ' Port 9 answers nobody: with the engine down nothing may slip out.
            Return New Uri("http://127.0.0.1:" & If(Running, ProxyPort, 9))
        End Function

        Public Function IsBypassed(host As Uri) As Boolean Implements IWebProxy.IsBypassed
            Return IsHome(host.Host) OrElse (Mode = NetMode.Direct AndAlso HttpClient.DefaultProxy.IsBypassed(host))
        End Function
    End Class

    Public Function Handler(Optional redirects As Boolean = True) As HttpMessageHandler
        Return New DebugLog.HttpNotes(New HttpClientHandler With {.AllowAutoRedirect = redirects, .AutomaticDecompression = DecompressionMethods.All, .UseProxy = True, .Proxy = New Route()})
    End Function

    Public Function IsHome(host As String) As Boolean
        Dim h = host.Trim("["c, "]"c), ip As IPAddress = Nothing
        If Not IPAddress.TryParse(h, ip) Then Return Not h.Contains("."c) OrElse h.EndsWith(".local", StringComparison.OrdinalIgnoreCase) OrElse h.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase)
        If ip.IsIPv4MappedToIPv6 Then ip = ip.MapToIPv4()
        If IPAddress.IsLoopback(ip) OrElse ip.IsIPv6LinkLocal OrElse ip.IsIPv6UniqueLocal Then Return True
        If ip.AddressFamily <> AddressFamily.InterNetwork Then Return False
        Dim b = ip.GetAddressBytes()
        If b(0) = 100 AndAlso b(1) >= 64 AndAlso b(1) <= 127 Then Return True
        Return b(0) = 10 OrElse (b(0) = 172 AndAlso b(1) >= 16 AndAlso b(1) <= 31) OrElse (b(0) = 192 AndAlso b(1) = 168) OrElse (b(0) = 169 AndAlso b(1) = 254)
    End Function

    Private Function AllCards() As NetworkInterface()
        Try
            Return NetworkInterface.GetAllNetworkInterfaces()
        Catch ex As NetworkInformationException
            Return Array.Empty(Of NetworkInterface)()
        End Try
    End Function

    ''' <summary>The cards that are connected now: name for the program, text for the person.</summary>
    Public Function Cards() As List(Of (Name As String, Text As String))
        Return AllCards().
            Where(Function(n) n.OperationalStatus = OperationalStatus.Up AndAlso n.NetworkInterfaceType <> NetworkInterfaceType.Loopback).
            Select(Function(n) (Card:=n, Ip:=n.GetIPProperties().UnicastAddresses.FirstOrDefault(Function(a) a.Address.AddressFamily = AddressFamily.InterNetwork AndAlso Not a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))?.Address)).
            Where(Function(x) x.Ip IsNot Nothing).
            Select(Function(x) (x.Card.Name, $"{x.Card.Name} · {x.Ip} · {x.Card.Description}")).ToList()
    End Function

    Private Function DnsOf(card As String) As JsonArray
        Dim a As New JsonArray()
        Dim n = AllCards().FirstOrDefault(Function(x) x.Name = card)
        If n IsNot Nothing Then
            For Each d In n.GetIPProperties().DnsAddresses.Where(Function(x) x.AddressFamily = AddressFamily.InterNetwork)
                a.Add(d.ToString())
            Next
        End If
        Return a
    End Function

    ''' <summary>Starts the engine, or starts it again with other settings.</summary>
    Public Async Function StartAsync(newMode As NetMode, card As String, wireGuard As String, dataDir As String, detach As Boolean) As Task
        Await StopAsync().ConfigureAwait(False)
        Mode = newMode
        Dim r = Await LaunchAsync(newMode, card, wireGuard, dataDir, detach, ProxyPort, "engine").ConfigureAwait(False)
        ProxyPort = r.ProxyPort : ControlUrl = r.Url
        _process = r.Program : _detached = detach
    End Function

    ''' <summary>Starts one engine. The app has one; the portable Prowlarr gets its own when it has its own network.</summary>
    Friend Async Function LaunchAsync(newMode As NetMode, card As String, wireGuard As String, dataDir As String, detach As Boolean, port As Integer, log As String) As Task(Of (Program As Process, ProxyPort As Integer, Url As String))
        If Token = "" Then Token = NewToken()
        If Not File.Exists(ExePath) Then Throw New NetException("missing", ExePath)
        Dim psi As New ProcessStartInfo(ExePath) With {.UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardInput = True, .RedirectStandardOutput = True, .StandardInputEncoding = New UTF8Encoding(False)}
        Dim cfg As New JsonObject From {
            {"token", Token}, {"data", dataDir}, {"mode", {"direct", "interface", "wireguard"}(CInt(newMode))}, {"interface", card}, {"dns", DnsOf(card)},
            {"wireguard", If(newMode = NetMode.WireGuard, wireGuard, "")}, {"proxyPort", port}, {"detach", detach}, {"log", If(DebugLog.Enabled AndAlso DebugLog.Folder <> "", Path.Combine(DebugLog.Folder, log & ".log"), "")}}
        DebugLog.Hide(Token)
        DebugLog.Write(log, $"start, mode {newMode}, card {card}, detached {detach}")
        Dim p As Process
        Try
            p = Process.Start(psi)
        Catch ex As ComponentModel.Win32Exception
            Throw New NetException("start", ex.Message)
        End Try
        Try
            Await p.StandardInput.WriteLineAsync(cfg.ToJsonString()).ConfigureAwait(False)
            Await p.StandardInput.FlushAsync().ConfigureAwait(False)
            Dim line = Await p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(40)).ConfigureAwait(False)
            Dim r = If(String.IsNullOrEmpty(line), Nothing, JsonNode.Parse(line))
            If r Is Nothing Then Throw New NetException("start", "")
            If r("error") IsNot Nothing Then Throw New NetException(r("error").ToString(), If(r("detail")?.ToString(), ""))
            DebugLog.Write(log, "runs, process " & p.Id)
            Return (p, r("proxyPort").GetValue(Of Integer)(), $"http://127.0.0.1:{r("port")}/{Token}")
        Catch ex As Exception
            DebugLog.Write(log, "did not start: " & DebugLog.Short1(ex))
            If Not p.HasExited Then p.Kill()
            p.Dispose()
            If TypeOf ex Is NetException Then Throw
            Throw New NetException("start", ex.Message)
        End Try
    End Function

    ''' <summary>An engine that was left running for Prowlarr by an earlier start of the app.</summary>
    Public Async Function StopOldAsync(url As String) As Task
        If Not url.StartsWith("http://127.0.0.1:", StringComparison.Ordinal) Then Return
        Try
            Using cts As New CancellationTokenSource(2000)
                Await Local.PostAsync(url & "/quit", Nothing, cts.Token).ConfigureAwait(False)
            End Using
            Await Task.Delay(400).ConfigureAwait(False)
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException
        End Try
    End Function

    Public Async Function StopAsync() As Task
        Dim p = _process
        _process = Nothing
        If p Is Nothing Then Return
        If Not p.HasExited Then
            Await StopOldAsync(ControlUrl).ConfigureAwait(False)
            If Not p.WaitForExit(4000) Then p.Kill()
        End If
        p.Dispose()
    End Function

    Public ReadOnly Property Detached As Boolean
        Get
            Return Running AndAlso _detached
        End Get
    End Property

    Private Function CallAsync(method As HttpMethod, path As String, body As JsonNode, ct As CancellationToken) As Task(Of JsonNode)
        If Not Running Then Throw New NetException("start", "")
        Return AskAsync(ControlUrl, method, path, body, ct)
    End Function

    Friend Async Function AskAsync(engine As String, method As HttpMethod, path As String, body As JsonNode, ct As CancellationToken) As Task(Of JsonNode)
        Using req As New HttpRequestMessage(method, engine & path)
            If body IsNot Nothing Then req.Content = New StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
            Using resp = Await Local.SendAsync(req, ct).ConfigureAwait(False)
                Dim n = JsonNode.Parse(Await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(False))
                If Not resp.IsSuccessStatusCode Then Throw New NetException(If(n?("error")?.ToString(), "start"), If(n?("detail")?.ToString(), ""))
                Return n
            End Using
        End Using
    End Function

    Public Async Function StatusAsync() As Task(Of (Up As Boolean, Detail As String))
        If Not Running Then Return (False, "")
        Return Await StatusOf(ControlUrl).ConfigureAwait(False)
    End Function

    Friend Async Function StatusOf(engine As String) As Task(Of (Up As Boolean, Detail As String))
        Try
            Using cts As New CancellationTokenSource(3000)
                Dim n = Await AskAsync(engine, HttpMethod.Get, "/status", Nothing, cts.Token).ConfigureAwait(False)
                Return (n("up").GetValue(Of Boolean)(), n("detail").ToString())
            End Using
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is NetException
            Return (False, "")
        End Try
    End Function

    ''' <summary>The address and country that the world sees.</summary>
    Public Function CheckAsync() As Task(Of String)
        If Not Running Then Throw New NetException("start", "")
        Return CheckOf(ControlUrl)
    End Function

    Friend Async Function CheckOf(engine As String) As Task(Of String)
        Using cts As New CancellationTokenSource(30000)
            Dim n = Await AskAsync(engine, HttpMethod.Get, "/check", Nothing, cts.Token).ConfigureAwait(False)
            Return n("ip")?.ToString() & " (" & n("loc")?.ToString() & ")"
        End Using
    End Function

    Public Async Function OpenAsync(target As DownloadTarget, season As Integer, episode As Integer, free As Long, peers As String(), ct As CancellationToken, Optional folder As String = "", Optional titles As String() = Nothing, Optional minutes As Integer = -1) As Task(Of (Url As String, File As String, Id As String, Odd As String))
        Dim body As New JsonObject From {{"magnet", target.Magnet}, {"season", season}, {"episode", episode}, {"free", free}, {"folder", folder}}
        If target.Data IsNot Nothing Then body("torrent") = Convert.ToBase64String(target.Data)
        If peers IsNot Nothing Then body("peers") = New JsonArray(peers.Select(Function(p) CType(JsonValue.Create(p), JsonNode)).ToArray())
        If titles IsNot Nothing AndAlso titles.Length > 0 Then body("titles") = Names(titles) : body("minutes") = minutes
        Dim n = Await CallAsync(HttpMethod.Post, "/open", body, ct).ConfigureAwait(False)
        Return (ControlUrl.Substring(0, ControlUrl.LastIndexOf("/"c)) & n("path").ToString(), n("file").ToString(), If(n("id")?.ToString(), ""), If(n("odd")?.ToString(), ""))
    End Function

    Private Function Names(titles As IEnumerable(Of String)) As JsonArray
        Return New JsonArray(titles.Where(Function(t) t <> "").Select(Function(t) CType(JsonValue.Create(t), JsonNode)).ToArray())
    End Function

    Private Function WantedSubs() As String
        Return String.Join(",", Catalog.SubtitleLanguages.Select(AddressOf Languages.Ext))
    End Function

    ''' <summary>The subtitle files that came inside the torrent of this video. It waits for them, up to 90 seconds.</summary>
    Public Async Function SubsAsync(id As String, ct As CancellationToken) As Task(Of List(Of SubtitleTrack))
        Dim n = Await CallAsync(HttpMethod.Get, $"/subs?id={id}&langs={WantedSubs()}", Nothing, ct).ConfigureAwait(False)
        Return n("subs").AsArray().Select(Function(s) New SubtitleTrack With {.Language = Catalog.SubtitleLanguages.First(Function(l) Languages.Ext(l) = s("lang").ToString()), .Name = s("name").ToString(), .Ext = s("ext").ToString(), .Data = Convert.FromBase64String(s("data").ToString())}).ToList()
    End Function

    ''' <summary>TVs with Chromecast in the home network. It asks on every connected card, because the home can hide behind virtual ones.</summary>
    Public Async Function TvsAsync(ct As CancellationToken) As Task(Of List(Of TvInfo))
        Dim ips = Cards2().Distinct().Take(30)
        Dim n = Await CallAsync(HttpMethod.Get, "/tvs?ips=" & String.Join(",", ips), Nothing, ct).ConfigureAwait(False)
        Return n("tvs").AsArray().Select(Function(t) New TvInfo With {.Name = t("name").ToString(), .Address = t("ip").ToString(), .Port = t("port").GetValue(Of Integer)()}).DistinctBy(Function(t) t.Name).ToList()
    End Function

    Private Function Cards2() As List(Of String)
        Return AllCards().Where(Function(n) n.OperationalStatus = OperationalStatus.Up).SelectMany(Function(n) n.GetIPProperties().UnicastAddresses).
            Where(Function(a) a.Address.AddressFamily = AddressFamily.InterNetwork).Select(Function(a) a.Address.ToString()).ToList()
    End Function

    Public Async Function StatsAsync(ct As CancellationToken, Optional length As Long = 0, Optional still As Boolean = False) As Task(Of (Speed As Long, Peers As Integer, Percent As Integer, File As String, Known As Integer, Got As Long, TooShort As Boolean))
        Dim n = Await CallAsync(HttpMethod.Get, $"/stats?length={length}&still={If(still, 1, 0)}", Nothing, ct).ConfigureAwait(False)
        Return (n("speed").GetValue(Of Long)(), n("peers").GetValue(Of Integer)(), n("percent").GetValue(Of Integer)(), n("file").ToString(), n("known").GetValue(Of Integer)(), n("got").GetValue(Of Long)(), n("short").GetValue(Of Boolean)())
    End Function

    ''' <summary>Starts a download that is kept, or goes on with it.</summary>
    Public Async Function AddAsync(d As DownloadItem, target As DownloadTarget, free As Long, Optional peers As String() = Nothing) As Task
        Dim body As New JsonObject From {{"id", d.Id}, {"folder", d.Folder}, {"name", d.Name}, {"magnet", target.Magnet}, {"season", d.Item.Season}, {"episode", d.Item.Episode}, {"free", free}, {"subs", WantedSubs()}, {"titles", Names({d.Item.Title, d.Item.AltTitle})}}
        If target.Data IsNot Nothing Then body("torrent") = Convert.ToBase64String(target.Data)
        If peers IsNot Nothing Then body("peers") = New JsonArray(peers.Select(Function(p) CType(JsonValue.Create(p), JsonNode)).ToArray())
        Using cts As New CancellationTokenSource(20000)
            Await CallAsync(HttpMethod.Post, "/add", body, cts.Token).ConfigureAwait(False)
        End Using
    End Function

    Public Async Function JobsAsync() As Task(Of Dictionary(Of String, EngineJob))
        Using cts As New CancellationTokenSource(10000)
            Dim n = Await CallAsync(HttpMethod.Get, "/jobs", Nothing, cts.Token).ConfigureAwait(False)
            Return n("jobs").AsArray().ToDictionary(Function(j) j("id").ToString(), Function(j) New EngineJob With {
                .State = j("state").ToString(), .ErrorCode = j("error").ToString(), .Detail = j("detail").ToString(), .File = j("file").ToString(),
                .Size = j("size").GetValue(Of Long)(), .Have = j("have").GetValue(Of Long)(), .Speed = j("speed").GetValue(Of Long)(), .Peers = j("peers").GetValue(Of Integer)(),
                .Seen = If(j("seen")?.ToString(), ""), .SeenBy = If(j("seenBy")?.GetValue(Of Integer)(), 0), .SeenElse = If(j("others")?.ToString(), ""), .Odd = If(j("odd")?.ToString(), ""),
                .Subs = If(TryCast(j("subs"), JsonArray), New JsonArray()).Select(Function(s) s("file").ToString()).ToList()})
        End Using
    End Function

    ''' <summary>Ends a download. With a folder its parts are deleted too.</summary>
    Public Async Function DropAsync(id As String, folder As String) As Task
        Try
            Using cts As New CancellationTokenSource(20000)
                Await CallAsync(HttpMethod.Post, "/drop?id=" & id & If(folder = "", "", "&delete=1&folder=" & Uri.EscapeDataString(folder)), Nothing, cts.Token).ConfigureAwait(False)
            End Using
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is NetException
        End Try
    End Function

    Public Async Function StopWatchingAsync() As Task
        Try
            Using cts As New CancellationTokenSource(10000)
                Await CallAsync(HttpMethod.Post, "/stop", Nothing, cts.Token).ConfigureAwait(False)
            End Using
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is NetException
        End Try
    End Function
End Module

''' <summary>
''' The way out of the portable Prowlarr. Normally the same as the app's; with an own choice it gets an engine of its own.
''' If that is down, Prowlarr's proxy address answers nobody and nothing goes out.
''' </summary>
Public Module ServerNet
    ''' <summary>False = the same as the app.</summary>
    Public Property Own As Boolean
    Public Property Mode As NetMode = NetMode.Direct
    Public Property ProxyPort As Integer
    Public Property ControlUrl As String = ""
    Private _process As Process
    Private _detached As Boolean

    Public ReadOnly Property Running As Boolean
        Get
            Return _process IsNot Nothing AndAlso Not _process.HasExited
        End Get
    End Property

    Public ReadOnly Property Detached As Boolean
        Get
            Return Running AndAlso _detached
        End Get
    End Property

    ''' <summary>Prowlarr has to go through an engine.</summary>
    Public ReadOnly Property Wanted As Boolean
        Get
            Return If(Own, Mode, NetEngine.Mode) <> NetMode.Direct
        End Get
    End Property

    ''' <summary>Port 9 answers nobody.</summary>
    Public ReadOnly Property Port As Integer
        Get
            Dim p = If(Own, ProxyPort, NetEngine.ProxyPort)
            Return If(p > 0, p, 9)
        End Get
    End Property

    Public Async Function StartAsync(newMode As NetMode, card As String, wireGuard As String, dataDir As String, detach As Boolean) As Task
        Await StopAsync().ConfigureAwait(False)
        Own = True : Mode = newMode
        If newMode = NetMode.Direct Then Return
        Dim r = Await NetEngine.LaunchAsync(newMode, card, wireGuard, dataDir, detach, ProxyPort, "engine-prowlarr").ConfigureAwait(False)
        ProxyPort = r.ProxyPort : ControlUrl = r.Url : _process = r.Program : _detached = detach
    End Function

    Public Async Function StopAsync() As Task
        Dim p = _process
        _process = Nothing
        If p Is Nothing Then Return
        If Not p.HasExited Then
            Await NetEngine.StopOldAsync(ControlUrl).ConfigureAwait(False)
            If Not p.WaitForExit(4000) Then p.Kill()
        End If
        p.Dispose()
    End Function

    Public Async Function StatusAsync() As Task(Of (Up As Boolean, Detail As String))
        If Not Running Then Return (False, "")
        Return Await NetEngine.StatusOf(ControlUrl).ConfigureAwait(False)
    End Function

    ''' <summary>The address and country that Prowlarr shows to the world.</summary>
    Public Function CheckAsync() As Task(Of String)
        If Not Own OrElse Mode = NetMode.Direct Then Return NetEngine.CheckAsync()
        If Not Running Then Throw New NetException("start", "")
        Return NetEngine.CheckOf(ControlUrl)
    End Function
End Module
