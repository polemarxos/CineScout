Imports System.Drawing.Imaging
Imports System.Globalization

Public Module Program
    Public Property Restart As Boolean

    <STAThread>
    Public Sub Main(args As String())
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2)
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        If args.Length >= 2 AndAlso args(0) = "--screenshots" Then Screenshots(args(1)) : Return
        Dim mine As Boolean
        Using m As New Mutex(True, "CineScout-" & Convert.ToHexString(Security.Cryptography.SHA256.HashData(Text.Encoding.UTF8.GetBytes(AppContext.BaseDirectory.ToLowerInvariant()))).Substring(0, 16), mine)
            If Not mine Then Return
            Do
                Restart = False
                Dim s = Settings.Load()
                Ui.Greek = If(s.Language <> "", s.Language, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) = "el"
                Using f As New MainForm(s)
                    Application.Run(f)
                End Using
            Loop While Restart
        End Using
    End Sub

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
            Using f As New MainForm(New Settings With {.Items = s.Items, .Url = ""})
                f.Show() : Pump(600)
                f.Demo(New Dictionary(Of MediaItem, List(Of Release)) From {{it, list.OrderByDescending(Function(r) Matcher.Rank(r, 1080)).ToList()}}, "Prowlarr 3.2.1.5871 · 5 indexers")
                Pump(300) : Snap(f, Path.Combine(dir, "main-" & tag & ".png"))
            End Using
            Using f As New MainForm(New Settings())
                f.Show() : Pump(500) : Snap(f, Path.Combine(dir, "empty-" & tag & ".png"))
            End Using
            Using f As New ServerForm(New Settings(), New PortableServer(Path.Combine(dir, "none")))
                f.Show() : Pump(300) : f.Demo() : Pump(200) : Snap(f, Path.Combine(dir, "server-" & tag & ".png"))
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
