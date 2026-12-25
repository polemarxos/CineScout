Imports System.Collections.Generic
Imports System.ComponentModel
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>New versions of the portable Prowlarr. Only this one is ever stopped, never another Prowlarr of the computer.</summary>
Partial Public Class PortableServer
    Private ReadOnly _gate As New SemaphoreSlim(1, 1)
    Private _ready As String = ""
    Private _applying As Integer

    ''' <summary>True while the files change places: nobody else may start or stop Prowlarr then.</summary>
    Public ReadOnly Property Applying As Boolean
        Get
            Return Volatile.Read(_applying) > 0
        End Get
    End Property

    Friend ReadOnly Property FreshDir As String
        Get
            Return Path.Combine(_tools, "Prowlarr.new")
        End Get
    End Property

    Private ReadOnly Property OldDir As String
        Get
            Return ProgramDir & ".old"
        End Get
    End Property

    ''' <summary>The computer went off while the files changed places: the old program goes back.</summary>
    Private Sub Recover()
        If IsInstalled OrElse Not File.Exists(Path.Combine(OldDir, ExeName)) Then Return
        Try
            If Directory.Exists(ProgramDir) Then Directory.Delete(ProgramDir, True)
            Directory.Move(OldDir, ProgramDir)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            DebugLog.Write("prowlarr", "the old program could not go back: " & ex.Message)
        End Try
    End Sub

    Private Shared Async Function LatestAsync(http As HttpClient, ct As CancellationToken) As Task(Of (Version As String, Url As String, Hash As String))
        Dim os = If(OperatingSystem.IsWindows(), "windows", "linux")
        Dim feed = JsonNode.Parse(Await http.GetStringAsync($"https://prowlarr.servarr.com/v1/update/master/changes?os={os}&arch=x64&runtime=netcore", ct).ConfigureAwait(False)).AsArray()
        Dim n = feed.First()
        Dim url = n("url").ToString()
        If Not url.StartsWith("https://github.com/Prowlarr/Prowlarr/releases/", StringComparison.Ordinal) Then Throw New InvalidDataException("Unexpected download address")
        Return (n("version").ToString(), url, n("hash").ToString())
    End Function

    ''' <summary>The newest stable version when it is newer than the running one, otherwise "".</summary>
    Public Async Function NewerAsync(ct As CancellationToken) As Task(Of String)
        Dim have As String
        Using c As New ProwlarrClient(LocalUrl, ApiKey)
            have = Await c.VersionAsync(ct).ConfigureAwait(False)
        End Using
        Using http As New HttpClient(NetEngine.Handler()) With {.Timeout = TimeSpan.FromSeconds(60)}
            Dim latest = Await LatestAsync(http, ct).ConfigureAwait(False)
            Return If(IsNewer(latest.Version, have), latest.Version, "")
        End Using
    End Function

    Public Shared Function IsNewer(found As String, have As String) As Boolean
        Dim a As Version = Nothing, b As Version = Nothing
        Return Version.TryParse(found, a) AndAlso Version.TryParse(have, b) AndAlso a > b
    End Function

    ''' <summary>Downloads the newest version and unpacks it next to the old one, which works on. Returns the version.</summary>
    Public Async Function PrepareAsync(progress As IProgress(Of Double), ct As CancellationToken) As Task(Of String)
        Await _gate.WaitAsync(ct).ConfigureAwait(False)
        Dim part = Path.Combine(_tools, "prowlarr-download.part"), unpacked = Path.Combine(_tools, "Prowlarr.unpack")
        Try
            Directory.CreateDirectory(_tools)
            Using http As New HttpClient(NetEngine.Handler()) With {.Timeout = TimeSpan.FromMinutes(30)}
                Dim latest = Await LatestAsync(http, ct).ConfigureAwait(False)
                If _ready = latest.Version AndAlso File.Exists(Path.Combine(FreshDir, ExeName)) Then Return _ready
                _ready = ""
                Using resp = Await http.GetAsync(latest.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(False)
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
                    If Not got.Equals(latest.Hash, StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException("SHA-256 mismatch")
                End Using
                For Each d In {unpacked, FreshDir}
                    If Directory.Exists(d) Then Directory.Delete(d, True)
                Next
                Directory.CreateDirectory(unpacked)
                If OperatingSystem.IsWindows() Then
                    Await Task.Run(Sub() ZipFile.ExtractToDirectory(part, unpacked), ct).ConfigureAwait(False)
                Else
                    Using f = File.OpenRead(part), gz As New GZipStream(f, CompressionMode.Decompress)
                        System.Formats.Tar.TarFile.ExtractToDirectory(gz, unpacked, True)
                    End Using
                End If
                Dim inner = Directory.GetFiles(unpacked, ExeName, SearchOption.AllDirectories).FirstOrDefault()
                If inner Is Nothing Then Throw New InvalidDataException(ExeName & " is missing from the download")
                Await MoveFolderAsync(Path.GetDirectoryName(inner), FreshDir).ConfigureAwait(False)
                _ready = latest.Version
                Return _ready
            End Using
        Finally
            Try
                File.Delete(part)
                If Directory.Exists(unpacked) Then Directory.Delete(unpacked, True)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            End Try
            _gate.Release()
        End Try
    End Function

    ''' <summary>
    ''' The prepared version takes the place of the old one and starts. If it does not start, the old one comes back with its database, and an error tells why.
    ''' It is not to be broken off: whoever closes the app waits for Applying to end.
    ''' </summary>
    Public Async Function ApplyAsync() As Task
        Interlocked.Increment(_applying)
        Try
            Await _gate.WaitAsync().ConfigureAwait(False)
            Try
                Await ExchangeAsync().ConfigureAwait(False)
            Finally
                _ready = ""
                _gate.Release()
            End Try
        Finally
            Interlocked.Decrement(_applying)
        End Try
    End Function

    Private Async Function ExchangeAsync() As Task
        If Not File.Exists(Path.Combine(FreshDir, ExeName)) Then Throw New InvalidOperationException("No new Prowlarr is prepared")
        Await StopAsync().ConfigureAwait(False)
        If Await ListensAsync().ConfigureAwait(False) Then Throw New InvalidOperationException("The old Prowlarr did not stop")
        Dim kept = Path.Combine(DataDir, "before-update.db"), problem As Exception = Nothing, away = False
        Try
            CopyDb(DbPath, kept)
            If Directory.Exists(OldDir) Then Directory.Delete(OldDir, True)
            Await MoveFolderAsync(ProgramDir, OldDir).ConfigureAwait(False)
            away = True
            Await MoveFolderAsync(FreshDir, ProgramDir).ConfigureAwait(False)
            Await StartAsync(CancellationToken.None).ConfigureAwait(False)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is TimeoutException OrElse TypeOf ex Is Win32Exception
            problem = ex
        End Try
        If problem IsNot Nothing Then
            If away Then
                If Directory.Exists(ProgramDir) Then Await MoveFolderAsync(ProgramDir, FreshDir).ConfigureAwait(False)
                Await MoveFolderAsync(OldDir, ProgramDir).ConfigureAwait(False)
                ' A newer Prowlarr may have changed the database in a way that the old one does not know.
                If File.Exists(kept) Then CopyDb(kept, DbPath)
            End If
            Await StartAsync(CancellationToken.None).ConfigureAwait(False)
        End If
        Try
            For Each x In {"", "-wal", "-shm"}
                File.Delete(kept & x)
            Next
            For Each d In {OldDir, FreshDir}
                If Directory.Exists(d) Then Directory.Delete(d, True)
            Next
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            DebugLog.Write("prowlarr", "left over from the update: " & ex.Message) ' the next update removes it
        End Try
        If problem IsNot Nothing Then Throw New InvalidOperationException(problem.Message, problem)
    End Function

    ' An old -wal next to a newer database would turn it back to an older state, so what is not there is removed on the other side too.
    Private Shared Sub CopyDb(source As String, target As String)
        For Each x In {"", "-wal", "-shm"}
            If File.Exists(source & x) Then File.Copy(source & x, target & x, True) Else File.Delete(target & x)
        Next
    End Sub

    ''' <summary>Windows keeps files of a program that has just ended, or that a virus scanner looks at, for a moment longer.</summary>
    Private Shared Async Function MoveFolderAsync(source As String, target As String) As Task
        For i = 1 To 40
            Try
                If Directory.Exists(target) Then Directory.Delete(target, True)
                Directory.Move(source, target)
                Return
            Catch ex As Exception When i < 40 AndAlso (TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException)
            End Try
            Await Task.Delay(500).ConfigureAwait(False)
        Next
    End Function
End Class
