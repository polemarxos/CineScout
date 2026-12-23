Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

Public Class UpdateInfo
    Public Property Version As Version
    Public Property Notes As String = ""
    Public Property FileUrl As String = ""
    Public Property SumsUrl As String = ""
End Class

''' <summary>New versions from the GitHub releases of the project. The download must match its SHA-256.</summary>
Public Module Updater
    Public Const Repo As String = "polemarxos/CineScout"
    Public Const Asset As String = "CineScout-win-x64.zip"
    ' <summary>Always the APK of the newest release.</summary>
    Public Const Apk As String = "https://github.com/" & Repo & "/releases/latest/download/CineScout.apk"
    Private ReadOnly Home As String = $"https://github.com/{Repo}/releases/download/"

    Private Function Client() As HttpClient
        Dim c As New HttpClient(NetEngine.Handler()) With {.Timeout = TimeSpan.FromMinutes(60)}
        c.DefaultRequestHeaders.UserAgent.ParseAdd("CineScout")
        Return c
    End Function

    ''' <summary>Nothing when this is the newest version or there is no release yet.</summary>
    Public Async Function CheckAsync(current As Version, ct As CancellationToken) As Task(Of UpdateInfo)
        Using c = Client(), r = Await c.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest", ct).ConfigureAwait(False)
            If r.StatusCode = Net.HttpStatusCode.NotFound Then Return Nothing
            ' GitHub answers only some questions an hour from one address, and many people share the address of a VPN. The page of the release has no such limit.
            If r.StatusCode = Net.HttpStatusCode.Forbidden OrElse r.StatusCode = Net.HttpStatusCode.TooManyRequests Then
                Using p = Await c.GetAsync($"https://github.com/{Repo}/releases/latest", HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(False)
                    p.EnsureSuccessStatusCode()
                    Return FromPage(p.RequestMessage.RequestUri, current)
                End Using
            End If
            r.EnsureSuccessStatusCode()
            Return Parse(Await r.Content.ReadAsStringAsync(ct).ConfigureAwait(False), current)
        End Using
    End Function

    ''' <summary>From the address that the page of the newest release has: …/releases/tag/v1.2.3</summary>
    Public Function FromPage(page As Uri, current As Version) As UpdateInfo
        Dim start = $"https://github.com/{Repo}/releases/tag/v"
        If Not page.AbsoluteUri.StartsWith(start, StringComparison.OrdinalIgnoreCase) Then Return Nothing
        Dim t = page.AbsoluteUri.Substring(start.Length), v As Version = Nothing
        If Not Version.TryParse(t, v) OrElse v <= New Version(current.Major, current.Minor, Math.Max(0, current.Build)) Then Return Nothing
        Return New UpdateInfo With {.Version = v, .FileUrl = Home & "v" & v.ToString() & "/" & Asset, .SumsUrl = Home & "v" & v.ToString() & "/SHA256SUMS.txt"}
    End Function

    Public Function Parse(json As String, current As Version) As UpdateInfo
        Dim n = JsonNode.Parse(json), v As Version = Nothing
        If Not Version.TryParse(If(n("tag_name")?.ToString(), "").TrimStart("v"c), v) OrElse v <= New Version(current.Major, current.Minor, Math.Max(0, current.Build)) Then Return Nothing
        Dim url = Function(name As String) If(TryCast(n("assets"), JsonArray)?.FirstOrDefault(Function(a) a("name").ToString() = name)?("browser_download_url")?.ToString(), "")
        Dim u As New UpdateInfo With {.Version = v, .Notes = If(n("body")?.ToString(), ""), .FileUrl = url(Asset), .SumsUrl = url("SHA256SUMS.txt")}
        If Not u.FileUrl.StartsWith(Home, StringComparison.Ordinal) OrElse Not u.SumsUrl.StartsWith(Home, StringComparison.Ordinal) Then Return Nothing
        Return u
    End Function

    Public Function SumOf(sums As String, name As String) As String
        For Each row In sums.Split({vbLf, vbCr}, StringSplitOptions.RemoveEmptyEntries)
            Dim p = row.Split({" "c, "*"c}, StringSplitOptions.RemoveEmptyEntries)
            If p.Length = 2 AndAlso p(1) = name AndAlso p(0).Length = 64 Then Return p(0)
        Next
        Return ""
    End Function

    ''' <summary>Downloads, checks and unpacks into the folder. Returns the folder of the new program.</summary>
    Public Async Function DownloadAsync(u As UpdateInfo, folder As String, progress As IProgress(Of Double), ct As CancellationToken) As Task(Of String)
        If Directory.Exists(folder) Then Directory.Delete(folder, True)
        Directory.CreateDirectory(folder)
        Dim zip = Path.Combine(folder, "update.zip")
        Using c = Client()
            Dim want = SumOf(Await c.GetStringAsync(u.SumsUrl, ct).ConfigureAwait(False), Asset)
            If want = "" Then Throw New InvalidDataException("SHA256SUMS.txt")
            Using r = Await c.GetAsync(u.FileUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(False)
                r.EnsureSuccessStatusCode()
                Dim total = If(r.Content.Headers.ContentLength, 0L), done = 0L, b(131071) As Byte
                Using src = Await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(False), dst = File.Create(zip)
                    Do
                        Dim n = Await src.ReadAsync(b.AsMemory(), ct).ConfigureAwait(False)
                        If n = 0 Then Exit Do
                        Await dst.WriteAsync(b.AsMemory(0, n), ct).ConfigureAwait(False)
                        done += n
                        If total > 0 Then progress?.Report(done / total)
                    Loop
                End Using
            End Using
            Using f = File.OpenRead(zip)
                If Not Convert.ToHexString(Await SHA256.HashDataAsync(f, ct).ConfigureAwait(False)).Equals(want, StringComparison.OrdinalIgnoreCase) Then Throw New InvalidDataException("SHA-256")
            End Using
        End Using
        Await Task.Run(Sub() ZipFile.ExtractToDirectory(zip, folder), ct).ConfigureAwait(False)
        File.Delete(zip)
        Dim fresh = Path.Combine(folder, "CineScout")
        If Not File.Exists(Path.Combine(fresh, "CineScout.exe")) Then Throw New InvalidDataException("CineScout.exe")
        Return fresh
    End Function

    ''' <summary>
    ''' Run by the new version, after the old one closed. All files are first written next to the old ones,
    ''' and only then take their place, so a full disk can't leave half a program.
    ''' The list, the settings and Prowlarr are not in the download and stay as they are.
    ''' </summary>
    Public Sub Replace(fresh As String, target As String)
        Dim files = Directory.GetFiles(fresh, "*", SearchOption.AllDirectories).Select(Function(f) Path.GetRelativePath(fresh, f)).
            Where(Function(f) Not f.StartsWith("data" & Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).ToList()
        Try
            For Each f In files
                Dim d = Path.Combine(target, f)
                Directory.CreateDirectory(Path.GetDirectoryName(d))
                File.Copy(Path.Combine(fresh, f), d & ".new", True)
            Next
        Catch
            For Each f In files
                If File.Exists(Path.Combine(target, f) & ".new") Then File.Delete(Path.Combine(target, f) & ".new")
            Next
            Throw
        End Try
        For Each f In files
            Dim d = Path.Combine(target, f)
            For i = 1 To 40
                Try
                    File.Move(d & ".new", d, True)
                    Exit For
                Catch ex As Exception When i < 40 AndAlso (TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException)
                    Thread.Sleep(500)
                End Try
            Next
        Next
    End Sub
End Module
