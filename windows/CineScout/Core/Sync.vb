Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>
''' When each shared thing last changed, on any device. The later change wins; something removed keeps
''' its mark for half a year, so that it does not come back from the other device.
''' </summary>
Public Class SyncTable
    Public Structure Mark
        Public Time As Long
        ''' <summary>"" = removed.</summary>
        Public Text As String
    End Structure

    Public ReadOnly Entries As New Dictionary(Of String, Mark)

    Public Function IsGone(key As String) As Boolean
        Dim m As Mark = Nothing
        Return Entries.TryGetValue(key, m) AndAlso m.Text = ""
    End Function

    ''' <summary>Notes what changed on this device since the last time. True when something did.</summary>
    Public Function Track(state As Dictionary(Of String, String), now As Long) As Boolean
        Dim changed = False, m As Mark = Nothing
        For Each p In state
            If Not Entries.TryGetValue(p.Key, m) OrElse m.Text <> p.Value Then Entries(p.Key) = New Mark With {.Time = now, .Text = p.Value} : changed = True
        Next
        For Each k In Entries.Where(Function(x) x.Value.Text <> "" AndAlso Not state.ContainsKey(x.Key)).Select(Function(x) x.Key).ToArray()
            Entries(k) = New Mark With {.Time = now, .Text = ""} : changed = True
        Next
        For Each k In Entries.Where(Function(x) x.Value.Text = "" AndAlso x.Value.Time < now - 180L * 86400000L).Select(Function(x) x.Key).ToArray()
            Entries.Remove(k)
        Next
        Return changed
    End Function

    ''' <summary>Takes what is newer on the other device. True when something changed here.</summary>
    Public Function Merge(other As SyncTable, now As Long) As Boolean
        Dim changed = False, m As Mark = Nothing
        For Each p In other.Entries
            If p.Key.Length < 3 OrElse p.Key(1) <> ":"c Then Continue For
            Dim t = Math.Min(p.Value.Time, now + 60000) ' a wrong clock must not win for ever
            If Entries.TryGetValue(p.Key, m) AndAlso (m.Time > t OrElse (m.Time = t AndAlso String.CompareOrdinal(m.Text, p.Value.Text) >= 0)) Then Continue For
            Entries(p.Key) = New Mark With {.Time = t, .Text = p.Value.Text}
            If Not (m.Text = p.Value.Text) Then changed = True
        Next
        Return changed
    End Function

    Public Function ToJson() As String
        Dim o As New JsonObject()
        For Each p In Entries
            o(p.Key) = New JsonArray(JsonValue.Create(p.Value.Time), JsonValue.Create(p.Value.Text))
        Next
        Return New JsonObject From {{"v", 1}, {"e", o}}.ToJsonString()
    End Function

    Public Shared Function FromJson(json As String) As SyncTable
        Dim t As New SyncTable()
        Dim o = TryCast(JsonNode.Parse(json)?("e"), JsonObject)
        If o Is Nothing Then Throw New JsonException("e")
        For Each p In o
            Dim a = TryCast(p.Value, JsonArray)
            If a IsNot Nothing AndAlso a.Count = 2 Then t.Entries(p.Key) = New Mark With {.Time = a(0).GetValue(Of Long)(), .Text = a(1).ToString()}
        Next
        Return t
    End Function
End Class

''' <summary>AES-256-GCM: 12 random bytes, the text, 16 bytes of proof. The key travels only in the QR code.</summary>
Public Module SyncCrypt
    Public Const Ask As String = "cinescout-sync-ask"
    Public Const Answer As String = "cinescout-sync-answer"

    Public Function NewKey() As String
        Return Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant()
    End Function

    Public Function Seal(key As String, text As String, purpose As String) As Byte()
        Dim plain = Encoding.UTF8.GetBytes(text), r(12 + plain.Length + 15) As Byte
        RandomNumberGenerator.Fill(r.AsSpan(0, 12))
        Using a As New AesGcm(Convert.FromHexString(key), 16)
            a.Encrypt(r.AsSpan(0, 12), plain, r.AsSpan(12, plain.Length), r.AsSpan(12 + plain.Length, 16), Encoding.ASCII.GetBytes(purpose))
        End Using
        Return r
    End Function

    ''' <summary>Throws CryptographicException when the key is another one or a byte was changed.</summary>
    Public Function Open(key As String, data As Byte(), purpose As String) As String
        If data.Length < 28 Then Throw New CryptographicException()
        Dim plain(data.Length - 29) As Byte
        Using a As New AesGcm(Convert.FromHexString(key), 16)
            a.Decrypt(data.AsSpan(0, 12), data.AsSpan(12, plain.Length), data.AsSpan(data.Length - 16), plain, Encoding.ASCII.GetBytes(purpose))
        End Using
        Return Encoding.UTF8.GetString(plain)
    End Function
End Module

''' <summary>Answers the phone in the home network. It knows one request, POST /sync, and only with the key.</summary>
Public Class SyncServer
    Implements IDisposable
    Private Const Most As Integer = 8_000_000
    Private ReadOnly _key As String
    Private ReadOnly _merge As Func(Of String, Task(Of String))
    Private ReadOnly _cts As New CancellationTokenSource()
    Private ReadOnly _gate As New SemaphoreSlim(4, 4)
    Private _listener As TcpListener
    Public ReadOnly Property Port As Integer

    ''' <summary>merge takes the phone's table and gives back the joined one.</summary>
    Public Sub New(key As String, wanted As Integer, merge As Func(Of String, Task(Of String)))
        _key = key : _merge = merge
        For p = wanted To wanted + 20
            Try
                Dim l As New TcpListener(IPAddress.Any, p)
                l.Start()
                _listener = l : Port = p
                Exit For
            Catch ex As SocketException
            End Try
        Next
        If _listener Is Nothing Then Throw New IOException("no free port")
        Dim t = RunAsync()
    End Sub

    Private Async Function RunAsync() As Task
        While Not _cts.IsCancellationRequested
            Try
                Dim c = Await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(False)
                Dim t = ServeAsync(c)
            Catch ex As OperationCanceledException
                Return
            Catch ex As ObjectDisposedException
                Return
            Catch ex As SocketException
            End Try
        End While
    End Function

    Private Async Function ServeAsync(c As TcpClient) As Task
        Dim entered = False
        Try
            Using client = c, stop1 = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token)
                stop1.CancelAfter(20000)
                If Not Await _gate.WaitAsync(2000, stop1.Token).ConfigureAwait(False) Then Return
                entered = True
                Dim s = client.GetStream(), head As New List(Of Byte), one(0) As Byte
                Do
                    If Await s.ReadAsync(one.AsMemory(), stop1.Token).ConfigureAwait(False) = 0 OrElse head.Count > 8192 Then Return
                    head.Add(one(0))
                Loop Until head.Count >= 4 AndAlso head(head.Count - 1) = 10 AndAlso head(head.Count - 2) = 13 AndAlso head(head.Count - 3) = 10
                Dim lines = Encoding.ASCII.GetString(head.ToArray()).Split(vbCrLf), size = 0
                For Each row In lines
                    If row.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase) Then Integer.TryParse(row.Substring(15).Trim(), size)
                Next
                Dim code = 404, body = Array.Empty(Of Byte)()
                If lines(0).StartsWith("POST /sync ", StringComparison.Ordinal) AndAlso size > 0 AndAlso size <= Most Then
                    Dim b(size - 1) As Byte
                    Await s.ReadExactlyAsync(b.AsMemory(), stop1.Token).ConfigureAwait(False)
                    Try
                        body = SyncCrypt.Seal(_key, Await _merge(SyncCrypt.Open(_key, b, SyncCrypt.Ask)).ConfigureAwait(False), SyncCrypt.Answer) : code = 200
                    Catch ex As CryptographicException
                        code = 403
                    Catch ex As Exception When TypeOf ex Is JsonException OrElse TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is FormatException
                        code = 400
                    End Try
                End If
                Await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {If(code = 200, "OK", "No")}{vbCrLf}Content-Type: application/octet-stream{vbCrLf}Content-Length: {body.Length}{vbCrLf}Connection: close{vbCrLf}{vbCrLf}"), stop1.Token).ConfigureAwait(False)
                Await s.WriteAsync(body, stop1.Token).ConfigureAwait(False)
            End Using
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is SocketException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is ObjectDisposedException
        Finally
            If entered Then _gate.Release()
        End Try
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        _cts.Cancel() : _listener.Stop()
    End Sub
End Class
