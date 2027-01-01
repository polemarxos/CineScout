Imports System.Drawing.Imaging
Imports System.Globalization

Public Module Program
    Public Property Restart As Boolean
    ''' <summary>The downloaded new version, to be started when this one has closed.</summary>
    Public Property NextExe As String = ""
    ''' <summary>After the update: "" opens the window again, "background" opens without it, "quiet" does not open.</summary>
    Public Property AfterUpdate As String = ""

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

    ''' <summary>Different for every folder, so that a copy elsewhere is another program.</summary>
    Public ReadOnly Property Mark As String = MarkOf(AppContext.BaseDirectory)

    Private Function MarkOf(folder As String) As String
        Return Convert.ToHexString(Security.Cryptography.SHA256.HashData(Text.Encoding.UTF8.GetBytes(folder.ToLowerInvariant()))).Substring(0, 16)
    End Function

    ' Uninstalling takes away what a crash may have left outside the folder of the app.
    Private Sub CleanStream()
        For Each chosen In {"", Settings.Load().StreamIn}.Distinct()
            StreamFolder.Clean(StreamFolder.Inside(chosen))
        Next
    End Sub

    <STAThread>
    Public Sub Main(args As String())
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2)
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        StreamFolder.Name = "CineScout-stream-" & Mark.Substring(0, 8)
        If args.Length >= 2 AndAlso args(0) = "--screenshots" Then Screenshots(args(1)) : Return
        If args.Length >= 1 AndAlso args(0).EndsWith("-selftest", StringComparison.Ordinal) Then
            ' The checks have no Application.Run. Without this, what follows an Await would go on in another thread, unlike in the app itself.
            WindowsFormsSynchronizationContext.AutoInstall = False
            SynchronizationContext.SetSynchronizationContext(New WindowsFormsSynchronizationContext())
        End If
        If args.Length >= 3 AndAlso args(0) = "--play-selftest" Then Environment.ExitCode = PlaySelfTest(args(1), args(2)) : Return
        If args.Length >= 3 AndAlso args(0) = "--cast-selftest" Then Environment.ExitCode = CastSelfTest(args(1), args(2), If(args.Length > 3, args(3), "")) : Return
        If args.Length >= 3 AndAlso args(0) = "--start-selftest" Then
            Environment.ExitCode = If(Task.Run(Function() WithWindows.ApplyAsync(Integer.Parse(args(1)), Integer.Parse(args(2)))).Result, 0, 1)
            Return
        End If
        If args.Length >= 1 AndAlso args(0) = "--uninstall" Then Task.Run(Function() WithWindows.RemoveAsync(args.Contains("silent"))).Wait(60000) : CleanStream() : Return
        If args.Length >= 3 AndAlso args(0) = "--finish-update" Then FinishUpdate(args(1), args(2), If(args.Length < 4, "", args(3))) : Return
        Ui.Greek = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName = "el"
        Dim boot = args.Contains("--boot"), onlyServer = args.Contains("--prowlarr"), hidden = boot OrElse onlyServer OrElse args.Contains("--background"), mine As Boolean
        Dim m As Mutex, ask As EventWaitHandle
        Try
            ' "Global": also seen by the copy that Windows started before anyone signed in.
            m = New Mutex(True, "Global\CineScout-" & Mark, mine)
            ask = New EventWaitHandle(False, EventResetMode.AutoReset, "Global\CineScout-show-" & Mark)
        Catch ex As UnauthorizedAccessException
            If Not hidden Then MessageBox.Show(L("CineScout already runs for another user of this computer.", "Το CineScout τρέχει ήδη από άλλον χρήστη του υπολογιστή."), "CineScout", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End Try
        Using held = m, asked = ask
            If Not mine Then
                If hidden Then Return
                ' Already open: that window comes up. A copy without a window, from before the sign-in, makes room for this one.
                Dim alone As Boolean
                Using me2 = Process.GetCurrentProcess()
                    For Each p In Process.GetProcessesByName(me2.ProcessName)
                        If p.Id <> me2.Id Then AllowSetForegroundWindow(p.Id) : alone = alone OrElse (p.SessionId = 0 AndAlso me2.SessionId <> 0)
                        p.Dispose()
                    Next
                End Using
                ask.Set()
                If Not alone Then Return
                Try
                    If Not m.WaitOne(60000) Then Return
                Catch ex As AbandonedMutexException
                End Try
                ask.Reset()
            End If
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException)
            AddHandler Application.ThreadException, Sub(o, e) Unexpected(e.Exception, True)
            AddHandler AppDomain.CurrentDomain.UnhandledException, Sub(o, e) Unexpected(TryCast(e.ExceptionObject, Exception), False)
            DebugLog.Folder = Path.Combine(Settings.DataDir, "logs")
            DebugLog.WatchErrors()
            Do
                Restart = False
                RemoveUpdate()
                Dim s = Settings.Load()
                If args.Contains("--server") AndAlso Not s.ServerOnly Then s.ServerOnly = True : s.Save()
                DebugLog.Enabled = s.DebugLog
                DebugLog.Write("app", $"CineScout {Current} starts on {System.Runtime.InteropServices.RuntimeInformation.OSDescription}")
                Ui.Greek = If(s.Language <> "", s.Language, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) = "el"
                Using f As New MainForm(s) With {.StartHidden = hidden, .OnlyServer = onlyServer}
                    Dim w = ThreadPool.RegisterWaitForSingleObject(ask, Sub(o As Object, late As Boolean)
                                                                            Try
                                                                                If f.IsHandleCreated Then f.BeginInvoke(Sub() f.ShowMe())
                                                                            Catch ex As InvalidOperationException
                                                                            End Try
                                                                        End Sub, Nothing, Timeout.Infinite, False)
                    Application.Run(f)
                    w.Unregister(Nothing)
                End Using
                hidden = False : onlyServer = False : args = Array.Empty(Of String)()
            Loop While Restart
            ' The engine's file is replaced too, so before an update it always ends.
            If Not NetEngine.Detached OrElse NextExe <> "" Then NetEngine.StopAsync().Wait(8000)
            If Not ServerNet.Detached OrElse NextExe <> "" Then ServerNet.StopAsync().Wait(8000)
        End Using
        If NextExe <> "" Then Process.Start(New ProcessStartInfo(NextExe) With {.UseShellExecute = False, .Arguments = $"--finish-update ""{AppContext.BaseDirectory.TrimEnd("\"c)}"" {Environment.ProcessId} {AfterUpdate}".Trim()})?.Dispose()
    End Sub

    Private _told As Boolean

    ''' <summary>An error nobody expected is written down, and the app goes on.</summary>
    Private Sub Unexpected(ex As Exception, tell As Boolean)
        DebugLog.Write("UNEXPECTED", ex?.ToString())
        Dim f = Path.Combine(Settings.DataDir, "error.log")
        Try
            Directory.CreateDirectory(Settings.DataDir)
            If File.Exists(f) AndAlso New FileInfo(f).Length > 500_000 Then File.Delete(f)
            File.AppendAllText(f, $"{Date.Now:yyyy-MM-dd HH:mm:ss} {Current}{vbCrLf}{ex}{vbCrLf}{vbCrLf}")
        Catch e2 As Exception When TypeOf e2 Is IOException OrElse TypeOf e2 Is UnauthorizedAccessException
        End Try
        If Not tell OrElse _told OrElse Not Environment.UserInteractive Then Return
        _told = True
        MessageBox.Show(L("Something went wrong, but CineScout goes on. The details are in ", "Κάτι δεν πήγε καλά, αλλά το CineScout συνεχίζει. Οι λεπτομέρειες είναι στο ") & f & vbCrLf & vbCrLf & ex.Message, "CineScout", MessageBoxButtons.OK, MessageBoxIcon.Warning)
    End Sub

    ''' <summary>Runs in the new version, from the update folder.</summary>
    Private Sub FinishUpdate(target As String, oldId As String, after As String)
        Dim start = after = "" OrElse after = "background" OrElse after = "prowlarr"
        Try
            Using p = Process.GetProcessById(Integer.Parse(oldId))
                p.WaitForExit(30000)
            End Using
        Catch ex As ArgumentException
        End Try
        ' While files change places, the program must not start. Whoever opens it now gets it right afterwards.
        Dim held As Mutex = Nothing, ask As EventWaitHandle = Nothing
        Try
            Dim mine As Boolean, k = MarkOf(target.TrimEnd("\"c) & "\")
            held = New Mutex(True, "Global\CineScout-" & k, mine)
            ask = New EventWaitHandle(False, EventResetMode.AutoReset, "Global\CineScout-show-" & k)
        Catch ex As Exception When TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is IOException
        End Try
        Try
            Updater.Replace(AppContext.BaseDirectory, target)
            WithWindows.NoteVersion(target, Current.ToString(3))
        Catch ex As Exception
            Environment.ExitCode = 1
            If start Then MessageBox.Show("CineScout: " & ex.Message & vbCrLf & "https://github.com/" & Updater.Repo & "/releases", "CineScout", MessageBoxButtons.OK, MessageBoxIcon.Error)
        End Try
        Dim wanted = ask IsNot Nothing AndAlso ask.WaitOne(0)
        held?.Dispose() : ask?.Dispose()
        If start OrElse wanted Then Process.Start(New ProcessStartInfo(Path.Combine(target, "CineScout.exe")) With {.UseShellExecute = False, .WorkingDirectory = target, .Arguments = If(wanted OrElse after = "", "", "--" & If(after = "prowlarr", after, "background"))})?.Dispose()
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
        Dim text = "", good = False
        Try
            Using f As New PlayerForm(New MediaItem With {.Title = "Test"}, New Release(), Nothing, New Settings())
                f.Show() : f.Activate()
                Cursor.Position = f.PointToScreen(New Point(200, 200))
                f.PlayFile(Path.GetFullPath(video))
                For i = 1 To 200
                    Pump(100)
                    If f.Report().Time > 500 Then Exit For
                Next
                Pump(4000)
                Dim still = f.Report()
                Snap(f, report & "-hidden.png")
                Cursor.Position = f.PointToScreen(New Point(260, 260))
                Pump(500)
                Dim moved = f.Report()
                Snap(f, report & "-shown.png")
                text = $"time={still.Time} hidden={Not still.Bar} back={moved.Bar} bar={moved.BarHeight} video={moved.Video} window={moved.Inside}"
                good = still.Time > 1200 AndAlso Not still.Bar AndAlso moved.Bar AndAlso moved.BarHeight < 160 AndAlso still.Video = still.Inside AndAlso moved.Video = still.Video
                f.Close()
                Pump(3000)
            End Using
        Catch ex As Exception
            text &= " " & ex.ToString() : good = False
        End Try
        File.WriteAllText(report, text)
        Return If(good, 0, 1)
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
            Dim before As New List(Of ContinueEntry) From {
                New ContinueEntry With {.Item = Library.Copy(s.Items(1)), .At = 2900, .Length = 5760, .[When] = Date.UtcNow},
                New ContinueEntry With {.Item = Library.Copy(s.Items(4), 1, 4), .[When] = Date.UtcNow.AddDays(-1)},
                New ContinueEntry With {.Item = Library.Copy(s.Items(6)), .At = 1300, .Length = 4600, .[When] = Date.UtcNow.AddDays(-2)}}
            Using f As New MainForm(New Settings With {.Discover = True, .Continues = before})
                f.DemoMode() : f.Show() : Pump(500) : f.Demo(found, Conn, wall) : f.DemoNet() : Pump(300) : Snap(f, Path.Combine(dir, "discover-" & tag & ".png"))
            End Using
            ' the pages of one title, with invented texts and drawn pictures
            Dim info As New TitleInfo With {.Description = about, .Rating = "8.3", .Year = "1927", .Runtime = "153 min", .Genres = If(el, "Δράμα, Φαντασίας", "Drama, Sci-Fi"), .Cast = "Brigitte Helm, Alfred Abel, Gustav Fröhlich, Rudolf Klein-Rogge", .Director = "Fritz Lang", .Writer = "Thea von Harbou", .Country = "Germany"}
            info.Trailers.Add(New TitleTrailer With {.Id = "demo", .Name = "Trailer"})
            info.Reviews.Add(New TitleReview With {.Author = "Example A", .Rating = 9, .Written = "2026-11-02", .Text = If(el, "Παράδειγμα κριτικής. Οι εικόνες της πόλης εντυπωσιάζουν ακόμα, σχεδόν έναν αιώνα μετά.", "A sample review. The pictures of the city still impress, almost a century later.")})
            info.Reviews.Add(New TitleReview With {.Author = "Example B", .Rating = 7, .Written = "2026-08-19", .Text = If(el, "Άλλο ένα παράδειγμα. Αργή στην αρχή, αλλά το τέλος αξίζει την αναμονή.", "Another sample. Slow at first, but the ending is worth the wait.")})
            Dim scenes As New List(Of Bitmap)
            For i = 0 To 8
                info.Pictures.Add(New TitlePicture With {.Small = "demo" & i, .Large = "demo" & i})
                scenes.Add(Scene(i))
            Next
            For pg = 0 To 3
                Using f As New MainForm(New Settings With {.Discover = True})
                    f.DemoMode() : f.Show() : Pump(400) : f.Demo(found, Conn, wall) : f.DemoNet()
                    If pg = 0 Then
                        f.DemoWall()
                    Else
                        f.DemoInfo(it, info, pg, Scene(20, 200, 300), Scene(3, 960, 540)) : f.DemoThumbs(info, scenes)
                    End If
                    Pump(300) : Snap(f, Path.Combine(dir, {"wall-", "details-", "images-", "reviews-"}(pg) & tag & ".png"))
                End Using
            Next
            it.ImdbId = ""
            Using f As New MainForm(New Settings With {.Discover = True})
                f.DemoMode() : f.Show() : Pump(200) : f.DemoLoading() : Pump(200) : Snap(f, Path.Combine(dir, "loading-" & tag & ".png"))
            End Using
            Using f As New MainForm(New Settings With {.Discover = True})
                f.DemoMode() : f.Show() : Pump(200) : f.DemoTerms() : Pump(200) : Snap(f, Path.Combine(dir, "terms-" & tag & ".png"))
            End Using
            Using f As New MainForm(New Settings With {.Items = s.Items, .Discover = False})
                f.DemoMode() : f.Show() : Pump(500) : f.Demo(found, Conn, Nothing) : Pump(300) : Snap(f, Path.Combine(dir, "main-" & tag & ".png"))
            End Using
            ' The same list for a film that is still only in cinemas.
            Using f As New MainForm(New Settings With {.Items = s.Items, .Discover = False})
                info.OnlyCinema = True
                f.DemoMode() : f.Show() : Pump(500) : f.Demo(found, Conn, Nothing) : f.DemoMarks(info) : Pump(300) : Snap(f, Path.Combine(dir, "marks-" & tag & ".png"))
                info.OnlyCinema = False
            End Using
            Dim show = s.Items(4)
            Using f As New MainForm(New Settings With {.Items = s.Items, .Discover = False})
                Dim eps As New List(Of EpisodeInfo)
                Dim names = If(el, {"Η ενέδρα", "Το άσπρο άλογο", "Ο κρυμμένος θησαυρός", "Οι δύο ξένοι", "Η γέφυρα", "Το παλιό ορυχείο", "Ο σερίφης", "Η επιστροφή"}, {"The ambush", "The white horse", "The hidden treasure", "Two strangers", "The bridge", "The old mine", "The sheriff", "The return"})
                For n2 = 1 To 3
                    For k = 1 To names.Length
                        eps.Add(New EpisodeInfo With {.Season = n2, .Number = k, .Title = names(k - 1), .Aired = New Date(1948 + n2, 9, 15).AddDays(7 * k)})
                    Next
                Next
                Dim hit As New List(Of Release)
                For Each x In {("The.Lone.Ranger.S01E03.1080p.Restored", 1.9, 41), ("The.Lone.Ranger.S01E03.DVDRip.x264", 0.4, 63), ("The.Lone.Ranger.S01.COMPLETE.DVDRip", 11.2, 28)}
                    hit.Add(New Release With {.Title = x.Item1, .Size = CLng(x.Item2 * 1073741824), .Seeders = x.Item3, .Indexer = "Indexer A", .AgeDays = 90, .Match = Matcher.Score(show, x.Item1)})
                Next
                f.DemoMode() : f.Show() : Pump(500) : f.Demo(New Dictionary(Of MediaItem, List(Of Release)) From {{show, hit}}, Conn, Nothing) : f.DemoSeries(show, eps, 2) : Pump(300) : Snap(f, Path.Combine(dir, "series-" & tag & ".png"))
                f.Size = f.MinimumSize : Pump(300) : Snap(f, Path.Combine(dir, "small-" & tag & ".png"))
            End Using
            Using b As New Bitmap(1280, 720), g = Graphics.FromImage(b), f As New PlayerForm(it, best(0), Nothing, New Settings())
                g.Clear(Color.FromArgb(24, 34, 46)) : g.DrawImage(Ui.Picture(), 440, 130, 400, 400)
                f.Show() : f.Demo(b) : Pump(300) : Snap(f, Path.Combine(dir, "player-" & tag & ".png"))
                f.DemoFake() : Pump(200) : Snap(f, Path.Combine(dir, "fake-" & tag & ".png"))
            End Using
            Using f As New ServerForm(New Settings(), New PortableServer(Path.Combine(dir, "none")), Sub(w) Return)
                f.Show() : Pump(300) : f.Demo() : Pump(200) : Snap(f, Path.Combine(dir, "server-" & tag & ".png"))
            End Using
            Using f As New MainForm(New Settings With {.Discover = False, .Net = NetMode.WireGuard})
                f.DemoMode() : f.Show() : Pump(300) : f.Demo(found, Conn, Nothing) : f.DemoNet() : f.DemoDownloads(DemoDownloads(el)) : Pump(200) : Snap(f, Path.Combine(dir, "downloads-" & tag & ".png"))
            End Using
            Using f As New NetworkForm(New Settings(), Function() Task.CompletedTask)
                f.Show() : Pump(300) : f.Demo() : Pump(200) : Snap(f, Path.Combine(dir, "network-" & tag & ".png"))
            End Using
            Using f As New NetworkForm(New Settings With {.SrvNet = 2}, Function() Task.CompletedTask, True)
                f.Show() : Pump(300) : f.Demo() : Pump(200) : Snap(f, Path.Combine(dir, "network-prowlarr-" & tag & ".png"))
            End Using
            Using f As New OutsideForm(New Settings(), New PortableServer(Path.Combine(dir, "none")), Sub(w) Return)
                f.Demo() : f.Show() : Pump(300) : Snap(f, Path.Combine(dir, "outside-" & tag & ".png"))
            End Using
            Using f As New ServerForm(New Settings With {.ServerOnly = True, .WithWindows = 2}, New PortableServer(Path.Combine(dir, "none")), Sub(w) Return)
                f.Show() : Pump(300) : f.Demo() : Pump(200) : Snap(f, Path.Combine(dir, "server-only-" & tag & ".png"))
            End Using
            Using f As New SettingsForm(New Settings With {.Language = tag, .SyncOn = True}, Function() Task.CompletedTask)
                f.Show() : Pump(300) : Snap(f, Path.Combine(dir, "settings-" & tag & ".png"))
            End Using
            Using f As New GuideForm(Sub() Return)
                f.Show() : Pump(300) : Snap(f, Path.Combine(dir, "guide-" & tag & ".png"))
            End Using
            Using f As New InstallForm("192.168.1.10:9797")
                f.Show() : Pump(300) : Snap(f, Path.Combine(dir, "install-" & tag & ".png"))
            End Using
            Using f As New ConnectForm(Pairing.Create("http://192.168.1.10:9696", "example"), "192.168.1.10", True, Nothing)
                f.Show() : f.Demo() : Pump(300) : Snap(f, Path.Combine(dir, "phone-" & tag & ".png"))
            End Using
        Next
    End Sub

    ''' <summary>A drawn skyline, so that no picture of a real film is needed.</summary>
    Friend Function Scene(n As Integer, Optional w As Integer = 480, Optional h As Integer = 270) As Bitmap
        Dim b As New Bitmap(w, h), rnd As New Random(n + 7), hue = {Color.FromArgb(214, 140, 84), Color.FromArgb(74, 132, 158), Color.FromArgb(150, 96, 140), Color.FromArgb(96, 146, 110)}(n Mod 4)
        Using g = Graphics.FromImage(b), sky As New Drawing2D.LinearGradientBrush(New Rectangle(0, 0, w, h), Look.Mix(hue, Color.Black, 0.55), hue, 90)
            g.FillRectangle(sky, 0, 0, w, h)
            g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
            Using m As New SolidBrush(Color.FromArgb(230, 250, 236, 200))
                g.FillEllipse(m, CInt(w * (0.15 + rnd.NextDouble() * 0.6)), CInt(h * 0.16), h \ 6, h \ 6)
            End Using
            For layer = 0 To 2
                Using c As New SolidBrush(Look.Mix(hue, Color.FromArgb(12, 17, 24), 0.55 + layer * 0.18))
                    Dim x = -10
                    While x < w
                        Dim bw = rnd.Next(w \ 26, w \ 9), bh = CInt(h * (0.62 - layer * 0.14) * (0.45 + rnd.NextDouble() * 0.55))
                        g.FillRectangle(c, x, h - bh, bw, bh) : x += bw + 2
                    End While
                End Using
            Next
        End Using
        Return b
    End Function

    Private Function DemoDownloads(el As Boolean) As DownloadManager
        Dim show = Function(t As String, s As DownloadState, size As Double, part As Double, speed As Double) New DownloadItem With {
            .Id = "demo" & t.Length, .Item = ListParser.Parse(t)(0), .State = s, .Size = CLng(size * 1073741824), .Have = CLng(size * part * 1073741824), .Speed = CLng(speed * 1048576), .SubtitleTries = 6,
            .Seen = If(speed > 0, "203.0.113.24", ""), .SeenBy = 17, .Peers = 23}
        Dim l As New List(Of DownloadItem) From {show("Nosferatu (1922)", DownloadState.Waiting, 0, 0, 0), show("The Lone Ranger S01E03", DownloadState.Finding, 0, 0, 0), show("Metropolis (1927)", DownloadState.Loading, 9.8, 0.62, 6.4),
            show("The General (1926)", DownloadState.Paused, 4.1, 0.27, 0), show("Night of the Living Dead (1968)", DownloadState.Done, 5.5, 1, 0)}
        l(4).Subtitles.AddRange({"a.el.srt", "a.en.srt"})
        Return New DownloadManager(l, "")
    End Function

    ''' <summary>Used by the automatic check, next to a program that behaves like a Chromecast.</summary>
    Private Function CastSelfTest(video As String, report As String, address As String) As Integer
        Dim text = ""
        DebugLog.Folder = Path.Combine(Settings.DataDir, "logs")
        Try
            Using f As New PlayerForm(New MediaItem With {.Title = "Test"}, New Release(), Nothing, New Settings())
                Dim engine = Task.Run(Function() NetEngine.StartAsync(NetMode.Direct, "", "", Path.Combine(Settings.DataDir, "stream"), False))
                engine.Wait(20000)
                f.Show()
                f.PlayFile(Path.GetFullPath(video))
                For i = 1 To 200
                    Pump(100)
                    If f.Report().Time > 500 Then Exit For
                Next
                Dim t = f.CastTest(30, address)
                While Not t.IsCompleted
                    Pump(100)
                End While
                text = t.Result
                f.Close()
                Pump(3000)
                Task.Run(Function() NetEngine.StopAsync()).Wait(8000)
            End Using
        Catch ex As Exception
            text = ex.ToString()
        End Try
        File.WriteAllText(report, text)
        Return If(text.StartsWith("tv=", StringComparison.Ordinal), 0, 1)
    End Function

    <System.Runtime.InteropServices.DllImport("user32.dll")>
    Private Function AllowSetForegroundWindow(id As Integer) As Boolean
    End Function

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
