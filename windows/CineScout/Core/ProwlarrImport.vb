Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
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
    ''' Address, port, API key and sign-in rule stay those of the portable server; everything else comes from the backup.
    ''' If the server does not start with it, the old settings come back. Returns how many indexers and download clients there are.
    ''' </summary>
    Public Async Function ImportAsync(backup As String, proxyPort As Integer, proxyPassword As String, ct As CancellationToken) As Task(Of (Indexers As Integer, Clients As Integer))
        Directory.CreateDirectory(DataDir)
        Dim fresh = Path.Combine(DataDir, "import.db"), kept = Path.Combine(DataDir, "before-import.db")
        Dim count As (Indexers As Integer, Clients As Integer)
        Try
            Extract(backup, fresh)
            count = Await Task.Run(Function() Prepare(fresh, proxyPort, proxyPassword), ct).ConfigureAwait(False)
        Catch
            If File.Exists(fresh) Then File.Delete(fresh)
            Throw
        End Try
        Await StopAsync().ConfigureAwait(False)
        Dim had = File.Exists(DbPath)
        If had Then Await MoveAsync(DbPath, kept).ConfigureAwait(False)
        For Each x In {"-wal", "-shm"}
            If File.Exists(DbPath & x) Then Await MoveAsync(DbPath & x, kept & x).ConfigureAwait(False)
        Next
        Await MoveAsync(fresh, DbPath).ConfigureAwait(False)
        Dim problem As Exception = Nothing
        Try
            Await StartAsync(ct).ConfigureAwait(False)
        Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is TimeoutException
            problem = ex
        End Try
        If problem Is Nothing Then
            If Not Path.GetFullPath(backup).Equals(Path.GetFullPath(DefaultsPath), StringComparison.OrdinalIgnoreCase) Then File.Copy(backup, DefaultsPath, True)
            Return count
        End If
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
            Using c As New SqliteConnection(New SqliteConnectionStringBuilder With {.DataSource = db, .Pooling = False}.ToString())
                c.Open()
                Dim n = CInt(CLng(Run(c, "SELECT COUNT(*) FROM ""Indexers""")))
                Dim d = CInt(CLng(Run(c, "SELECT COUNT(*) FROM ""DownloadClients""")))
                ' Two servers must not both write to the same Sonarr or Radarr.
                Run(c, "UPDATE ""Applications"" SET ""SyncLevel"" = 0")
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
