''' <summary>The Discover side: catalogue, posters and watching.</summary>
Partial Public Class MainForm
    Private ReadOnly grid As New PosterGrid With {.Dock = DockStyle.Fill}
    Private ReadOnly tFind As TextBox = Ui.Txt(200)
    Private ReadOnly lAbout As Label = Ui.Lbl("", Ui.Dim2), lGrid As Label = Ui.Lbl("", Ui.Dim2)
    Private bWatch, bKeep, bTabFind, bTabList As Button
    Private cKind, cList, cGenre As ComboBox
    Private pFind, pList, body As TableLayoutPanel
    Private ReadOnly _known As New Dictionary(Of String, MediaItem)
    Private ReadOnly _about As New Dictionary(Of String, CatalogEntry)
    Private _picked As MediaItem
    Private _catalogRun, _skip As Integer
    Private _catalogBusy, _catalogEnd, _discover, _demo As Boolean

    Private Shared ReadOnly GreekGenres As String() = {"Δράση", "Περιπέτεια", "Κινούμενα σχέδια", "Βιογραφία", "Κωμωδία", "Αστυνομικό", "Ντοκιμαντέρ", "Δράμα", "Οικογενειακό", "Φαντασίας", "Ιστορικό", "Τρόμου", "Μυστηρίου", "Ρομαντικό", "Επιστ. φαντασία", "Αθλητικό", "Θρίλερ", "Πολεμικό", "Γουέστερν"}

    Private Sub MakeDiscover()
        bWatch = Ui.Btn(L("Watch", "Προβολή"), AddressOf WatchClick, True)
        bKeep = Ui.Btn(L("Add to my list", "Στη λίστα μου"), AddressOf KeepClick)
        bTabFind = Ui.Btn(L("Discover", "Ανακάλυψη"), Sub() ShowTab(True))
        bTabList = Ui.Btn(L("My list", "Η λίστα μου"), Sub() ShowTab(False))
        cKind = Ui.Combo(100, L("Movies", "Ταινίες"), L("Series", "Σειρές"))
        cList = Ui.Combo(150, L("Popular", "Δημοφιλή"), L("New this year", "Νέα της χρονιάς"), L("Recommended", "Προτεινόμενα"))
        cGenre = Ui.Combo(140, {L("All genres", "Όλα τα είδη")}.Concat(If(Ui.Greek, GreekGenres, Catalog.Genres)).ToArray())
        cKind.SelectedIndex = 0 : cList.SelectedIndex = 0 : cGenre.SelectedIndex = 0
        cKind.AccessibleName = L("Kind", "Τύπος") : cList.AccessibleName = L("Catalogue", "Κατάλογος") : cGenre.AccessibleName = L("Genre", "Είδος")
        tFind.PlaceholderText = L("Search by title, then Enter", "Αναζήτηση τίτλου και Enter")
        lAbout.AutoSize = False : lAbout.AutoEllipsis = True : lAbout.Dock = DockStyle.Fill : lAbout.Height = 66
        lGrid.AutoSize = False : lGrid.Dock = DockStyle.Fill : lGrid.TextAlign = ContentAlignment.MiddleCenter : lGrid.BackColor = Ui.Panel

        pFind = New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3, .Margin = New Padding(0)}
        For Each r In {SizeType.AutoSize, SizeType.AutoSize, SizeType.Percent}
            pFind.RowStyles.Add(New RowStyle(r, 100))
        Next
        tFind.Dock = DockStyle.Fill : tFind.Margin = New Padding(0, 0, 0, 8)
        pFind.Controls.Add(Ui.Flow(cKind, cList, cGenre), 0, 0) : pFind.Controls.Add(tFind, 0, 1)
        Dim host As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 0, 8)}
        host.Controls.Add(lGrid) : host.Controls.Add(grid)
        pFind.Controls.Add(host, 0, 2)

        AddHandler grid.Picked, AddressOf PosterPicked
        AddHandler grid.NeedMore, Async Sub() Await LoadCatalog(False)
        AddHandler cKind.SelectedIndexChanged, Async Sub() Await LoadCatalog(True)
        AddHandler cList.SelectedIndexChanged, Async Sub()
                                                   cGenre.Enabled = cList.SelectedIndex <> 1
                                                   Await LoadCatalog(True)
                                               End Sub
        AddHandler cGenre.SelectedIndexChanged, Async Sub() Await LoadCatalog(True)
        AddHandler tFind.KeyDown, Async Sub(o, e)
                                      If e.KeyCode <> Keys.Enter Then Return
                                      e.SuppressKeyPress = True
                                      Await LoadCatalog(True)
                                  End Sub
        AddHandler tFind.TextChanged, Async Sub() If tFind.Text = "" Then Await LoadCatalog(True)
    End Sub

    ''' <summary>The left side: two tabs over the posters or the list.</summary>
    Private Function Side(list As TableLayoutPanel) As TableLayoutPanel
        list.Padding = New Padding(0) : list.Margin = New Padding(0) : pList = list
        Dim s As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 2, .Padding = New Padding(14, 4, 6, 4)}
        s.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : s.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        s.Controls.Add(Ui.Flow(bTabFind, bTabList), 0, 0)
        Dim pages As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0)}
        pages.Controls.Add(pFind) : pages.Controls.Add(pList)
        s.Controls.Add(pages, 0, 1)
        Return s
    End Function

    Private Sub ShowTab(find As Boolean)
        _discover = find : _set.Discover = find
        pFind.Visible = find : pList.Visible = Not find
        body.ColumnStyles(0).Width = If(find, 50, 38) : body.ColumnStyles(1).Width = If(find, 50, 62)
        For Each p In {(bTabFind, find), (bTabList, Not find)}
            p.Item1.BackColor = If(p.Item2, Ui.Teal, Ui.Field) : p.Item1.FlatAppearance.BorderColor = If(p.Item2, Ui.Teal, Ui.Line)
        Next
        ShowItem()
    End Sub

    Private Async Function LoadCatalog(fresh As Boolean) As Task
        If _demo OrElse (Not fresh AndAlso (_catalogBusy OrElse _catalogEnd)) Then Return
        If fresh Then
            _catalogRun += 1 : _skip = 0 : _catalogEnd = False
            grid.Reset() : lGrid.Text = L("Loading…", "Φόρτωση…") : lGrid.Visible = True
        End If
        Dim run = _catalogRun
        _catalogBusy = True
        Try
            Dim find = tFind.Text.Trim()
            Dim r = Await Catalog.ListAsync(If(cKind.SelectedIndex = 1, MediaKind.Series, MediaKind.Movie), CType(cList.SelectedIndex, CatalogKind),
                If(cGenre.SelectedIndex > 0, Catalog.Genres(cGenre.SelectedIndex - 1), ""), find, _skip, CancellationToken.None)
            If run <> _catalogRun OrElse _closing Then Return
            _skip += r.Raw : _catalogEnd = r.Raw = 0 OrElse find <> ""
            grid.Add(r.Items)
            lGrid.Visible = grid.Items.Count = 0
            lGrid.Text = L("No titles found.", "Δεν βρέθηκαν τίτλοι.")
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is Text.Json.JsonException
            If run <> _catalogRun OrElse _closing Then Return
            _catalogEnd = True
            lGrid.Text = L("The catalogue did not load. Check the internet connection and pick a list again.", "Ο κατάλογος δεν φορτώθηκε. Έλεγξε τη σύνδεση internet και διάλεξε ξανά λίστα.")
        Finally
            If run = _catalogRun Then _catalogBusy = False
        End Try
    End Function

    Private Sub PosterPicked(e As CatalogEntry)
        Dim it As MediaItem = Nothing
        If Not _known.TryGetValue(e.Imdb, it) Then
            Dim fresh = e.ToItem()
            it = If(_set.Items.FirstOrDefault(Function(x) x.Key() = fresh.Key()), fresh)
            _known(e.Imdb) = it
        End If
        _about(e.Imdb) = e
        _picked = it
        ShowItem()
        If _client IsNot Nothing AndAlso it.Kind = MediaKind.Movie AndAlso _cts Is Nothing AndAlso Not _cache.ContainsKey(it) AndAlso Not _demo Then SearchClick(Me, EventArgs.Empty)
    End Sub

    Private Async Sub ShowAbout(it As MediaItem)
        Dim e As CatalogEntry = Nothing
        lAbout.Visible = it IsNot Nothing AndAlso it.ImdbId <> ""
        lAbout.Text = ""
        If Not lAbout.Visible Then Return
        If (Not _about.TryGetValue(it.ImdbId, e) OrElse e.Description = "") AndAlso Not _demo Then
            Try
                e = If(Await Catalog.MetaAsync(it.Kind, it.ImdbId, CancellationToken.None), e)
                If e IsNot Nothing Then _about(it.ImdbId) = e
            Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is Text.Json.JsonException
            End Try
            If _closing OrElse it IsNot Current Then Return
        End If
        If e IsNot Nothing Then lAbout.Text = String.Join(" · ", {If(e.Rating = "", "", "★ " & e.Rating), e.Genres}.Where(Function(x) x <> "")) & vbCrLf & e.Description
    End Sub

    Private Sub KeepClick(o As Object, e As EventArgs)
        Dim it = Current
        If it Is Nothing Then Return
        If _set.Items.Any(Function(x) x.Key() = it.Key()) Then Say(L("Already in your list", "Υπάρχει ήδη στη λίστα σου")) : Return
        _set.Items.Add(it) : SaveNow() : FillList(it) : Buttons()
        Say(L("Added to your list: ", "Μπήκε στη λίστα σου: ") & it.Display())
    End Sub

    Private Async Sub WatchClick(o As Object, e As EventArgs)
        Dim it = Current, rel = Chosen
        If Not bWatch.Enabled Then Return
        If it.Kind = MediaKind.Series AndAlso (it.Season = 0 OrElse it.Episode = 0) Then Say(L("Choose season and episode first, then search.", "Διάλεξε πρώτα σεζόν και επεισόδιο και κάνε αναζήτηση."), True) : Return
        If _set.Net <> NetMode.Direct AndAlso Not (Await NetEngine.StatusAsync()).Up Then Say(L("The chosen network is down, so nothing is sent. See Network.", "Το δίκτυο που διάλεξες είναι εκτός, οπότε δεν στέλνεται τίποτα. Δες το «Δίκτυο»."), True) : Return
        If _set.Net = NetMode.Direct AndAlso Not _set.StreamNoticeSeen Then
            Dim t = L("Watching a torrent connects this computer straight to other people. They can see your IP address, and parts of the video are sent to them. To hide it, choose your VPN or a WireGuard configuration in Network. Watch only what you have the right to.",
                      "Στην προβολή torrent ο υπολογιστής συνδέεται απευθείας με άλλους. Βλέπουν τη διεύθυνση IP σου και τους στέλνονται κομμάτια του βίντεο. Για να κρύβεται, διάλεξε το VPN σου ή ρύθμιση WireGuard στο «Δίκτυο». Βλέπε μόνο ό,τι έχεις δικαίωμα.")
            If MessageBox.Show(Me, t & vbCrLf & vbCrLf & L("Continue?", "Συνέχεια;"), "CineScout", MessageBoxButtons.YesNo, MessageBoxIcon.Information) <> DialogResult.Yes Then Return
            _set.StreamNoticeSeen = True
        End If
        Dim target As DownloadTarget = Nothing
        Await WithRelease(Async Function(r)
                              target = Await _client.ResolveAsync(r, _cts.Token)
                              Return L("Playing: ", "Προβολή: ") & r.Title
                          End Function)
        If target Is Nothing OrElse _closing Then Return
        Using f As New PlayerForm(it, rel, target, _set)
            f.ShowDialog(Me)
        End Using
        SaveNow()
        Say(L("Ready", "Έτοιμο"))
    End Sub

    ''' <summary>Demo data for the pictures in the README.</summary>
    Friend Sub Demo(results As Dictionary(Of MediaItem, List(Of Release)), conn As String, posters As List(Of CatalogEntry))
        For Each p In results
            _cache(p.Key) = p.Value
        Next
        lConn.ForeColor = Ui.Good : lConn.Text = conn
        _client = New ProwlarrClient("127.0.0.1:1", "demo")
        If posters Is Nothing Then
            ShowTab(False) : FillList(results.Keys.First())
            Return
        End If
        grid.Offline = True : lGrid.Visible = False
        grid.Add(posters)
        Dim hues = {Color.FromArgb(38, 70, 83), Color.FromArgb(120, 62, 50), Color.FromArgb(58, 80, 52), Color.FromArgb(82, 58, 100), Color.FromArgb(110, 86, 42), Color.FromArgb(44, 62, 104)}
        For i = 0 To posters.Count - 1
            Dim b As New Bitmap(200, 300)
            Using g = Graphics.FromImage(b), f As New Font("Segoe UI", 17, FontStyle.Bold)
                g.Clear(hues(i Mod hues.Length))
                TextRenderer.DrawText(g, posters(i).Title, f, New Rectangle(10, 20, 180, 260), Color.White, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.WordBreak)
            End Using
            grid.SetPicture(posters(i).Imdb, b)
        Next
        _known(posters(0).Imdb) = results.Keys.First()
        ShowTab(True) : grid.Choose(0)
    End Sub

    Friend Sub DemoMode()
        _demo = True
    End Sub
End Class
