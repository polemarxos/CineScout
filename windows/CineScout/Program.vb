Imports System.Drawing.Imaging
Imports System.Globalization

Public Module Program
    Public Property Restart As Boolean
    ''' <summary>The downloaded new version, to be started when this one has closed.</summary>
    Public Property NextExe As String = ""

    Public ReadOnly Property Current As Version
        Get
            Return GetType(Program).Assembly.GetName().Version
        End Get
    End Property

    Public ReadOnly Property UpdateDir As String
        Get
            Return Path.Combine(Settings.DataDir, "update")
        End Get
    End Property

    <STAThread>
    Public Sub Main(args As String())
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2)
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        If args.Length >= 2 AndAlso args(0) = "--screenshots" Then Screenshots(args(1)) : Return
        If args.Length >= 3 AndAlso args(0) = "--play-selftest" Then Environment.ExitCode = PlaySelfTest(args(1), args(2)) : Return
        If args.Length >= 3 AndAlso args(0) = "--finish-update" Then FinishUpdate(args(1), args(2), args.Length < 4) : Return
        Dim mine As Boolean
        Using m As New Mutex(True, "CineScout-" & Convert.ToHexString(Security.Cryptography.SHA256.HashData(Text.Encoding.UTF8.GetBytes(AppContext.BaseDirectory.ToLowerInvariant()))).Substring(0, 16), mine)
            If Not mine Then Return
            Do
                Restart = False
                RemoveUpdate()
                Dim s = Settings.Load()
                Ui.Greek = If(s.Language <> "", s.Language, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) = "el"
                Using f As New MainForm(s)
                    Application.Run(f)
                End Using
            Loop While Restart
            ' The engine's file is replaced too, so before an update it always ends.
            If Not NetEngine.Detached OrElse NextExe <> "" Then NetEngine.StopAsync().Wait(8000)
        End Using
        If NextExe <> "" Then Process.Start(New ProcessStartInfo(NextExe) With {.UseShellExecute = False, .Arguments = $"--finish-update ""{AppContext.BaseDirectory.TrimEnd("\"c)}"" {Environment.ProcessId}"})?.Dispose()
    End Sub

    ''' <summary>Runs in the new version, from the update folder.</summary>
    Private Sub FinishUpdate(target As String, oldId As String, start As Boolean)
        Try
            Using p = Process.GetProcessById(Integer.Parse(oldId))
                p.WaitForExit(30000)
            End Using
        Catch ex As ArgumentException
        End Try
        Try
            Updater.Replace(AppContext.BaseDirectory, target)
        Catch ex As Exception
            Environment.ExitCode = 1
            If start Then MessageBox.Show("CineScout: " & ex.Message & vbCrLf & "https://github.com/" & Updater.Repo & "/releases", "CineScout", MessageBoxButtons.OK, MessageBoxIcon.Error)
        End Try
        If start Then Process.Start(New ProcessStartInfo(Path.Combine(target, "CineScout.exe")) With {.UseShellExecute = False, .WorkingDirectory = target})?.Dispose()
    End Sub

    Private Sub RemoveUpdate()
        For i = 1 To 10
            Try
                If Directory.Exists(UpdateDir) Then Directory.Delete(UpdateDir, True)
                Return
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                Thread.Sleep(300)
            End Try
        Next
    End Sub

    ''' <summary>Used by the automatic check: plays a video through the bundled VLC and reports how far it got.</summary>
    Private Function PlaySelfTest(video As String, report As String) As Integer
        Dim at = 0L, size = "", problem = ""
        Try
            Using p As New LibVLCSharp.Shared.MediaPlayer(PlayerForm.Vlc()), m As New LibVLCSharp.Shared.Media(PlayerForm.Vlc(), New Uri(Path.GetFullPath(video))), f As New Form With {.ClientSize = New Size(640, 360)}, v As New LibVLCSharp.WinForms.VideoView With {.Dock = DockStyle.Fill}
                f.Controls.Add(v) : v.MediaPlayer = p : f.Show()
                p.Play(m)
                For i = 1 To 150
                    Pump(100)
                    at = Math.Max(at, p.Time)
                    If at > 1200 Then Exit For
                Next
                Dim w = 0UI, h = 0UI
                p.Size(0, w, h) : size = w & "x" & h
                v.MediaPlayer = Nothing
                Task.Run(Sub() p.Stop()).Wait(5000)
            End Using
        Catch ex As Exception
            problem = ex.ToString()
        End Try
        File.WriteAllText(report, $"time={at} size={size} {problem}")
        Return If(at > 1200 AndAlso problem = "", 0, 1)
    End Function

    ''' <summary>Pictures for the README, with invented results of old public-domain films.</summary>
    Private Sub Screenshots(dir As String)
        Directory.CreateDirectory(dir)
        For Each el In {True, False}
            Ui.Greek = el
            Dim tag = If(el, "el", "en")
            Dim s As New Settings()
            s.Items.AddRange(ListParser.Parse(String.Join(vbLf, "Metropolis (1927)", "Night of the Living Dead (1968)", "Nosferatu (1922)", "The General (1926)", "The Lone Ranger S01E03", "Sherlock, Jr. (1924)", "The Cabinet of Dr. Caligari (1920)", "The Twilight Zone S02", "Στέλλα (1955)")))
            For i = 0 To 6
                s.Items(i).Status = If(i = 2, ItemStatus.Sent, If(i = 5, ItemStatus.NotFound, ItemStatus.Found))
            Next
            Dim it = s.Items(0)
            Dim list As New List(Of Release)
            Dim n = 0
            For Each x In {("Metropolis.1927.RESTORED.1080p.BluRay.x264", 9.8, 84, "Indexer A"), ("Metropolis.1927.1080p.WEB-DL.H264", 5.1, 37, "Indexer B"), ("Metropolis.1927.2160p.UHD.BluRay.HEVC", 41.6, 22, "Indexer A"), ("Metropolis 1927 720p BluRay", 3.4, 61, "Indexer C"), ("Metropolis.1927.DVDRip.XviD", 1.4, 3, "Indexer B"), ("Metropolis.1080p.Remastered", 7.7, 0, "Indexer C")}
                n += 1
                Dim r As New Release With {.Title = x.Item1, .Size = CLng(x.Item2 * 1073741824), .Seeders = x.Item3, .Indexer = x.Item4, .AgeDays = n * 37, .InfoUrl = "https://example.org"}
                r.Match = Matcher.Score(it, r.Title)
                list.Add(r)
            Next
            Dim best = list.OrderByDescending(Function(r) Matcher.Rank(r, 1080)).ToList()
            Dim about = If(el, "Σε μια πόλη του μέλλοντος, ο γιος του άρχοντα γνωρίζει τη ζωή των εργατών κάτω από τη γη.", "In a city of the future, the ruler's son discovers how the workers live below ground.")
            Dim wall = s.Items.Where(Function(x) x.Kind = MediaKind.Movie).Concat(ListParser.Parse(String.Join(vbLf, "The Kid (1921)", "Safety Last! (1923)", "The Phantom of the Opera (1925)", "The Gold Rush (1925)", "Wings (1927)", "Faust (1926)", "The Lost World (1925)", "Ben-Hur (1925)"))).
                Select(Function(x, i) New CatalogEntry With {.Imdb = "tt" & (1000000 + i), .Title = x.Title, .Year = x.Year, .Rating = (8.3 - i * 0.1).ToString("0.0", CultureInfo.InvariantCulture), .Genres = "Drama, Sci-Fi", .Description = about}).ToList()
            Dim found As New Dictionary(Of MediaItem, List(Of Release)) From {{it, best}}
            Const Conn = "Prowlarr 3.2.1.5871 · 5 indexers"
            it.ImdbId = wall(0).Imdb
            Using f As New MainForm(New Settings With {.Discover = True})
                f.DemoMode() : f.Show() : Pump(500) : f.Demo(found, Conn, wall) : f.DemoNet() : Pump(300) : Snap(f, Path.Combine(dir, "discover-" & tag & ".png"))
            End Using
            it.ImdbId = ""
            Using f As New MainForm(New Settings With {.Items = s.Items, .Discover = False})
                f.DemoMode() : f.Show() : Pump(500) : f.Demo(found, Conn, Nothing) : Pump(300) : Snap(f, Path.Combine(dir, "main-" & tag & ".png"))
            End Using
            Using b As New Bitmap(1280, 720), g = Graphics.FromImage(b), f As New PlayerForm(it, best(0), Nothing, New Settings())
                g.Clear(Color.FromArgb(24, 34, 46)) : g.DrawImage(Ui.Picture(), 440, 130, 400, 400)
                f.Show() : f.Demo(b) : Pump(300) : Snap(f, Path.Combine(dir, "player-" & tag & ".png"))
            End Using
            Using f As New ServerForm(New Settings(), New PortableServer(Path.Combine(dir, "none")))
                f.Show() : Pump(300) : f.Demo() : Pump(200) : Snap(f, Path.Combine(dir, "server-" & tag & ".png"))
            End Using
            Using f As New NetworkForm(New Settings(), Function() Task.CompletedTask)
                f.Show() : Pump(300) : f.Demo() : Pump(200) : Snap(f, Path.Combine(dir, "network-" & tag & ".png"))
            End Using
            Using f As New PhoneForm("http://192.168.1.10:9696", "example")
                f.Show() : Pump(300) : Snap(f, Path.Combine(dir, "phone-" & tag & ".png"))
            End Using
        Next
    End Sub

    Private Sub Pump(ms As Integer)
        Dim w = Stopwatch.StartNew()
        While w.ElapsedMilliseconds < ms
            Application.DoEvents() : Thread.Sleep(15)
        End While
    End Sub

    Private Sub Snap(f As Form, file As String)
        f.TopMost = True : f.Activate() : Pump(250)
        Using b As New Bitmap(f.ClientSize.Width, f.ClientSize.Height), g = Graphics.FromImage(b)
            g.CopyFromScreen(f.PointToScreen(Point.Empty), Point.Empty, b.Size)
            b.Save(file, ImageFormat.Png)
        End Using
    End Sub
End Module
