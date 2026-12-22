''' <summary>Downloads that are kept, and the menu with the rarer choices.</summary>
Partial Public Class MainForm
    Private _down As DownloadManager
    Private pDowns As DownloadsPage
    Private bDowns As NavButton
    Private bMore As Button
    Private WithEvents DownTimer As New System.Windows.Forms.Timer With {.Interval = 1000}

    Private Sub MakeDownloads()
        _down = New DownloadManager(_set.Downloads, Path.Combine(Settings.DataDir, "torrents"))
        bDowns = New NavButton(L("Downloads", "Λήψεις"), ChrW(&HE896), Sub() ShowDownloads())
        pDowns = New DownloadsPage(_set, _down, AddressOf PlayDownload) With {.Visible = False}
        bMore = Ui.Btn(L("More…", "Άλλα…"), AddressOf MoreClick)
        AddHandler _down.Changed, Sub() If Not _closing AndAlso Not _demo Then SaveNow()
        AddHandler _down.Finished, Sub(d)
                                       Dim it = _set.Items.FirstOrDefault(Function(x) x.Key() = d.Item.Key())
                                       If it IsNot Nothing Then it.Status = ItemStatus.Ready : Repaint(it)
                                       Say(L("Downloaded: ", "Κατέβηκε: ") & d.Item.Display())
                                   End Sub
    End Sub

    Private Async Sub DownTimer_Tick(o As Object, e As EventArgs) Handles DownTimer.Tick
        If _closing OrElse _demo Then Return
        Await _down.TickAsync()
        If _closing Then Return
        NoteDownloads()
        Dim busy = _down.Items.Where(Function(d) d.Active).ToList()
        Dim t = L("Downloads", "Λήψεις") & If(busy.Count = 0, "", $" ({busy.Count} · {CInt(Math.Floor(busy.Average(Function(d) d.Percent)))}%)")
        If bDowns.Text <> t Then bDowns.Text = t
        If busy.Any(Function(d) d.Speed > 0) Then Ui.StayAwake(False)
        If _page = 2 Then pDowns.Fill()
        If (_page = 2 OrElse busy.Count > 0) AndAlso Date.UtcNow >= _ipNext Then Await LookAtAddress()
    End Sub

    Private _ipNext As Date

    ''' <summary>Which address the world sees, asked through the same way that the torrents take.</summary>
    Private Async Function LookAtAddress() As Task
        _ipNext = Date.UtcNow.AddSeconds(30)
        Dim way = If(_set.Net = NetMode.WireGuard, "WireGuard", If(_set.Net = NetMode.Direct, "", _set.NetCard)), ip = ""
        Try
            ip = Await NetEngine.CheckAsync()
        Catch ex As Exception When TypeOf ex Is NetException OrElse TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException
            _ipNext = Date.UtcNow.AddSeconds(8)
        End Try
        If _closing Then Return
        If pDowns.Address <> ip OrElse pDowns.Way <> way Then DebugLog.Write("download", $"seen from outside as {If(ip = "", "(no answer)", ip)} through {If(way = "", "the normal connection", way)}")
        pDowns.Way = way : pDowns.Address = ip : pDowns.Asked = True
        pDowns.Fill()
    End Function

    Private Sub ShowDownloads()
        GoTo2(2)
    End Sub

    Friend Sub DemoDownloads(man As DownloadManager)
        GoTo2(2) : pDowns.Demo(man)
    End Sub

    Private Async Sub PlayDownload(d As DownloadItem)
        Await PlayAsync(Me, d.Item, d.Release, Nothing, d.File, d.Subtitles)
    End Sub

    ''' <summary>Said once: how torrents work when no VPN is chosen.</summary>
    Private Function Agreed() As Boolean
        If _set.Net <> NetMode.Direct OrElse _set.StreamNoticeSeen Then Return True
        Dim t = L("Torrents connect this computer straight to other people. They can see your IP address, and parts of the video are sent to them. To hide it, choose your VPN or a WireGuard configuration in Network. Take only what you have the right to.",
                  "Με τα torrent ο υπολογιστής συνδέεται απευθείας με άλλους. Βλέπουν τη διεύθυνση IP σου και τους στέλνονται κομμάτια του βίντεο. Για να κρύβεται, διάλεξε το VPN σου ή ρύθμιση WireGuard στο «Δίκτυο». Παίρνε μόνο ό,τι έχεις δικαίωμα.")
        If MessageBox.Show(Me, t & vbCrLf & vbCrLf & L("Continue?", "Συνέχεια;"), "CineScout", MessageBoxButtons.YesNo, MessageBoxIcon.Information) <> DialogResult.Yes Then Return False
        _set.StreamNoticeSeen = True
        Return True
    End Function

    Private Async Sub DownloadClick(o As Object, e As EventArgs)
        Dim it = Current, rel = Chosen
        If rel Is Nothing Then Return
        ' Usenet needs a program of its own, which Prowlarr knows.
        If rel.Protocol <> "torrent" Then SendClick(o, e) : Return
        If it.Kind = MediaKind.Series AndAlso (it.Season = 0 OrElse it.Episode = 0) Then Say(L("Choose an episode first.", "Διάλεξε πρώτα επεισόδιο."), True) : Return
        If _down.Find(it) IsNot Nothing Then Say(L("Already in Downloads: ", "Υπάρχει ήδη στις Λήψεις: ") & it.Display()) : ShowDownloads() : Return
        If Not Agreed() Then Return
        Await WithRelease(Async Function(r)
                              Dim t = Await _client.ResolveAsync(r, _cts.Token)
                              _down.Add(it, r.Title, t, DownloadsPage.Root(_set))
                              it.Status = ItemStatus.Sent
                              Return L("Downloading, with subtitles: ", "Κατεβαίνει, μαζί με υπότιτλους: ") & it.Display()
                          End Function)
    End Sub

    Private Sub MoreClick(o As Object, e As EventArgs)
        Dim r = Chosen
        If r Is Nothing Then Return
        Dim m = Ui.Menu()
        m.Items.Add(L("Send to Prowlarr's download client", "Αποστολή στο πρόγραμμα λήψης του Prowlarr"), Nothing, AddressOf SendClick)
        m.Items.Add(L("Open in my torrent app", "Άνοιγμα στην εφαρμογή torrent μου"), Nothing, AddressOf OpenClick)
        m.Items.Add(L("Copy the link", "Αντιγραφή συνδέσμου"), Nothing, AddressOf CopyClick)
        m.Items.Add(L("Open its web page", "Άνοιγμα της ιστοσελίδας του"), Nothing, AddressOf PageClick).Enabled = r.InfoUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
        m.Show(bMore, 0, -m.PreferredSize.Height)
    End Sub
End Class
