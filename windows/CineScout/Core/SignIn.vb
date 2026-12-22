Imports System.IO
Imports System.Net
Imports System.Net.Http
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Collections.Generic

''' <summary>Opens Prowlarr already signed in: a page that only this computer can reach, for one use, fills in Prowlarr's own sign-in form.</summary>
Public Module SignIn
    ''' <summary>Gives the address for the browser. It works once and for one minute.</summary>
    Public Function Prepare(server As String, user As String, password As String) As String
        Dim l As New TcpListener(IPAddress.Loopback, 0)
        l.Start()
        Dim path = "/" & Convert.ToHexString(RandomNumberGenerator.GetBytes(20)).ToLowerInvariant()
        Dim t = ServeAsync(l, path, Page(server, user, password))
        Return "http://127.0.0.1:" & CType(l.LocalEndpoint, IPEndPoint).Port & path
    End Function

    Private Function Page(server As String, user As String, password As String) As String
        Dim e = Function(s As String) WebUtility.HtmlEncode(s)
        Dim back = New Uri(server).AbsolutePath.TrimEnd("/"c) & "/"
        Return $"<!doctype html><meta charset=""utf-8""><title>Prowlarr</title><body style=""background:#0f151c""><form method=""post"" action=""{e(server & "/login?returnUrl=" & Uri.EscapeDataString(back))}"">" &
            $"<input type=""hidden"" name=""username"" value=""{e(user)}""><input type=""hidden"" name=""password"" value=""{e(password)}""><input type=""hidden"" name=""rememberMe"" value=""on"">" &
            "<noscript><button>Prowlarr</button></noscript></form><script>document.forms[0].submit()</script>"
    End Function

    Private Async Function ServeAsync(l As TcpListener, path As String, page As String) As Task
        Using stop1 As New CancellationTokenSource(60000)
            Try
                Dim given = False
                While Not given
                    Using c = Await l.AcceptTcpClientAsync(stop1.Token).ConfigureAwait(False), one = CancellationTokenSource.CreateLinkedTokenSource(stop1.Token)
                        one.CancelAfter(5000)
                        Try
                            Dim s = c.GetStream(), r As New StreamReader(s, Encoding.ASCII), first = Await r.ReadLineAsync(one.Token).ConfigureAwait(False), row As String
                            Do
                                row = Await r.ReadLineAsync(one.Token).ConfigureAwait(False)
                            Loop Until String.IsNullOrEmpty(row)
                            given = first = "GET " & path & " HTTP/1.1"
                            Dim body = Encoding.UTF8.GetBytes(If(given, page, ""))
                            Await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {If(given, "200 OK", "404 No")}{vbCrLf}Content-Type: text/html; charset=utf-8{vbCrLf}Cache-Control: no-store{vbCrLf}Referrer-Policy: no-referrer{vbCrLf}Content-Length: {body.Length}{vbCrLf}Connection: close{vbCrLf}{vbCrLf}"), one.Token).ConfigureAwait(False)
                            Await s.WriteAsync(body, one.Token).ConfigureAwait(False)
                        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is SocketException OrElse (TypeOf ex Is OperationCanceledException AndAlso Not stop1.IsCancellationRequested)
                        End Try
                    End Using
                End While
            Catch ex As OperationCanceledException
            Finally
                l.Stop()
            End Try
        End Using
    End Function

    ''' <summary>False only when Prowlarr says that this user name and password are wrong.</summary>
    Public Async Function WorksAsync(server As String, user As String, password As String) As Task(Of Boolean)
        Using h As New HttpClient(New HttpClientHandler With {.AllowAutoRedirect = False, .UseProxy = False}) With {.Timeout = TimeSpan.FromSeconds(15)}
            Try
                Using r = Await h.PostAsync(server & "/login", New FormUrlEncodedContent(New Dictionary(Of String, String) From {{"username", user}, {"password", password}})).ConfigureAwait(False)
                    Return Not If(r.Headers.Location?.ToString(), "").Contains("loginFailed", StringComparison.OrdinalIgnoreCase)
                End Using
            Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException
                Return True
            End Try
        End Using
    End Function
End Module
