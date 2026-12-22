Imports System.Diagnostics
Imports System.IO
Imports System.IO.Compression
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
Imports System.Xml.Linq

''' <summary>
''' A portable Prowlarr: program and data live in the "tools" folder next to the app.
''' No Windows service and no administrator rights; copy the folder and it moves with you.
''' </summary>
Partial Public Class PortableServer
    Public ReadOnly Property ProgramDir As String
    Public ReadOnly Property DataDir As String
    Private ReadOnly _tools As String

    Public Sub New(toolsDir As String)
        _tools = toolsDir
        ProgramDir = Path.Combine(toolsDir, "Prowlarr")
        DataDir = Path.Combine(toolsDir, "Prowlarr-data")
    End Sub

    Public Shared ReadOnly Property ExeName As String
        Get
            Return If(OperatingSystem.IsWindows(), "Prowlarr.Console.exe", "Prowlarr")
        End Get
    End Property

    Public ReadOnly Property ExePath As String
        Get
            Return Path.Combine(ProgramDir, ExeName)
        End Get
    End Property

    Public ReadOnly Property IsInstalled As Boolean
        Get
            Return File.Exists(ExePath)
        End Get
    End Property

    Private ReadOnly Property ConfigPath As String
        Get
            Return Path.Combine(DataDir, "config.xml")
        End Get
    End Property

    Private Function ReadConfig(name As String, fallback As String) As String
        For i = 1 To 5
            Try
                If Not File.Exists(ConfigPath) Then Return fallback
                Dim v = XDocument.Load(ConfigPath).Root.Element(name)?.Value
                Return If(String.IsNullOrWhiteSpace(v), fallback, v)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is System.Xml.XmlException
                Thread.Sleep(80)
            End Try
        Next
        Return fallback
    End Function

    Public ReadOnly Property ApiKey As String
        Get
            Return ReadConfig("ApiKey", "")
        End Get
    End Property

    Public ReadOnly Property Port As Integer
        Get
            Return Integer.Parse(ReadConfig("Port", "9696"))
        End Get
    End Property

    Public ReadOnly Property LanAllowed As Boolean
        Get
            Return ReadConfig("BindAddress", "*") = "*"
        End Get
    End Property

    Public ReadOnly Property LocalUrl As String
        Get
            Return "http://127.0.0.1:" & Port & BasePath()
        End Get
    End Property

    Public Function LanUrl() As String
        Dim ip = LanAddress()
        Return If(ip = "", "", "http://" & ip & ":" & Port & BasePath())
    End Function

    Private Function BasePath() As String
        Dim b = ReadConfig("UrlBase", "").Trim("/"c)
        Return If(b = "", "", "/" & b)
    End Function

    ''' <summary>The address of this computer in the home network (the card that has a gateway).</summary>
    Public Shared Function LanAddress() As String
        For Each n In NetworkInterface.GetAllNetworkInterfaces().
            Where(Function(x) x.OperationalStatus = OperationalStatus.Up AndAlso
                (x.NetworkInterfaceType = NetworkInterfaceType.Ethernet OrElse x.NetworkInterfaceType = NetworkInterfaceType.Wireless80211 OrElse x.NetworkInterfaceType = NetworkInterfaceType.GigabitEthernet))
            Dim p = n.GetIPProperties()
            If Not p.GatewayAddresses.Any(Function(g) g.Address.AddressFamily = AddressFamily.InterNetwork AndAlso Not g.Address.Equals(IPAddress.Any)) Then Continue For
            Dim a = p.UnicastAddresses.FirstOrDefault(Function(u) u.Address.AddressFamily = AddressFamily.InterNetwork)
            If a IsNot Nothing Then Return a.Address.ToString()
        Next
        Return ""
    End Function

    ''' <summary>Downloads the newest stable Prowlarr, checks its SHA-256 and unpacks it. Data is never touched.</summary>
    Public Async Function InstallAsync(progress As IProgress(Of Double), ct As CancellationToken) As Task(Of String)
        Directory.CreateDirectory(_tools)
        Dim os = If(OperatingSystem.IsWindows(), "windows", "linux")
        Using http As New HttpClient(NetEngine.Handler()) With {.Timeout = TimeSpan.FromMinutes(30)}
            Dim feed = JsonNode.Parse(Await http.GetStringAsync($"https://prowlarr.servarr.com/v1/update/master/changes?os={os}&arch=x64&runtime=netcore", ct).ConfigureAwait(False)).AsArray()
            Dim latest = feed.First()
            Dim url = latest("url").ToString(), hash = latest("hash").ToString(), version = latest("version").ToString()
            If Not url.StartsWith("https://github.com/Prowlarr/Prowlarr/releases/", StringComparison.Ordinal) Then Throw New InvalidDataException("Unexpected download address")
            Dim part = Path.Combine(_tools, "prowlarr-download.part")
            Dim fresh = Path.Combine(_tools, "Prowlarr.new")
            Try
                Using resp = Await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(False)
                    resp.EnsureSuccessStatusCode()
                    Dim total = If(resp.Content.Headers.ContentLength, 0L)
                    Using src = Await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(False), dst = File.Create(part)
                        Dim buf(131071) As Byte, done = 0L
                        Do
                            Dim n = Await src.ReadAsync(buf.AsMemory(), ct).ConfigureAwait(False)
                            If n = 0 Then Exit Do
                            Await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(False)
                            done += n
                            If total > 0 Then progress?.Report(done / total)
                        Loop
                    End Using
                End Using
                Using f = File.OpenRead(part)
                    Dim got = Convert.ToHexString(Await SHA256.HashDataAsync(f, ct).ConfigureAwait(False))
                    If Not got.Equals(hash, StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException("SHA-256 mismatch")
                End Using
                If Directory.Exists(fresh) Then Directory.Delete(fresh, True)
                Directory.CreateDirectory(fresh)
                If os = "windows" Then
                    Await Task.Run(Sub() ZipFile.ExtractToDirectory(part, fresh), ct).ConfigureAwait(False)
                Else
                    Using f = File.OpenRead(part), gz As New GZipStream(f, CompressionMode.Decompress)
                        System.Formats.Tar.TarFile.ExtractToDirectory(gz, fresh, True)
                    End Using
                End If
                Dim inner = Directory.GetFiles(fresh, ExeName, SearchOption.AllDirectories).FirstOrDefault()
                If inner Is Nothing Then Throw New InvalidDataException(ExeName & " is missing from the download")
                Dim old = ProgramDir & ".old"
                If Directory.Exists(old) Then Directory.Delete(old, True)
                If Directory.Exists(ProgramDir) Then Directory.Move(ProgramDir, old)
                Directory.Move(Path.GetDirectoryName(inner), ProgramDir)
                If Directory.Exists(old) Then Directory.Delete(old, True)
            Finally
                If File.Exists(part) Then File.Delete(part)
                If Directory.Exists(fresh) Then Directory.Delete(fresh, True)
            End Try
            If Not File.Exists(ConfigPath) Then WriteFirstConfig(FreePort(9696))
            WriteStarter()
            Return version
        End Using
    End Function

    ''' <summary>The user pressed Stop, so the app does not start it again by itself.</summary>
    Public Property UserStopped As Boolean

    Public Shared Function FreePort(first As Integer) As Integer
        For p = first To first + 50
            Try
                Dim l As New TcpListener(IPAddress.Any, p)
                l.Start() : l.Stop()
                Return p
            Catch ex As SocketException
            End Try
        Next
        Return first
    End Function

    ''' <summary>Starts closed: only this computer, sign-in required, random API key.</summary>
    Public Sub WriteFirstConfig(port As Integer)
        Directory.CreateDirectory(DataDir)
        Dim x As New XDocument(New XElement("Config",
            New XElement("BindAddress", "127.0.0.1"), New XElement("Port", port), New XElement("EnableSsl", "False"),
            New XElement("LaunchBrowser", "False"), New XElement("ApiKey", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()),
            New XElement("AuthenticationMethod", "Forms"), New XElement("AuthenticationRequired", "Enabled"),
            New XElement("Branch", "master"), New XElement("LogLevel", "info"), New XElement("AnalyticsEnabled", "False"),
            New XElement("UrlBase", ""), New XElement("InstanceName", "Prowlarr")))
        x.Save(ConfigPath)
    End Sub

    ''' <summary>Only while Prowlarr is stopped, otherwise it writes its own file over it.</summary>
    Public Sub SetLan(allow As Boolean)
        Dim x = XDocument.Load(ConfigPath)
        x.Root.SetElementValue("BindAddress", If(allow, "*", "127.0.0.1"))
        x.Save(ConfigPath)
    End Sub

    ''' <summary>A small file to start the server by double click, without the app.</summary>
    Private Sub WriteStarter()
        File.WriteAllText(Path.Combine(_tools, "Start-Prowlarr.cmd"),
            "@echo off" & vbCrLf & "start """" ""%~dp0Prowlarr\Prowlarr.exe"" ""-data=%~dp0Prowlarr-data""" & vbCrLf, New UTF8Encoding(False))
    End Sub

    Public Async Function IsRunningAsync() As Task(Of Boolean)
        If ApiKey = "" Then Return False
        Using c As New ProwlarrClient(LocalUrl, ApiKey), cts As New CancellationTokenSource(2500)
            Try
                Await c.VersionAsync(cts.Token).ConfigureAwait(False)
                Return True
            Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is ProwlarrException
                Return False
            End Try
        End Using
    End Function

    Public Async Function StartAsync(ct As CancellationToken) As Task
        If Await IsRunningAsync().ConfigureAwait(False) Then Return
        Dim psi As New ProcessStartInfo(ExePath) With {.UseShellExecute = False, .CreateNoWindow = True, .WorkingDirectory = ProgramDir}
        psi.ArgumentList.Add("-nobrowser")
        psi.ArgumentList.Add("-data=" & DataDir)
        Dim p = Process.Start(psi)
        Dim clock = Stopwatch.StartNew()
        Do While clock.Elapsed.TotalSeconds < 120
            Await Task.Delay(500, ct).ConfigureAwait(False)
            If Await IsRunningAsync().ConfigureAwait(False) Then Return
            If p.HasExited Then Throw New InvalidOperationException("Prowlarr stopped (exit code " & p.ExitCode & "). See " & Path.Combine(DataDir, "logs"))
        Loop
        ' On Windows a Prowlarr that failed to start stays open and keeps its files locked. Only the one started here is closed.
        Try
            p.Kill(True) : p.WaitForExit(10000)
        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ComponentModel.Win32Exception OrElse TypeOf ex Is AggregateException
        End Try
        Throw New TimeoutException("Prowlarr did not answer within two minutes")
    End Function

    Public Async Function StopAsync() As Task
        If Not Await IsRunningAsync().ConfigureAwait(False) Then Return
        Using c As New ProwlarrClient(LocalUrl, ApiKey), cts As New CancellationTokenSource(10000)
            Await c.ShutdownAsync(cts.Token).ConfigureAwait(False)
        End Using
        For i = 1 To 40
            Await Task.Delay(250).ConfigureAwait(False)
            If Not Await IsRunningAsync().ConfigureAwait(False) Then Exit For
        Next
        Await Task.Delay(1200).ConfigureAwait(False)
    End Function

    Public Shared Function NewPassword() As String
        Return RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 12)
    End Function
End Class

''' <summary>The code in the QR picture: cinescout://pair?u=address&amp;k=key</summary>
Public Module Pairing
    Public Function Create(url As String, key As String, Optional sync As String = "", Optional syncKey As String = "") As String
        Return "cinescout://pair?" & String.Join("&", {("u", url), ("k", If(url = "", "", key)), ("s", sync), ("sk", If(sync = "", "", syncKey))}.Where(Function(x) x.Item2 <> "").Select(Function(x) x.Item1 & "=" & Uri.EscapeDataString(x.Item2)))
    End Function
End Module
