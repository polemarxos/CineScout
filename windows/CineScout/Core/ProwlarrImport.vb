Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Text.RegularExpressions
Imports System.Xml
Imports System.Xml.Linq
Imports Microsoft.Data.Sqlite

Public Class ImportException
    Inherits Exception
    ''' <summary>notbackup or start</summary>
    Public ReadOnly Property Code As String
    Public Sub New(code As String, Optional detail As String = "")
        MyBase.New(detail)
        Me.Code = code
    End Sub
End Class

''' <summary>Brings the settings of another Prowlarr, from its own backup file, into the portable one.</summary>
Partial Public Class PortableServer
    Private ReadOnly Property DbPath As String
        Get
            Return Path.Combine(DataDir, "prowlarr.db")
        End Get
    End Property

    ''' <summary>A backup kept here is used by itself when Prowlarr is installed for the first time.</summary>
    Public ReadOnly Property DefaultsPath As String
        Get
            Return Path.Combine(_tools, "prowlarr-defaults.zip")
        End Get
    End Property

    ''' <summary>
    ''' Address, port and sign-in rule stay those of the portable server; everything else comes from the backup, the API key only if takeKey.
    ''' If the server does not start with it, the old settings come back. Returns how many indexers and download clients there are.
    ''' </summary>
    Public Async Function ImportAsync(backup As String, proxyPort As Integer, proxyPassword As String, takeKey As Boolean, ct As CancellationToken) As Task(Of (Indexers As Integer, Clients As Integer))
        Directory.CreateDirectory(DataDir)
        Dim fresh = Path.Combine(DataDir, "import.db"), kept = Path.Combine(DataDir, "before-import.db")
        Dim oldKey = ApiKey, newKey = If(takeKey, BackupKey(backup), "")
        Dim count As (Indexers As Integer, Clients As Integer)
        Try
            Extract(backup, fresh)
            count = Await Task.Run(Function() Prepare(fresh, proxyPort, proxyPassword), ct).ConfigureAwait(False)
        Catch
            If File.Exists(fresh) Then File.Delete(fresh)
            Throw
        End Try
        Await StopAsync().ConfigureAwait(False)
        Await SwapAsync(fresh, kept, oldKey, newKey, ct).ConfigureAwait(False)
        If Not Path.GetFullPath(backup).Equals(Path.GetFullPath(DefaultsPath), StringComparison.OrdinalIgnoreCase) Then File.Copy(backup, DefaultsPath, True)
        Return count
    End Function

    ''' <summary>Starts the stopped server with another database. If it does not start with it, the old one comes back.</summary>
    Private Async Function SwapAsync(fresh As String, kept As String, oldKey As String, newKey As String, ct As CancellationToken) As Task
        Dim had = File.Exists(DbPath)
        ' What an earlier import kept must go completely: an old -wal next to a newer database would turn it back to an older state.
        For Each x In {"", "-wal", "-shm"}
            File.Delete(kept & x)
        Next
        If had Then Await MoveAsync(DbPath, kept).ConfigureAwait(False)
        For Each x In {"-wal", "-shm"}
            If File.Exists(DbPath & x) Then Await MoveAsync(DbPath & x, kept & x).ConfigureAwait(False)
        Next
        Await MoveAsync(fresh, DbPath).ConfigureAwait(False)
        If newKey <> "" Then SetKey(newKey)
        Dim problem As Exception = Nothing
        Try
            Await StartAsync(ct).ConfigureAwait(False)
        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is TimeoutException
            problem = ex
        End Try
        If problem Is Nothing Then Return
        If newKey <> "" Then SetKey(oldKey)
        For Each x In {"", "-wal", "-shm"}
            If File.Exists(DbPath & x) Then Await MoveAsync(DbPath & x, fresh & x).ConfigureAwait(False)
            If File.Exists(kept & x) Then Await MoveAsync(kept & x, DbPath & x).ConfigureAwait(False)
        Next
        For Each x In {"", "-wal", "-shm"}
            File.Delete(fresh & x)
        Next
        If had Then Await StartAsync(ct).ConfigureAwait(False)
        Throw New ImportException("start", problem.Message)
    End Function

    ''' <summary>
    ''' Saves the settings and the API key in the same kind of zip that Prowlarr makes. It works while the server runs.
    ''' </summary>
    Public Sub SaveBackup(target As String)
        Dim copy = Path.Combine(DataDir, "backup-copy.db"), half = target & ".part"
        Try
            File.Delete(copy)
            Using a As New SqliteConnection(Source(DbPath)), b As New SqliteConnection(Source(copy))
                a.Open() : b.Open()
                a.BackupDatabase(b)
                Run(b, "PRAGMA journal_mode = DELETE")
                DropOwnProxy(b)
            End Using
            File.Delete(half)
            Using z = ZipFile.Open(half, ZipArchiveMode.Create)
                z.CreateEntryFromFile(copy, "prowlarr.db")
                z.CreateEntryFromFile(ConfigPath, "config.xml")
            End Using
            File.Move(half, target, True)
        Finally
            File.Delete(copy)
            If File.Exists(half) Then File.Delete(half)
        End Try
    End Sub

    ''' <summary>The API key inside a backup, or "" if there is none that Prowlarr accepts.</summary>
    Public Shared Function BackupKey(backup As String) As String
        Try
            Using z = ZipFile.OpenRead(backup)
                Dim e = z.Entries.FirstOrDefault(Function(x) x.Name.Equals("config.xml", StringComparison.OrdinalIgnoreCase))
                If e Is Nothing OrElse e.Length > 1_000_000 Then Return ""
                Using s = e.Open()
                    Dim k = If(XDocument.Load(s).Root.Element("ApiKey")?.Value, "").Trim()
                    Return If(Regex.IsMatch(k, "^[A-Za-z0-9]{20,128}$"), k, "")
                End Using
            End Using
        Catch ex As Exception When TypeOf ex Is InvalidDataException OrElse TypeOf ex Is XmlException
            Return ""
        End Try
    End Function

    Private Sub SetKey(key As String)
        Dim x = XDocument.Load(ConfigPath)
        x.Root.SetElementValue("ApiKey", key)
        x.Save(ConfigPath)
    End Sub

    Private Shared Function Source(db As String) As String
        Return New SqliteConnectionStringBuilder With {.DataSource = db, .Pooling = False}.ToString()
    End Function

    ' The proxy that CineScout sets for a chosen network exists only while it runs on this computer.
    Private Shared Sub DropOwnProxy(c As SqliteConnection)
        Run(c, "UPDATE ""Config"" SET ""Value"" = 'False' WHERE lower(""Key"") = 'proxyenabled' AND EXISTS (SELECT 1 FROM ""Config"" WHERE lower(""Key"") = 'proxyusername' AND ""Value"" = 'cinescout') AND EXISTS (SELECT 1 FROM ""Config"" WHERE lower(""Key"") = 'proxyhostname' AND ""Value"" = '127.0.0.1')")
    End Sub

    ' Prowlarr can hold its files for a moment after it has answered that it stopped.
    Private Shared Async Function MoveAsync(source As String, target As String) As Task
        For i = 1 To 40
            Try
                File.Move(source, target, True)
                Return
            Catch ex As Exception When i < 40 AndAlso (TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException)
            End Try
            Await Task.Delay(250).ConfigureAwait(False)
        Next
    End Function

    Private Shared Sub Extract(backup As String, target As String)
        Try
            Using z = ZipFile.OpenRead(backup)
                Dim e = z.Entries.FirstOrDefault(Function(x) x.Name.Equals("prowlarr.db", StringComparison.OrdinalIgnoreCase))
                If e Is Nothing OrElse e.Length > 2_000_000_000L Then Throw New ImportException("notbackup")
                e.ExtractToFile(target, True)
            End Using
        Catch ex As InvalidDataException
            Throw New ImportException("notbackup")
        End Try
    End Sub

    Private Shared Function Prepare(db As String, proxyPort As Integer, proxyPassword As String) As (Integer, Integer)
        Try
            Using c As New SqliteConnection(Source(db))
                c.Open()
                Dim n = CInt(CLng(Run(c, "SELECT COUNT(*) FROM ""Indexers""")))
                Dim d = CInt(CLng(Run(c, "SELECT COUNT(*) FROM ""DownloadClients""")))
                ' Two servers must not both write to the same Sonarr or Radarr.
                Run(c, "UPDATE ""Applications"" SET ""SyncLevel"" = 0")
                DropOwnProxy(c)
                If proxyPort > 0 Then
                    ' Set before the first start, so that not even one request leaves outside the chosen network.
                    For Each kv In New Dictionary(Of String, String) From {{"proxyenabled", "True"}, {"proxytype", "Http"}, {"proxyhostname", "127.0.0.1"}, {"proxyport", proxyPort.ToString(Globalization.CultureInfo.InvariantCulture)},
                                                                            {"proxyusername", "cinescout"}, {"proxypassword", proxyPassword}, {"proxybypassfilter", ""}, {"proxybypasslocaladdresses", "True"}}
                        Run(c, "DELETE FROM ""Config"" WHERE lower(""Key"") = $0", kv.Key)
                        Run(c, "INSERT INTO ""Config"" (""Key"", ""Value"") VALUES ($0, $1)", kv.Key, kv.Value)
                    Next
                End If
                Run(c, "PRAGMA wal_checkpoint(TRUNCATE)")
                Return (n, d)
            End Using
        Catch ex As SqliteException
            Throw New ImportException("notbackup", ex.Message)
        End Try
    End Function

    Private Shared Function Run(c As SqliteConnection, sql As String, ParamArray values As String()) As Object
        Using q = c.CreateCommand()
            q.CommandText = sql
            For i = 0 To values.Length - 1
                q.Parameters.AddWithValue("$" & i, values(i))
            Next
            Return q.ExecuteScalar()
        End Using
    End Function
End Class
