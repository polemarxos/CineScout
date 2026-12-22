Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Net.Sockets
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks
Imports MonoTorrent
Imports MonoTorrent.Client

Public Class StreamException
    Inherits Exception
    ''' <summary>novideo, space or old</summary>
    Public ReadOnly Property Reason As String
    Public Sub New(reason As String)
        MyBase.New(reason)
        Me.Reason = reason
    End Sub
End Class

Public Module VideoFiles
    Private ReadOnly Ext As String() = {".mkv", ".mp4", ".avi", ".m4v", ".mov", ".ts", ".m2ts", ".webm", ".wmv", ".mpg", ".mpeg", ".flv", ".ogv"}

    ''' <summary>The file to play: the asked episode, otherwise the biggest video. -1 when there is none.</summary>
    Public Function Pick(files As IReadOnlyList(Of (Path As String, Length As Long)), season As Integer, episode As Integer) As Integer
        Dim vids = Enumerable.Range(0, files.Count).Where(Function(i) Ext.Contains(Path.GetExtension(files(i).Path).ToLowerInvariant())).OrderByDescending(Function(i) files(i).Length).ToList()
        If vids.Count = 0 Then Return -1
        If vids.Count > 1 AndAlso episode > 0 Then
            Dim re As New Regex($"(?:^|[^a-z0-9])(?:s0*{season}\W?e0*{episode}|0*{season}x0*{episode})(?!\d)", RegexOptions.IgnoreCase)
            For Each i In vids
                If re.IsMatch(Path.GetFileName(files(i).Path)) Then Return i
            Next
            re = New Regex($"(?:^|[^a-z0-9])(?:e|ep|episode)?[ ._-]*0*{episode}(?!\d)", RegexOptions.IgnoreCase)
            Dim inSeason = vids.Where(Function(i) re.IsMatch(Path.GetFileNameWithoutExtension(files(i).Path))).ToList()
            If inSeason.Count = 1 Then Return inSeason(0)
            Return -1
        End If
        Return vids(0)
    End Function
End Module

''' <summary>Downloads a torrent in playing order and serves the video to the player on 127.0.0.1.</summary>
Public Class StreamSession

    Private _engine As ClientEngine
    Private _manager As TorrentManager
    Private _file As ITorrentManagerFile
    Private _stream As Stream
    Private _server As TcpListener
    Private ReadOnly _dir As String
    Private ReadOnly _gate As New SemaphoreSlim(1, 1)
    Private ReadOnly _stop As New CancellationTokenSource()
    Private _current As CancellationTokenSource
    Private ReadOnly _secret As String = Guid.NewGuid().ToString("N")

    Public Property Url As String = ""
    Public Property FileName As String = ""

    Public Sub New(folder As String)
        _dir = Path.Combine(folder, Guid.NewGuid().ToString("N"))
    End Sub

    Public ReadOnly Property Manager As TorrentManager
        Get
            Return _manager
        End Get
    End Property

    Public ReadOnly Property Speed As Long
        Get
            Return If(_manager Is Nothing, 0, _manager.Monitor.DownloadRate)
        End Get
    End Property

    Public ReadOnly Property PeerCount As Integer
        Get
            Return If(_manager Is Nothing, 0, _manager.OpenConnections)
        End Get
    End Property

    Public ReadOnly Property Percent As Double
        Get
            Return If(_file Is Nothing OrElse _file.BitField.Length = 0, 0, _file.BitField.PercentComplete)
        End Get
    End Property

    Public Async Function PrepareAsync(target As DownloadTarget) As Task
        Directory.CreateDirectory(_dir)
        Dim es As New EngineSettingsBuilder With {
            .CacheDirectory = Path.Combine(_dir, "cache"), .AllowPortForwarding = True, .AllowLocalPeerDiscovery = False,
            .MaximumConnections = 120, .MaximumUploadRate = 512 * 1024, .UsePartialFiles = False, .DiskCacheBytes = 32 * 1024 * 1024}
        es.ListenEndPoints.Clear() : es.ListenEndPoints("ipv4") = New IPEndPoint(IPAddress.Any, 0)
        es.DhtEndPoint = New IPEndPoint(IPAddress.Any, 0)
        _engine = New ClientEngine(es.ToSettings())
        Dim data = Path.Combine(_dir, "data")
        If target.Magnet <> "" Then
            _manager = Await _engine.AddStreamingAsync(MagnetLink.Parse(target.Magnet), data).ConfigureAwait(False)
        Else
            _manager = Await _engine.AddStreamingAsync(Torrent.Load(target.Data), data).ConfigureAwait(False)
        End If
        Await _manager.StartAsync().ConfigureAwait(False)
    End Function

    ''' <summary>Waits for the file list, picks the video, fills the first part and returns the address to play.</summary>
    Public Async Function OpenAsync(season As Integer, episode As Integer, ct As CancellationToken) As Task(Of String)
        If Not _manager.HasMetadata Then Await _manager.WaitForMetadataAsync(ct).ConfigureAwait(False)
        Dim i = VideoFiles.Pick(_manager.Files.Select(Function(f) (f.Path, f.Length)).ToList(), season, episode)
        If i < 0 Then Throw New StreamException("novideo")
        _file = _manager.Files(i)
        FileName = Path.GetFileName(_file.Path)
        Dim root = Path.GetPathRoot(Path.GetFullPath(_dir))
        If OperatingSystem.IsWindows() AndAlso root.Length >= 2 AndAlso root(1) = ":"c AndAlso New DriveInfo(root).AvailableFreeSpace < _file.Length + 200_000_000L Then Throw New StreamException("space")
        For Each f In _manager.Files
            If f IsNot _file Then Await _manager.SetFilePriorityAsync(f, Priority.DoNotDownload).ConfigureAwait(False)
        Next
        _stream = Await _manager.StreamProvider.CreateStreamAsync(_file, True, ct).ConfigureAwait(False)
        _server = New TcpListener(IPAddress.Loopback, 0)
        _server.Start()
        Url = $"http://127.0.0.1:{CType(_server.LocalEndpoint, IPEndPoint).Port}/{_secret}/video{Path.GetExtension(FileName).ToLowerInvariant()}"
        Dim ignored = Task.Run(AddressOf AcceptLoop)
        Return Url
    End Function

    Private Async Function AcceptLoop() As Task
        Try
            Do
                Dim c = Await _server.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(False)
                Dim ignored = Task.Run(Function() Serve(c))
            Loop
        Catch ex As Exception When TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is SocketException OrElse TypeOf ex Is ObjectDisposedException
        End Try
    End Function

    Private Async Function Serve(c As TcpClient) As Task
        Using c
            Try
                Dim net = c.GetStream()
                Dim head = Await ReadHead(net).ConfigureAwait(False)
                Dim first = head.Split(vbLf)(0).Trim().Split(" "c)
                If first.Length < 2 OrElse Not first(1).StartsWith("/" & _secret & "/", StringComparison.Ordinal) Then
                    Await net.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found" & vbCrLf & "Content-Length: 0" & vbCrLf & "Connection: close" & vbCrLf & vbCrLf)).ConfigureAwait(False)
                    Return
                End If
                Dim total = _file.Length, from = 0L, last = total - 1
                Dim m = Regex.Match(head, "^Range:\s*bytes=(\d*)-(\d*)", RegexOptions.IgnoreCase Or RegexOptions.Multiline)
                If m.Success Then
                    If m.Groups(1).Value <> "" Then
                        from = Long.Parse(m.Groups(1).Value)
                        If m.Groups(2).Value <> "" Then last = Math.Min(last, Long.Parse(m.Groups(2).Value))
                    ElseIf m.Groups(2).Value <> "" Then
                        from = Math.Max(0, total - Long.Parse(m.Groups(2).Value))
                    End If
                End If
                Dim bad = from > last
                Dim reply = If(bad, "416 Range Not Satisfiable", If(m.Success, "206 Partial Content", "200 OK"))
                Await net.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {reply}{vbCrLf}Content-Type: application/octet-stream{vbCrLf}Accept-Ranges: bytes{vbCrLf}Content-Length: {If(bad, 0, last - from + 1)}{vbCrLf}" &
                    If(bad, $"Content-Range: bytes */{total}{vbCrLf}", If(m.Success, $"Content-Range: bytes {from}-{last}/{total}{vbCrLf}", "")) & "Connection: close" & vbCrLf & vbCrLf)).ConfigureAwait(False)
                If Not bad AndAlso first(0) <> "HEAD" Then Await Pump(net, from, last).ConfigureAwait(False)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is SocketException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is ObjectDisposedException OrElse TypeOf ex Is FormatException OrElse TypeOf ex Is OverflowException
            End Try
        End Using
    End Function

    Private Shared Async Function ReadHead(net As NetworkStream) As Task(Of String)
        Dim sb As New StringBuilder(), b(4095) As Byte
        Using t As New CancellationTokenSource(10000)
            While Not sb.ToString().Contains(vbCrLf & vbCrLf) AndAlso sb.Length < 32768
                Dim n = Await net.ReadAsync(b.AsMemory(), t.Token).ConfigureAwait(False)
                If n = 0 Then Exit While
                sb.Append(Encoding.ASCII.GetString(b, 0, n))
            End While
        End Using
        Return sb.ToString()
    End Function

    ''' <summary>The newest request wins: when the player jumps, the read that waits for the old place is dropped.</summary>
    Private Async Function Pump(net As NetworkStream, from As Long, last As Long) As Task
        Dim mine = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token)
        Interlocked.Exchange(_current, mine)?.Cancel()
        Dim buf(65535) As Byte, pos = from
        While pos <= last
            Dim n As Integer
            Await _gate.WaitAsync(mine.Token).ConfigureAwait(False)
            Try
                If _stream.Position <> pos Then _stream.Seek(pos, SeekOrigin.Begin)
                n = Await _stream.ReadAsync(buf.AsMemory(0, CInt(Math.Min(buf.Length, last - pos + 1))), mine.Token).ConfigureAwait(False)
            Finally
                _gate.Release()
            End Try
            If n = 0 Then Exit While
            Await net.WriteAsync(buf.AsMemory(0, n), mine.Token).ConfigureAwait(False)
            pos += n
        End While
    End Function

    ''' <summary>Stops everything and removes what was downloaded for watching.</summary>
    Public Async Function CloseAsync() As Task
        _stop.Cancel()
        _server?.Stop()
        If _engine IsNot Nothing Then
            Try
                _stream?.Dispose()
                Await _engine.StopAllAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(False)
            Catch ex As Exception
            End Try
            _engine.Dispose()
        End If
        DeleteFolder(_dir)
    End Function

    Private Shared Sub DeleteFolder(d As String)
        For i = 1 To 10
            Try
                If Directory.Exists(d) Then Directory.Delete(d, True)
                Return
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                Thread.Sleep(200)
            End Try
        Next
    End Sub

    ''' <summary>Leftovers of a run that ended badly.</summary>
    Public Shared Sub CleanUp(folder As String)
        If Directory.Exists(folder) Then DeleteFolder(folder)
    End Sub
End Class
