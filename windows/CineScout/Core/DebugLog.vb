Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Net.Http
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>
''' A diary for finding faults: what the app did and what went wrong. Keys, passwords, tokens and links are blanked
''' before anything is written. It stays on this computer until the user saves it somewhere.
''' </summary>
Public Module DebugLog
    Private Const Most As Long = 2_000_000
    Private ReadOnly Gate As New Object()
    Private ReadOnly Secrets As New HashSet(Of String)
    Private ReadOnly Seen As New Dictionary(Of String, Integer)
    <ThreadStatic> Private _inside As Boolean
    Public Property Folder As String = ""
    Public Property Enabled As Boolean = True

    Private ReadOnly ReNamed As New Regex("(?i)\b(x-api-key|api[-_ ]?key|passkey|password|passwd|torrent_pass|rsskey|authkey|token|secret|privatekey|presharedkey|sk|k|auth|pid|uid)(""?\s*[=:]\s*""?)([^&\s""'<>,;]+)")
    Private ReadOnly ReMagnet As New Regex("(?i)magnet:\?[^\s""']+")
    Private ReadOnly ReHash As New Regex("(?i)btih:([0-9a-z]{6})")
    Private ReadOnly ReLong As New Regex("\b[0-9a-fA-F]{32,}\b")
    Private ReadOnly ReUser As New Regex("(?i)([a-z]:\\{1,2}users\\{1,2}|/home/|/Users/)([^\\/\s""]+)")

    ''' <summary>A value that must never appear, wherever it comes from.</summary>
    Public Sub Hide(value As String)
        If value Is Nothing OrElse value.Length < 6 Then Return
        SyncLock Gate
            Secrets.Add(value)
        End SyncLock
    End Sub

    Public Function Clean(text As String) As String
        If String.IsNullOrEmpty(text) Then Return ""
        Dim all As String()
        SyncLock Gate
            all = Secrets.ToArray()
        End SyncLock
        For Each s In all
            text = text.Replace(s, "***").Replace(Uri.EscapeDataString(s), "***")
        Next
        text = ReMagnet.Replace(text, Function(m)
                                          Dim h = ReHash.Match(m.Value)
                                          Return "magnet:***" & If(h.Success, h.Groups(1).Value, "")
                                      End Function)
        text = ReNamed.Replace(text, "$1$2***")
        text = ReLong.Replace(text, Function(m) m.Value.Substring(0, 4) & "***")
        Return ReUser.Replace(text, "$1***")
    End Function

    Public Sub Write(area As String, text As String)
        If Not Enabled OrElse Folder = "" OrElse _inside Then Return
        _inside = True
        Try
            Dim line = $"{Date.Now:yyyy-MM-dd HH:mm:ss.fff} [{area}] {Clean(text).Replace(vbCrLf, vbLf).Replace(vbLf, vbLf & "    ")}{Environment.NewLine}"
            SyncLock Gate
                Directory.CreateDirectory(Folder)
                Dim f = Path.Combine(Folder, "cinescout.log")
                If File.Exists(f) AndAlso New FileInfo(f).Length > Most Then
                    If File.Exists(f & ".1") Then File.Move(f & ".1", f & ".2", True)
                    File.Move(f, f & ".1", True)
                End If
                File.AppendAllText(f, line, New UTF8Encoding(False))
            End SyncLock
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        Finally
            _inside = False
        End Try
    End Sub

    Public Function Short1(ex As Exception) As String
        Dim parts As New List(Of String)
        While ex IsNot Nothing AndAlso parts.Count < 4
            parts.Add(ex.GetType().Name & ": " & ex.Message)
            ex = ex.InnerException
        End While
        Return String.Join(" <- ", parts)
    End Function

    ''' <summary>Notes every kind of error the moment it happens, also those that the app deals with quietly. Each one at most five times.</summary>
    Public Sub WatchErrors()
        AddHandler AppDomain.CurrentDomain.FirstChanceException, Sub(o, e)
                                                                     If _inside OrElse TypeOf e.Exception Is OperationCanceledException Then Return
                                                                     Dim at = New StackTrace(e.Exception, False).GetFrame(0)?.GetMethod()
                                                                     Dim t = Short1(e.Exception) & " @ " & at?.DeclaringType?.Name & "." & at?.Name, n = 0
                                                                     SyncLock Gate
                                                                         If Seen.Count > 2000 Then Seen.Clear()
                                                                         Seen.TryGetValue(t, n) : Seen(t) = n + 1
                                                                     End SyncLock
                                                                     If n < 5 Then Write("error", t & If(n = 4, "  (not noted again)", ""))
                                                                 End Sub
    End Sub

    ''' <summary>Everything that helps to find a fault in one zip: this diary, the engine's, and the newest logs of Prowlarr.</summary>
    Public Sub Save(target As String, about As String, more As IEnumerable(Of String))
        Dim half = target & ".part"
        If File.Exists(half) Then File.Delete(half)
        Using z = ZipFile.Open(half, ZipArchiveMode.Create)
            Using w As New StreamWriter(z.CreateEntry("about.txt").Open(), New UTF8Encoding(False))
                w.Write(Clean(about))
            End Using
            Dim own = If(Directory.Exists(Folder), Directory.GetFiles(Folder), Array.Empty(Of String)())
            For Each f In own.Concat(more).Where(Function(x) File.Exists(x))
                Try
                    Dim text As String
                    Using s As New FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete), r As New StreamReader(s)
                        If s.Length > 6_000_000 Then s.Seek(-6_000_000, SeekOrigin.End)
                        text = r.ReadToEnd()
                    End Using
                    Using w As New StreamWriter(z.CreateEntry(Path.GetFileName(Path.GetDirectoryName(f)) & "/" & Path.GetFileName(f)).Open(), New UTF8Encoding(False))
                        w.Write(Clean(text))
                    End Using
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                End Try
            Next
        End Using
        File.Move(half, target, True)
    End Sub

    ''' <summary>Notes each request with its answer and time.</summary>
    Public Class HttpNotes
        Inherits DelegatingHandler
        Public Sub New(inner As HttpMessageHandler)
            MyBase.New(inner)
        End Sub

        Protected Overrides Async Function SendAsync(q As HttpRequestMessage, ct As CancellationToken) As Task(Of HttpResponseMessage)
            Dim t = Stopwatch.StartNew(), quiet = q.RequestUri.Host = "images.metahub.space"
            Try
                Dim r = Await MyBase.SendAsync(q, ct).ConfigureAwait(False)
                If Not quiet OrElse (Not r.IsSuccessStatusCode AndAlso r.StatusCode <> Net.HttpStatusCode.NotFound) Then Write("http", $"{q.Method} {q.RequestUri} -> {CInt(r.StatusCode)} in {t.ElapsedMilliseconds} ms")
                Return r
            Catch ex As Exception
                Write("http", $"{q.Method} {q.RequestUri} failed after {t.ElapsedMilliseconds} ms: {Short1(ex)}")
                Throw
            End Try
        End Function
    End Class
End Module
