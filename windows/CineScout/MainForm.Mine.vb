''' <summary>My list as a wall of posters, and the search that starts by itself for the title that is open.</summary>
Partial Public Class MainForm
    Private ReadOnly mine As New PosterGrid With {.Dock = DockStyle.Fill}
    Private ReadOnly lMine As Label = Ui.Lbl("", Ui.Dim2, 11)
    Private bAllKinds, bMyMovies, bMySeries As NavButton
    Private cSort As ComboBox
    Private _mine As MediaItem

    Private Sub MakeMine(page As TableLayoutPanel)
        bAllKinds = New NavButton(L("All", "Όλα"), "", Sub() ShowMine(bAllKinds), True) With {.Chosen = True}
        bMyMovies = New NavButton(L("Movies", "Ταινίες"), "", Sub() ShowMine(bMyMovies), True)
        bMySeries = New NavButton(L("Series", "Σειρές"), "", Sub() ShowMine(bMySeries), True)
        cSort = Ui.Combo(140, L("Last added", "Πρόσφατα"), L("Newest first", "Πρώτα τα νέα"), L("By title", "Κατά τίτλο"))
        cSort.SelectedIndex = 0 : cSort.AccessibleName = L("Order", "Σειρά") : cSort.Margin = New Padding(4, 2, 6, 8)
        bAdd.Margin = New Padding(0, 0, 0, 8)
        lMine.AutoSize = False : lMine.Dock = DockStyle.Fill : lMine.TextAlign = ContentAlignment.MiddleCenter : lMine.BackColor = Ui.Back : lMine.Padding = New Padding(30)
        Dim top As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 2, .RowCount = 1, .Margin = New Padding(0)}
        top.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100)) : top.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        top.Controls.Add(New RoundBox(tFilter) With {.Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 8, 10)}, 0, 0) : top.Controls.Add(bAdd, 1, 0)
        page.Controls.Add(top, 0, 0)
        page.Controls.Add(Ui.Flow(bAllKinds, bMyMovies, bMySeries, cSort), 0, 1)
        Dim host As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 0, 8)}
        host.Controls.Add(lMine) : host.Controls.Add(mine)
        page.Controls.Add(host, 0, 2)
        AddHandler cSort.SelectedIndexChanged, Sub() FillList(_mine)
        AddHandler mine.Picked, Sub(e)
                                    _failedKey = "" : _mine = e.Item
                                    ShowItem()
                                End Sub
    End Sub

    Private Sub ShowMine(b As NavButton)
        For Each x In {bAllKinds, bMyMovies, bMySeries}
            x.Chosen = x Is b
        Next
        FillList(_mine)
    End Sub

    Private Function InList(it As MediaItem) As MediaItem
        Return If(_set.Items.FirstOrDefault(Function(x) x Is it), _set.Items.FirstOrDefault(Function(x) x.Kind = it.Kind AndAlso SeriesKey(x) = SeriesKey(it)))
    End Function

    Private Function CardOf(it As MediaItem) As CatalogEntry
        Dim e As New CatalogEntry With {.Imdb = it.ImdbId, .Title = it.Title, .Year = it.Year, .Kind = it.Kind, .Item = it}
        FillCard(e)
        Return e
    End Function

    Private Sub FillCard(e As CatalogEntry)
        Dim it = e.Item, fresh = it.Kind = MediaKind.Series AndAlso _news.Contains(Library.SeriesKey(it))
        e.Note = String.Join(" · ", {If(it.Year > 0, it.Year.ToString(), ""), If(it.Kind <> MediaKind.Series, "", If(it.Season > 0, it.EpisodeCode(), L("series", "σειρά")))}.Where(Function(x) x <> ""))
        e.Badge = If(fresh, L("New episode", "Νέο επεισόδιο"), StatusText(it.Status))
        e.BadgeKind = If(fresh, 3, If(it.Status = ItemStatus.Failed, 2, If(it.Status = ItemStatus.NotFound, 0, 1)))
    End Sub

    Private Sub FillList(keep As MediaItem)
        Dim f = TextTools.Normalize(tFilter.Text)
        Dim shown = _set.Items.Where(Function(x) (Not bMyMovies.Chosen OrElse x.Kind = MediaKind.Movie) AndAlso (Not bMySeries.Chosen OrElse x.Kind = MediaKind.Series) AndAlso
            (f = "" OrElse TextTools.Normalize(x.Title & " " & x.AltTitle).Contains(f)))
        Select Case cSort.SelectedIndex
            Case 0 : shown = shown.Reverse()
            Case 1 : shown = shown.OrderByDescending(Function(x) x.Year)
            Case Else : shown = shown.OrderBy(Function(x) x.Title, StringComparer.CurrentCultureIgnoreCase)
        End Select
        Dim cards = shown.Select(Function(x) CardOf(x)).ToList()
        If keep IsNot Nothing Then keep = InList(keep)
        _mine = If(keep IsNot Nothing AndAlso cards.Any(Function(x) x.Item Is keep), keep, Nothing)
        mine.SetAll(cards, _mine)
        lMine.Visible = cards.Count = 0
        lMine.Text = If(_set.Items.Count > 0, L("No titles here.", "Κανένας τίτλος εδώ."),
            L("Your list is empty." & vbCrLf & vbCrLf & "Open a title in Discover and press ""Add to my list"", or drop a file here:" & vbCrLf & "IMDb, Letterboxd and Trakt exports, CSV, or one title per line.",
              "Η λίστα σου είναι άδεια." & vbCrLf & vbCrLf & "Άνοιξε έναν τίτλο στην Ανακάλυψη και πάτησε «Στη λίστα μου», ή σύρε εδώ ένα αρχείο:" & vbCrLf & "εξαγωγές από IMDb, Letterboxd και Trakt, CSV ή έναν τίτλο ανά γραμμή."))
        If _page = 1 Then ShowCount() : ShowItem()
    End Sub

    ''' <summary>The state on the poster of this title.</summary>
    Private Sub Repaint(it As MediaItem)
        For Each e In mine.Items
            If e.Item Is it OrElse e.Item.Key() = it.Key() Then e.Item.Status = it.Status : FillCard(e)
        Next
        mine.Invalidate()
    End Sub

    Private Sub AddMenu(o As Object, e As EventArgs)
        Dim m = Ui.Menu()
        m.Items.Add(L("Type or paste titles…", "Γράψε ή επικόλλησε τίτλους…"), Nothing, AddressOf AddClick)
        m.Items.Add(L("Load a file…", "Φόρτωση αρχείου…"), Nothing, AddressOf LoadClick)
        m.Show(bAdd, 0, bAdd.Height + 2)
    End Sub

    ' ---- the search

    Private ReadOnly _when As New Dictionary(Of String, Date)
    Private _find As CancellationTokenSource
    Private _soFar As List(Of Release)

    Private _broken As New List(Of String), _brokenKey As String = ""

    Private Shared Function Few(names As List(Of String)) As String
        Return String.Join(", ", names.Take(3)) & If(names.Count > 3, "…", "")
    End Function

    ''' <summary>The indexers that gave only an error in the last search of this title, or "".</summary>
    Private Function NotWorking(key As String) As String
        Return If(key <> _brokenKey OrElse _broken.Count = 0, "", " · " & L("not working now: ", "δεν λειτουργούν τώρα: ") & Few(_broken))
    End Function

    ''' <summary>What has come so far, while slower indexers are still being asked.</summary>
    Private Sub ShowPart(it As MediaItem, key As String, p As SearchPart)
        _broken = p.Broken.Where(Function(n) n <> "").ToList() : _brokenKey = key
        Dim waits = p.Waiting.Where(Function(n) n <> "").ToList()
        If waits.Count > 0 Then Say(L("Searching: ", "Αναζήτηση: ") & it.Display() & " · " & L("waiting for ", "αναμονή για ") & Few(waits) & NotWorking(key))
        Dim old As List(Of Release) = Nothing
        If Current Is Nothing OrElse Current.Key() <> key OrElse Not p.List.Any(Function(r) r.Match > 0) Then Return
        If _cache.TryGetValue(key, old) AndAlso old.Count > p.List.Count Then Return ' an older search already found more
        _soFar = p.List
        KeepPlace(AddressOf FillResults)
    End Sub

    ''' <summary>Fills the list again without moving what the person has chosen or scrolled to.</summary>
    Private Sub KeepPlace(fill As Action)
        Dim r = Chosen, row = If(gRes.CurrentRow Is Nothing, 0, gRes.CurrentRow.Index), top = Math.Max(0, gRes.FirstDisplayedScrollingRowIndex)
        fill()
        If gRes.Rows.Count = 0 Then Return
        If r IsNot Nothing AndAlso row > 0 Then
            Dim same = gRes.Rows.Cast(Of DataGridViewRow)().FirstOrDefault(Function(x) DirectCast(x.Tag, Release).Guid = r.Guid AndAlso DirectCast(x.Tag, Release).IndexerId = r.IndexerId)
            If same IsNot Nothing Then gRes.CurrentCell = same.Cells(0)
        End If
        If gRes.Visible AndAlso top > 0 Then gRes.FirstDisplayedScrollingRowIndex = Math.Min(top, gRes.Rows.Count - 1)
    End Sub
    Private _findKey As String = "", _failedKey As String = "", _findError As String = ""

    Private Function InfoOf(it As MediaItem) As TitleInfo
        Dim i As TitleInfo = Nothing
        If it IsNot Nothing Then _infos.TryGetValue(SeriesKey(it), i)
        Return i
    End Function

    Private Function SignOf(r As Release, it As MediaItem) As String
        If Fakes.Seen.Contains(r.Title) Then Return "seen"
        Dim i = InfoOf(it)
        Return Fakes.Sign(r, it.Kind = MediaKind.Series, Fakes.Minutes(i?.Runtime), i IsNot Nothing AndAlso i.OnlyCinema)
    End Function

    ''' <summary>Says in the line below what the mark in the list means.</summary>
    Private Function FakeNote() As String
        Dim list As List(Of Release) = Nothing, it = Current
        If it Is Nothing OrElse _page = 2 OrElse Not _cache.TryGetValue(it.Key(), list) Then Return ""
        Dim signs = list.Where(Function(r) r.Match > 0).Select(Function(r) SignOf(r, it)).Where(Function(s) s <> "").ToList()
        If signs.Count = 0 Then Return ""
        Return " · ⚠ " & FakeTexts.Explain(signs.GroupBy(Function(s) s).OrderByDescending(Function(g) g.Count()).First().Key) & $" ({signs.Count})"
    End Function

    Private Sub NoteFakes()
        Dim t = FakeNote()
        If t <> "" Then Say(t.Substring(3))
    End Sub

    ''' <summary>
    ''' Looks for the open title when its results are not known yet or are older than half an hour. It waits a moment, so that going
    ''' quickly through many posters asks the indexers only for the last one. Another title ends the search of the one before.
    ''' </summary>
    Private Async Sub AutoSearch(Optional again As Boolean = False)
        Dim it = Current, key = If(it Is Nothing, "", it.Key()), at As Date
        If Not again AndAlso _find IsNot Nothing AndAlso key = _findKey Then Return
        _find?.Cancel() : _find = Nothing : _findKey = "" : _soFar = Nothing
        If it Is Nothing OrElse _page = 2 OrElse _client Is Nothing OrElse _demo OrElse _closing OrElse _set.ServerOnly Then Return
        If it.Kind = MediaKind.Series AndAlso (it.Season <= 0 OrElse it.Episode <= 0) Then Return
        If Not again AndAlso (key = _failedKey OrElse (_cache.ContainsKey(key) AndAlso _when.TryGetValue(key, at) AndAlso (Date.UtcNow - at).TotalMinutes < 30)) Then Return
        Dim cts As New CancellationTokenSource(), c = _client
        _find = cts : _findKey = key : _failedKey = ""
        If again Then _cache.Remove(key)
        FillResults()
        Try
            Await Task.Delay(If(again, 1, 350), cts.Token)
            bar.Style = ProgressBarStyle.Marquee : bar.Visible = True
            Say(L("Searching: ", "Αναζήτηση: ") & it.Display())
            Dim list = Await c.SearchAsync(Library.Copy(it), _set.Quality, cts.Token,
                New Progress(Of SearchPart)(Sub(p) If _find Is cts AndAlso Not _closing Then ShowPart(it, key, p)))
            If cts.IsCancellationRequested OrElse _closing Then Return
            _cache(key) = list : _when(key) = Date.UtcNow
            Dim good = list.Where(Function(r) r.Match > 0).Count()
            If it.Key() = key AndAlso it.Status <> ItemStatus.Sent AndAlso it.Status <> ItemStatus.Ready Then it.Status = If(good > 0, ItemStatus.Found, ItemStatus.NotFound)
            Say(If(good = 0, L("Nothing found for ", "Δεν βρέθηκε τίποτα για "), If(good = 1, L("1 release for ", "1 έκδοση για "), good & L(" releases for ", " εκδόσεις για "))) & it.Display() & NotWorking(key) & FakeNote())
        Catch ex As Exception When cts.IsCancellationRequested
        Catch ex As Exception
            If _closing Then Return
            _failedKey = key : _findError = Ui.Explain(ex)
            If it.Key() = key Then it.Status = ItemStatus.Failed
            Say(_findError, True)
        Finally
            If _find Is cts AndAlso Not _closing Then
                _find = Nothing : _findKey = "" : _soFar = Nothing
                If Not _seasonBusy Then bar.Visible = False
                Repaint(it) : SaveNow()
                If Current IsNot Nothing AndAlso Current.Key() = key Then KeepPlace(AddressOf FillResults)
            End If
            cts.Dispose()
        End Try
    End Sub
End Class
