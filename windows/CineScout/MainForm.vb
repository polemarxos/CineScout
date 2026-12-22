Imports System.ComponentModel

Partial Public Class MainForm
    Inherits Form

    Private ReadOnly _set As Settings
    Private ReadOnly _server As New PortableServer(Path.Combine(AppContext.BaseDirectory, "tools"))
    Private ReadOnly _cache As New Dictionary(Of String, List(Of Release))
    Private _client As ProwlarrClient
    Private _cts As CancellationTokenSource
    Private _closing As Boolean
    Private _loading As Boolean

    Private ReadOnly gList As DataGridView = Ui.Grid(), gRes As DataGridView = Ui.Grid()
    Private ReadOnly lTitle As Label = Ui.Lbl("", size:=15, bold:=True), lConn As Label = Ui.Lbl("", Ui.Dim2), lStatus As Label = Ui.Lbl("", Ui.Dim2)
    Private ReadOnly lSeason As Label = Ui.Lbl(""), lEpisode As Label = Ui.Lbl(""), lEmpty As Label = Ui.Lbl("", Ui.Dim2, 11)
    Private ReadOnly tFilter As TextBox = Ui.Txt(200)
    Private ReadOnly nSeason As New NumericUpDown With {.Maximum = 99, .Width = 60, .BackColor = Ui.Field, .ForeColor = Ui.Fore, .Margin = New Padding(0, 4, 12, 8)}
    Private ReadOnly nEpisode As New NumericUpDown With {.Maximum = 999, .Width = 66, .BackColor = Ui.Field, .ForeColor = Ui.Fore, .Margin = New Padding(0, 4, 12, 8)}
    Private ReadOnly cQuality As ComboBox
    Private ReadOnly cMatch As CheckBox
    Private ReadOnly bLoad, bAdd, bRemove, bAll, bServer, bNet, bLang, bSearch, bGrab As Button
    Private ReadOnly bar As New ProgressBar With {.Width = 180, .Height = 8, .Visible = False, .Margin = New Padding(8, 12, 0, 0)}

    Public Sub New(s As Settings)
        _set = s
        Ui.Dress(Me)
        Text = "CineScout"
        MinimumSize = New Size(1060, 640) : ClientSize = New Size(1320, 800)
        StartPosition = FormStartPosition.CenterScreen : AllowDrop = True : KeyPreview = True

        cQuality = Ui.Combo(120, L("Any quality", "Όλες"), "4K", "1080p", "720p")
        cQuality.SelectedIndex = Math.Max(0, Array.IndexOf({0, 2160, 1080, 720}, s.Quality))
        cMatch = Ui.Chk(L("Only the right title", "Μόνο ο σωστός τίτλος"), s.OnlyMatching)
        bLoad = Ui.Btn(L("Load…", "Φόρτωση…"), AddressOf LoadClick, True)
        bAdd = Ui.Btn(L("Add…", "Προσθήκη…"), AddressOf AddClick)
        bRemove = Ui.Btn(L("Remove", "Αφαίρεση"), AddressOf RemoveClick)
        bAll = Ui.Btn(L("Search all", "Αναζήτηση όλων"), AddressOf AllClick)
        bServer = New NavButton(L("Server", "Διακομιστής"), ChrW(&HE968), AddressOf ServerClick)
        bUpdate = Ui.Btn("", AddressOf UpdateClick, True) : bUpdate.Visible = False
        AddHandler lVersion.LinkClicked, AddressOf VersionClick
        bNet = New NavButton(L("Network", "Δίκτυο"), ChrW(&HE774), AddressOf NetClick)
        bLang = New NavButton(L("Settings", "Ρυθμίσεις"), ChrW(&HE713), AddressOf SettingsClick)
        bSearch = Ui.Btn(L("Search", "Αναζήτηση"), AddressOf SearchClick, True)
        bGrab = Ui.Btn(L("Download", "Λήψη"), AddressOf DownloadClick)
        MakeDownloads()
        MakeWatch()
        MakeDiscover()
        MakeEpisodes()
        lSeason.Text = L("Season", "Σεζόν") : lEpisode.Text = L("Episode", "Επεισόδιο")
        tFilter.PlaceholderText = L("Filter the list", "Φίλτρο λίστας")
        nSeason.AccessibleName = lSeason.Text : nEpisode.AccessibleName = lEpisode.Text

        Ui.Col(gList, L("Title", "Τίτλος"), 100) : Ui.Col(gList, L("Year", "Έτος"), 0) : Ui.Col(gList, L("Status", "Κατάσταση"), 0)
        Ui.Col(gRes, L("Quality", "Ποιότητα"), 0) : Ui.Col(gRes, L("Release", "Έκδοση"), 100) : Ui.Col(gRes, L("Size", "Μέγεθος"), 0, True)
        Ui.Col(gRes, "Seeds", 0, True) : Ui.Col(gRes, "Indexer", 0) : Ui.Col(gRes, L("Days", "Ημέρες"), 0, True)

        Dim left As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3}
        left.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : left.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : left.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        left.Controls.Add(Ui.Flow(bLoad, bAdd, bRemove, bAll), 0, 0)
        Dim filter As New RoundBox(tFilter) With {.Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 0, 10)}
        left.Controls.Add(filter, 0, 1) : left.Controls.Add(gList, 0, 2)

        Dim watch As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 4, .Margin = New Padding(0)}
        For Each r In {SizeType.AutoSize, SizeType.Percent, SizeType.Percent, SizeType.AutoSize}
            watch.RowStyles.Add(New RowStyle(r, 100))
        Next
        watch.Controls.Add(Ui.Flow(lSeason, cSeason, nSeason, lEpisode, nEpisode, cQuality, bSearch, bSeason, cMatch), 0, 0)
        Dim host As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 0, 8), .BackColor = Ui.Panel}
        lEmpty.AutoSize = False : lEmpty.Dock = DockStyle.Fill : lEmpty.TextAlign = ContentAlignment.MiddleCenter : lEmpty.BackColor = Ui.Panel : lEmpty.Padding = New Padding(40)
        host.Controls.Add(lEmpty) : host.Controls.Add(gRes)
        watch.Controls.Add(gEp, 0, 1) : watch.Controls.Add(host, 0, 2)
        watch.Controls.Add(Ui.Flow(bWatch, bGrab, bMore), 0, 3)

        body = New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 1, .Margin = New Padding(0)}
        body.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100)) : body.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 0))
        body.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        body.Controls.Add(Side(left), 0, 0) : body.Controls.Add(MakeTitle(watch), 1, 0)

        Dim foot = Ui.Flow(lStatus, bar) : foot.WrapContents = False : foot.Padding = New Padding(16, 0, 14, 6)
        Dim page As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 2, .Margin = New Padding(0)}
        page.RowStyles.Add(New RowStyle(SizeType.Percent, 100)) : page.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        page.Controls.Add(body, 0, 0) : page.Controls.Add(foot, 0, 1)
        Dim root As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 1}
        root.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 206)) : root.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        root.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        root.Controls.Add(Menu2(), 0, 0) : root.Controls.Add(page, 1, 0)
        Controls.Add(root)

        AddHandler tFilter.TextChanged, Sub() FillList(Current)
        AddHandler gList.SelectionChanged, Sub() If Not _loading Then ShowItem()
        AddHandler gList.CellDoubleClick, Sub(o, e) If e.RowIndex >= 0 Then SearchClick(o, e)
        AddHandler gRes.SelectionChanged, Sub() Buttons()
        AddHandler gRes.CellDoubleClick, Sub(o, e) If e.RowIndex >= 0 Then WatchClick(o, e)
        AddHandler cQuality.SelectedIndexChanged, Sub()
                                                      _set.Quality = {0, 2160, 1080, 720}(cQuality.SelectedIndex)
                                                      For Each found In _cache.Values
                                                          found.Sort(Function(a, b) Matcher.Rank(b, _set.Quality).CompareTo(Matcher.Rank(a, _set.Quality)))
                                                      Next
                                                      FillResults()
                                                  End Sub
        AddHandler cMatch.CheckedChanged, Sub()
                                              _set.OnlyMatching = cMatch.Checked
                                              FillResults()
                                          End Sub
        AddHandler nSeason.ValueChanged, AddressOf EpisodeChanged
        AddHandler nEpisode.ValueChanged, AddressOf EpisodeChanged
        AddHandler DragEnter, Sub(o, e) If e.Data.GetDataPresent(DataFormats.FileDrop) Then e.Effect = DragDropEffects.Copy
        AddHandler DragDrop, Sub(o, e) LoadFiles(CType(e.Data.GetData(DataFormats.FileDrop), String()))
        AddHandler KeyDown, Sub(o, e)
                                If e.KeyCode = Keys.F5 Then SearchClick(o, e)
                                If e.KeyCode = Keys.Delete AndAlso gList.Focused Then RemoveClick(o, e)
                            End Sub
        Catalog.SubtitleLanguages = s.Languages()
        FillList(Nothing)
        ShowTab(s.Discover)
        ShowStrip()
        Say(L("Ready", "Έτοιμο"))
    End Sub

    ''' <summary>The side menu: where to go on top, the machinery and its state at the bottom.</summary>
    Private Function Menu2() As TableLayoutPanel
        Dim pic As New PictureBox With {.Image = Ui.Picture(), .SizeMode = PictureBoxSizeMode.Zoom, .Size = New Size(42, 42), .Margin = New Padding(4, 0, 6, 0)}
        Dim name = Ui.Lbl("CineScout", size:=13, bold:=True) : name.Margin = New Padding(0, 9, 0, 0)
        Dim head = Ui.Flow(pic, name) : head.WrapContents = False : head.Margin = New Padding(0, 0, 0, 16)
        lConn.MaximumSize = New Size(178, 0) : lNet.MaximumSize = New Size(178, 0) : lConn.Margin = New Padding(6, 8, 0, 0) : lNet.Margin = New Padding(6, 4, 0, 0)
        lConn.Font = New Font(lConn.Font.FontFamily, 8.75F) : lNet.Font = lConn.Font : lVersion.Font = lConn.Font : lVersion.Margin = New Padding(3, 8, 0, 0)
        bUpdate.Margin = New Padding(4, 8, 0, 0)
        Dim t = Ui.Stack(head, bTabFind, bTabList, bDowns, New Panel With {.Height = 1, .Dock = DockStyle.Fill, .Margin = New Padding(0)}, bServer, bNet, bLang, lConn, lNet, bUpdate, lVersion)
        t.AutoSize = False : t.BackColor = Ui.Panel : t.Padding = New Padding(10, 16, 10, 12)
        t.RowStyles(4) = New RowStyle(SizeType.Percent, 100)
        Return t
    End Function

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        If Not _demo Then Await BeginAsync()
    End Sub

    Private Async Function BeginAsync() As Task
        If _begun Then Return
        _begun = True
        MakeTray() : WithWindows.Repair(_set.WithWindows)
        If Not _set.ServerOnly Then DownTimer.Start()
        If ServesHome() AndAlso Not Alone Then Await Firewall.OfferAsync(Me, _set)
        If _closing Then Return
        SaveNow() : StartSync()
        If WantsServer() Then lConn.Text = SetupText()
        Await StartNetAsync(True)
        If _closing Then Return
        Await StartServerNetAsync(True)
        If _closing Then Return
        If Not _set.ServerOnly Then _shop = LoadCatalog(True)
        If WantsServer() Then
            Await SetUpServerAsync()
            If _closing Then Return
            StartSync()
        End If
        Await ConnectAsync()
        If _shop IsNot Nothing Then Await _shop
        If Not _closing Then Await LookForUpdate(False)
    End Function

    Private _shop As Task

    Private _connecting As Boolean

    Private Async Function ConnectAsync(Optional quiet As Boolean = False) As Task
        If quiet AndAlso _connecting Then Return
        While _connecting
            Await Task.Delay(100)
        End While
        _connecting = True
        _client?.Dispose() : _client = Nothing
        If quiet Then Buttons() Else lConn.ForeColor = Ui.Dim2
        Try
            If _set.UsePortable AndAlso _server.IsInstalled Then
                _server.WantLan = _set.LanOn : _server.WantDebug = _set.DebugLog
                Await _server.SettleAsync()
                If (_set.StartServer OrElse _set.ServerOnly) AndAlso Not _server.UserStopped AndAlso Not Await _server.IsRunningAsync() Then
                    lConn.Text = L("Starting Prowlarr…", "Ξεκινά το Prowlarr…")
                    Await _server.StartAsync(CancellationToken.None)
                End If
                _set.Url = _server.LocalUrl : _set.ApiKey = _server.ApiKey
                Await ApplyProxyAsync()
                If Await _server.IsRunningAsync() Then Await KnowLoginAsync()
            End If
            If _set.Url = "" Then
                lConn.ForeColor = Ui.Tan
                lConn.Text = If(_setupProblem <> "", L("Prowlarr could not be set up, CineScout tries again by itself. ", "Το Prowlarr δεν στήθηκε, το CineScout ξαναπροσπαθεί μόνο του. ") & _setupProblem, L("No server yet. Press Server to set one up.", "Δεν έχει οριστεί διακομιστής. Πάτησε «Διακομιστής»."))
            Else
                Dim c As New ProwlarrClient(_set.Url, _set.ApiKey)
                Using cts As New CancellationTokenSource(15000)
                    Dim v = Await c.VersionAsync(cts.Token)
                    Dim n = Await c.CountAsync("indexer", cts.Token)
                    If _closing Then c.Dispose() : Return
                    _client = c
                    lConn.ForeColor = If(n = 0, Ui.Tan, Ui.Good)
                    lConn.Text = $"Prowlarr {v} · " & If(n = 0, L("no indexers yet: add some in Prowlarr", "χωρίς indexers: πρόσθεσε μέσα στο Prowlarr"), n & " indexers") & If(ServesHome() AndAlso Home.Address() <> "", " · " & Home.Address() & ":" & _server.Port, "")
                End Using
            End If
        Catch ex As Exception
            If _closing Then Return
            lConn.ForeColor = Ui.Bad : lConn.Text = Ui.Explain(ex)
        Finally
            _connecting = False
        End Try
        DebugLog.Write("prowlarr", lConn.Text)
        If Not quiet OrElse _client IsNot Nothing Then ShowItem()
    End Function

    Private ReadOnly Property Current As MediaItem
        Get
            Return If(_discover, _picked, TryCast(gList.CurrentRow?.Tag, MediaItem))
        End Get
    End Property

    Private ReadOnly Property Chosen As Release
        Get
            Return TryCast(gRes.CurrentRow?.Tag, Release)
        End Get
    End Property

    Private Sub Say(t As String, Optional isError As Boolean = False)
        lStatus.ForeColor = If(isError, Ui.Bad, Ui.Dim2) : lStatus.Text = t
        DebugLog.Write(If(isError, "told, error", "told"), t)
    End Sub

    Private Shared Function StatusText(s As ItemStatus) As String
        Select Case s
            Case ItemStatus.Found : Return L("Found", "Βρέθηκε")
            Case ItemStatus.NotFound : Return L("Not found", "Δεν βρέθηκε")
            Case ItemStatus.Sent : Return L("Sent", "Στάλθηκε")
            Case ItemStatus.Ready : Return L("Downloaded", "Κατέβηκε")
            Case ItemStatus.Failed : Return L("Error", "Σφάλμα")
            Case Else : Return "–"
        End Select
    End Function

    Private Sub PaintRow(r As DataGridViewRow)
        Dim it = CType(r.Tag, MediaItem)
        r.Cells(0).Value = it.Title & If(it.Kind = MediaKind.Series, "  · " & If(it.Season > 0, it.EpisodeCode(), L("series", "σειρά")), "")
        r.Cells(1).Value = If(it.Year > 0, it.Year.ToString(), "")
        Dim fresh = it.Kind = MediaKind.Series AndAlso _news.Contains(Library.SeriesKey(it))
        r.Cells(2).Value = If(fresh, L("New episode", "Νέο επεισόδιο"), StatusText(it.Status))
        r.Cells(2).Style.ForeColor = If(it.Status = ItemStatus.Found OrElse it.Status = ItemStatus.Sent OrElse it.Status = ItemStatus.Ready, Ui.Good, If(it.Status = ItemStatus.Failed, Ui.Bad, Ui.Dim2))
    End Sub

    Private Sub FillList(keep As MediaItem)
        _loading = True
        Dim f = TextTools.Normalize(tFilter.Text)
        gList.Rows.Clear()
        For Each it In _set.Items
            If f <> "" AndAlso Not TextTools.Normalize(it.Title & " " & it.AltTitle).Contains(f) Then Continue For
            Dim r = gList.Rows(gList.Rows.Add())
            r.Tag = it : PaintRow(r)
            If it Is keep Then gList.CurrentCell = r.Cells(0)
        Next
        _loading = False
        If Not _discover Then ShowItem()
    End Sub

    Private Sub Repaint(it As MediaItem)
        For Each r As DataGridViewRow In gList.Rows
            If r.Tag Is it Then PaintRow(r)
        Next
    End Sub

    Private Sub ShowItem()
        Dim it = Current
        lTitle.Text = If(it IsNot Nothing, it.Display(), "")
        ShowAbout(it)
        Dim tv = it IsNot Nothing AndAlso it.Kind = MediaKind.Series
        ShowEpisodes(it)
        If tv Then
            _loading = True
            nSeason.Value = Math.Min(99, it.Season) : nEpisode.Value = Math.Min(999, it.Episode)
            _loading = False
        End If
        FillResults()
    End Sub

    Private Sub EpisodeChanged(o As Object, e As EventArgs)
        Dim it = Current
        If _loading OrElse it Is Nothing Then Return
        it.Season = CInt(nSeason.Value) : it.Episode = If(it.Season > 0, CInt(nEpisode.Value), 0)
        it.Status = ItemStatus.Waiting
        lTitle.Text = it.Display() : Repaint(it) : FillResults()
    End Sub

    Private Sub FillResults()
        gRes.Rows.Clear()
        Dim it = Current
        Dim list As List(Of Release) = Nothing
        Dim have = it IsNot Nothing AndAlso _cache.TryGetValue(it.Key(), list)
        Dim hidden = 0
        If have Then
            For Each x In list
                If _set.OnlyMatching AndAlso x.Match = 0 Then hidden += 1 : Continue For
                Dim r = gRes.Rows(gRes.Rows.Add(x.Quality, x.Title, TextTools.FormatSize(x.Size), If(x.Protocol = "torrent", x.Seeders.ToString(), "NZB"), x.Indexer, x.AgeDays.ToString()))
                r.Tag = x
                If x.Match < 2 Then r.DefaultCellStyle.ForeColor = Ui.Dim2
                r.Cells(3).Style.ForeColor = If(x.Protocol <> "torrent" OrElse x.Seeders >= 5, Ui.Good, If(x.Seeders = 0, Ui.Bad, Ui.Tan))
                If x.IsCam Then r.Cells(0).Style.ForeColor = Ui.Bad
            Next
        End If
        lEmpty.Visible = gRes.Rows.Count = 0
        gRes.Visible = gRes.Rows.Count > 0
        lEmpty.Text = If(_discover AndAlso it Is Nothing, L("Pick a poster to see where it can be found.", "Διάλεξε μια αφίσα για να δεις πού υπάρχει."), If(Not _discover AndAlso _set.Items.Count = 0,
            L("Load a list or drop a file here." & vbCrLf & "IMDb, Letterboxd and Trakt exports, CSV, or a text file with one title per line.",
              "Φόρτωσε μια λίστα ή σύρε εδώ ένα αρχείο." & vbCrLf & "Εξαγωγές από IMDb, Letterboxd και Trakt, CSV ή κείμενο με έναν τίτλο ανά γραμμή."),
            If(Not have, If(_client Is Nothing, L("Connect to Prowlarr first, from the Server button.", "Σύνδεσε πρώτα το Prowlarr από το «Διακομιστής»."), L("Press Search to look for this title.", "Πάτησε «Αναζήτηση» για αυτόν τον τίτλο.")),
            If(hidden > 0, L($"{hidden} results, but none is surely this title. Untick ""Only the right title"" to see them.", $"{hidden} αποτελέσματα, αλλά κανένα δεν είναι σίγουρα αυτός ο τίτλος. Ξετσέκαρε το «Μόνο ο σωστός τίτλος» για να τα δεις."),
            L("Nothing found on your indexers.", "Δεν βρέθηκε τίποτα στους indexers σου.")))))
        Buttons()
    End Sub

    Private Sub Buttons()
        Dim busy = _cts IsNot Nothing, r = Chosen
        bGrab.Enabled = r IsNot Nothing AndAlso _client IsNot Nothing AndAlso Not busy
        bWatch.Enabled = bGrab.Enabled AndAlso r.Protocol = "torrent"
        bKeep.Visible = _discover AndAlso Current IsNot Nothing
        bKeep.Enabled = bKeep.Visible AndAlso Not _set.Items.Contains(Current)
        bMore.Enabled = bGrab.Enabled
        bSearch.Enabled = Current IsNot Nothing AndAlso _client IsNot Nothing AndAlso Not busy
        bSeason.Enabled = bSearch.Enabled
        bAll.Enabled = busy OrElse (_set.Items.Count > 0 AndAlso _client IsNot Nothing)
        bAll.Text = If(busy, L("Stop", "Διακοπή"), L("Search all", "Αναζήτηση όλων"))
        bRemove.Enabled = Not _discover AndAlso Current IsNot Nothing AndAlso Not busy
        For Each c As Control In New Control() {bLoad, bAdd, bServer, bNet, bLang, nSeason, nEpisode, cSeason, gEp, tFilter, bTabFind, bTabList, grid}
            c.Enabled = Not busy
        Next
    End Sub

    Private Sub LoadClick(o As Object, e As EventArgs)
        Using d As New OpenFileDialog With {.Multiselect = True, .Filter = L("Lists", "Λίστες") & "|*.csv;*.txt;*.json;*.tsv|" & L("All files", "Όλα τα αρχεία") & "|*.*"}
            If d.ShowDialog(Me) = DialogResult.OK Then LoadFiles(d.FileNames)
        End Using
    End Sub

    Private Sub LoadFiles(files As String())
        If _cts IsNot Nothing Then Return
        Dim found As New List(Of MediaItem)
        For Each f In files
            Try
                If New FileInfo(f).Length > 20_000_000 Then Throw New IOException(L("The file is too large for a list.", "Το αρχείο είναι πολύ μεγάλο για λίστα."))
                found.AddRange(ListParser.ParseFile(f))
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                Say(Path.GetFileName(f) & ": " & ex.Message, True)
                Return
            End Try
        Next
        AddItems(found)
    End Sub

    Private Sub AddItems(found As List(Of MediaItem))
        Dim keys = _set.Items.Select(Function(i) i.Key()).ToHashSet()
        Dim fresh = found.Where(Function(i) keys.Add(i.Key())).ToList()
        _set.Items.AddRange(fresh)
        SaveNow()
        ShowTab(False)
        FillList(If(fresh.FirstOrDefault(), Current))
        Say(L($"{fresh.Count} added, {found.Count - fresh.Count} already in the list. Total {_set.Items.Count}.", $"Προστέθηκαν {fresh.Count}, υπήρχαν ήδη {found.Count - fresh.Count}. Σύνολο {_set.Items.Count}."), found.Count = 0)
    End Sub

    Private Sub AddClick(o As Object, e As EventArgs)
        Using d As New AddForm()
            If d.ShowDialog(Me) = DialogResult.OK Then AddItems(ListParser.Parse(d.Value))
        End Using
    End Sub

    Private Sub RemoveClick(o As Object, e As EventArgs)
        Dim it = Current
        If _discover OrElse it Is Nothing OrElse _cts IsNot Nothing Then Return
        Dim i = gList.CurrentRow.Index
        Dim nextRow = If(i + 1 < gList.Rows.Count, gList.Rows(i + 1), If(i > 0, gList.Rows(i - 1), Nothing))
        _set.Items.Remove(it) : _cache.Remove(it.Key())
        SaveNow()
        FillList(TryCast(nextRow?.Tag, MediaItem))
        Say(L("Removed: ", "Αφαιρέθηκε: ") & it.Display())
    End Sub

    Private Async Function SearchOne(it As MediaItem, ct As CancellationToken) As Task
        Dim key = it.Key()
        Dim list = Await _client.SearchAsync(it, _set.Quality, ct)
        _cache(key) = list
        If it.Status <> ItemStatus.Sent AndAlso it.Status <> ItemStatus.Ready Then it.Status = If(list.Any(Function(r) r.Match > 0), ItemStatus.Found, ItemStatus.NotFound)
    End Function

    Private Async Sub SearchClick(o As Object, e As EventArgs)
        If Current IsNot Nothing Then Await SearchMany({Current})
    End Sub

    Private Async Sub AllClick(o As Object, e As EventArgs)
        If _cts IsNot Nothing Then _cts.Cancel() : Return
        Dim todo = _set.Items.Where(Function(i) i.Status <> ItemStatus.Sent AndAlso i.Status <> ItemStatus.Ready AndAlso Not _cache.ContainsKey(i.Key())).ToArray()
        If todo.Length = 0 Then Say(L("Everything has been searched. Use Search to repeat one title.", "Όλα έχουν αναζητηθεί. Με το «Αναζήτηση» ψάχνεις ξανά έναν τίτλο.")) : Return
        Await SearchMany(todo)
    End Sub

    Private Async Function SearchMany(todo As MediaItem()) As Task
        If _client Is Nothing OrElse _cts IsNot Nothing Then Return
        _cts = New CancellationTokenSource()
        bar.Value = 0 : bar.Maximum = todo.Length : bar.Style = If(todo.Length = 1, ProgressBarStyle.Marquee, ProgressBarStyle.Blocks) : bar.Visible = True
        Buttons()
        Dim found = 0, last = "", errorsInRow = 0
        Try
            For i = 0 To todo.Length - 1
                Dim it = todo(i)
                Say(L("Searching", "Αναζήτηση") & $" {i + 1}/{todo.Length}: {it.Display()}")
                Try
                    Await SearchOne(it, _cts.Token)
                    errorsInRow = 0
                    If it.Status <> ItemStatus.NotFound Then found += 1
                Catch ex As Exception When Not _cts.IsCancellationRequested
                    it.Status = ItemStatus.Failed : last = Ui.Explain(ex) : errorsInRow += 1
                End Try
                If _closing Then Return
                Repaint(it) : bar.Value = i + 1
                If it Is Current Then FillResults()
                If errorsInRow >= 3 Then Exit For
            Next
            If last <> "" Then Say(last, True) Else Say(L($"Found {found} of {todo.Length}", $"Βρέθηκαν {found} από {todo.Length}"))
        Catch ex As OperationCanceledException
            If Not _closing Then Say(L("Stopped", "Διακόπηκε"))
        Finally
            _cts.Dispose() : _cts = Nothing
            If Not _closing Then bar.Visible = False : SaveNow() : Buttons()
        End Try
    End Function

    Private Async Function WithRelease(work As Func(Of Release, Task(Of String))) As Task
        Dim r = Chosen, it = Current
        If r Is Nothing OrElse _client Is Nothing OrElse _cts IsNot Nothing Then Return
        _cts = New CancellationTokenSource()
        Buttons() : Say(L("One moment…", "Μια στιγμή…"))
        Try
            Dim msg = Await work(r)
            If _closing Then Return
            Say(msg)
            SaveNow() : Repaint(it)
        Catch ex As Exception
            If Not _closing Then Say(Ui.Explain(ex), True)
        Finally
            _cts.Dispose() : _cts = Nothing
            If Not _closing Then Buttons()
        End Try
    End Function

    Private Async Sub SendClick(o As Object, e As EventArgs)
        Dim it = Current
        Await WithRelease(Async Function(r)
                              If Await _client.CountAsync("downloadclient", _cts.Token) = 0 Then
                                  Throw New InvalidOperationException(L("Prowlarr has no download client. Add one in Prowlarr (Settings, Download Clients) or choose ""Open in my torrent app"".", "Το Prowlarr δεν έχει πρόγραμμα λήψης. Πρόσθεσέ το στο Prowlarr (Settings, Download Clients) ή διάλεξε «Άνοιγμα στην εφαρμογή torrent μου»."))
                              End If
                              Await _client.GrabAsync(r, _cts.Token)
                              it.Status = ItemStatus.Sent
                              Return L("Sent to the download client: ", "Στάλθηκε στο πρόγραμμα λήψης: ") & r.Title
                          End Function)
    End Sub

    Private Async Sub OpenClick(o As Object, e As EventArgs)
        Dim it = Current
        Await WithRelease(Async Function(r)
                              Dim t = Await _client.ResolveAsync(r, _cts.Token)
                              Dim target = t.Magnet
                              If target = "" Then
                                  Dim dir = Path.Combine(Settings.DataDir, "downloads")
                                  Directory.CreateDirectory(dir)
                                  Dim name = String.Concat(r.Title.Select(Function(c) If(Path.GetInvalidFileNameChars().Contains(c), "_"c, c)))
                                  target = Path.Combine(dir, name.Substring(0, Math.Min(120, name.Length)).Trim(" "c, "."c) & If(r.Protocol = "usenet", ".nzb", ".torrent"))
                                  Await File.WriteAllBytesAsync(target, t.Data)
                              End If
                              Try
                                  Ui.OpenShell(target)
                              Catch ex As Win32Exception
                                  Throw New InvalidOperationException(L("Windows has no program for this. Install a torrent app such as qBittorrent.", "Τα Windows δεν έχουν πρόγραμμα γι' αυτό. Εγκατάστησε μια εφαρμογή torrent, π.χ. qBittorrent."))
                              End Try
                              it.Status = ItemStatus.Sent
                              Return L("Opened: ", "Άνοιξε: ") & r.Title
                          End Function)
    End Sub

    Private Async Sub CopyClick(o As Object, e As EventArgs)
        Await WithRelease(Async Function(r)
                              Dim t = Await _client.ResolveAsync(r, _cts.Token)
                              If t.Magnet = "" Then Return L("This one is a file, not a link. Choose ""Open in my torrent app"".", "Αυτό είναι αρχείο, όχι σύνδεσμος. Διάλεξε «Άνοιγμα στην εφαρμογή torrent μου».")
                              Clipboard.SetText(t.Magnet)
                              Return L("Magnet link copied", "Ο σύνδεσμος magnet αντιγράφηκε")
                          End Function)
    End Sub

    Private Sub PageClick(o As Object, e As EventArgs)
        If Chosen IsNot Nothing Then Ui.OpenShell(Chosen.InfoUrl)
    End Sub

    Private Sub ServerClick(o As Object, e As EventArgs)
        OpenServer()
    End Sub

    Private Sub SaveNow()
        If Not _demo Then TrackChanges()
        Try
            _set.Save()
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Say(L("Could not save. Put CineScout in a folder you can write to. ", "Δεν έγινε αποθήκευση. Βάλε το CineScout σε φάκελο όπου μπορείς να γράψεις. ") & ex.Message, True)
        End Try
    End Sub

    Protected Overrides Async Sub OnFormClosing(e As FormClosingEventArgs)
        MyBase.OnFormClosing(e)
        If _closing OrElse e.Cancel OrElse HideInstead(e) Then Return
        If _down.ActiveCount > 0 AndAlso Not Alone AndAlso e.CloseReason = CloseReason.UserClosing AndAlso Not Program.Restart AndAlso Program.NextExe = "" AndAlso
            MessageBox.Show(Me, L("Downloads are not finished. They will go on from the same point the next time you open CineScout." & vbCrLf & vbCrLf & "Close now?", "Οι λήψεις δεν τελείωσαν. Θα συνεχίσουν από το ίδιο σημείο όταν ξανανοίξεις το CineScout." & vbCrLf & vbCrLf & "Να κλείσει τώρα;"), "CineScout", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then
            e.Cancel = True
            Return
        End If
        _closing = True
        NetTimer.Stop() : DownTimer.Stop()
        _sync?.Dispose() : _beacon?.Dispose() : _tray?.Dispose()
        DebugLog.Write("app", "closing: " & e.CloseReason.ToString())
        _cts?.Cancel() : _setupStop.Cancel()
        SaveNow()
        If Program.Restart OrElse e.CloseReason = CloseReason.WindowsShutDown Then Return
        ' An engine that stays on for Prowlarr must not go on downloading unseen.
        Dim endDowns = NetEngine.Detached AndAlso Program.NextExe = "" AndAlso _down.ActiveCount > 0
        Dim endServer = Program.NextExe = "" AndAlso Not _set.KeepServer AndAlso _set.UsePortable AndAlso _server.IsInstalled
        If Not endDowns AndAlso Not endServer Then Return
        e.Cancel = True
        Enabled = False : lConn.Text = L("Closing…", "Κλείνει…")
        Try
            If endDowns Then Await _down.StopAsync()
            If endServer Then Await _server.StopAsync()
        Catch ex As Exception
        End Try
        Close()
    End Sub
End Class

Public Class AddForm
    Inherits Form
    Private ReadOnly t As TextBox = Ui.Txt(460)

    Public ReadOnly Property Value As String
        Get
            Return t.Text
        End Get
    End Property

    Public Sub New()
        Ui.Dress(Me)
        Text = L("Add titles", "Προσθήκη τίτλων")
        t.Multiline = True : t.Height = 170 : t.ScrollBars = ScrollBars.Vertical : t.AcceptsReturn = True : t.Dock = DockStyle.Fill
        Dim ok = Ui.Btn(L("Add", "Προσθήκη"), Sub() DialogResult = DialogResult.OK, True)
        Dim no = Ui.Btn(L("Cancel", "Άκυρο"), Sub() DialogResult = DialogResult.Cancel)
        CancelButton = no
        Dim s = Ui.Stack(Ui.Lbl(L("One title per line, for example:", "Ένας τίτλος ανά γραμμή, για παράδειγμα:") & vbCrLf & "Metropolis (1927)" & vbCrLf & "The Lone Ranger S01E03", Ui.Dim2), t, Ui.Flow(ok, no))
        s.Padding = New Padding(16)
        FormBorderStyle = FormBorderStyle.FixedDialog : MaximizeBox = False : MinimizeBox = False : StartPosition = FormStartPosition.CenterParent
        ClientSize = New Size(520, 330) : AutoSize = True : AutoSizeMode = AutoSizeMode.GrowAndShrink
        Controls.Add(s)
    End Sub
End Class
