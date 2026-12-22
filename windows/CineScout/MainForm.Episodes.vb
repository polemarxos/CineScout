''' <summary>A series is shown as seasons and episodes in order.</summary>
Partial Public Class MainForm
    Private ReadOnly gEp As DataGridView = Ui.Grid()
    Private cSeason As ComboBox
    Private pRight As TableLayoutPanel
    Private ReadOnly _episodes As New Dictionary(Of String, List(Of EpisodeInfo))
    Private ReadOnly _ids As New Dictionary(Of String, String)
    Private _shown As List(Of EpisodeInfo)
    Private _shownFor As String = ""

    Private Sub MakeEpisodes()
        cSeason = Ui.Combo(130)
        Ui.Col(gEp, "#", 0, True) : Ui.Col(gEp, L("Episode", "Επεισόδιο"), 100) : Ui.Col(gEp, L("Aired", "Προβλήθηκε"), 0) : Ui.Col(gEp, L("Watched", "Το είδα"), 0)
        gEp.Visible = False
        AddHandler cSeason.SelectedIndexChanged, Sub() If Not _loading Then FillSeason(True)
        AddHandler gEp.CellClick, Sub(o, e) If e.RowIndex >= 0 Then ChooseEpisode(CType(gEp.Rows(e.RowIndex).Tag, EpisodeInfo), True)
        AddHandler gEp.KeyDown, Sub(o, e)
                                    If e.KeyCode <> Keys.Enter OrElse gEp.CurrentRow Is Nothing Then Return
                                    e.SuppressKeyPress = True
                                    ChooseEpisode(CType(gEp.CurrentRow.Tag, EpisodeInfo), True)
                                End Sub
    End Sub

    Private Shared Function SeriesKey(it As MediaItem) As String
        Return If(it.ImdbId <> "", it.ImdbId, TextTools.Normalize(it.Title) & "|" & it.Year)
    End Function

    Private Function EpisodeKey(it As MediaItem, season As Integer, number As Integer) As String
        Return New MediaItem With {.Title = it.Title, .Year = it.Year, .Kind = MediaKind.Series, .ImdbId = it.ImdbId, .Season = season, .Episode = number}.Key()
    End Function

    ''' <summary>Shows the list when it is known, otherwise the two number boxes.</summary>
    Private Async Sub ShowEpisodes(it As MediaItem)
        Dim tv = it IsNot Nothing AndAlso it.Kind = MediaKind.Series
        Dim list As List(Of EpisodeInfo) = Nothing
        If tv Then _episodes.TryGetValue(SeriesKey(it), list)
        LayoutEpisodes(tv, list)
        If Not tv OrElse list IsNot Nothing OrElse _demo Then Return
        Try
            Dim k = SeriesKey(it), id = it.ImdbId
            If id = "" AndAlso Not _ids.TryGetValue(k, id) Then
                id = Await Catalog.FindImdbAsync(it, CancellationToken.None)
                _ids(k) = id
            End If
            If id = "" Then Return
            _episodes(k) = Await Catalog.EpisodesAsync(id, CancellationToken.None)
            If Not _closing AndAlso it Is Current Then LayoutEpisodes(True, _episodes(k))
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is Text.Json.JsonException
        End Try
    End Sub

    Private Sub LayoutEpisodes(tv As Boolean, list As List(Of EpisodeInfo))
        Dim known = tv AndAlso list IsNot Nothing AndAlso list.Count > 0
        lSeason.Visible = tv : cSeason.Visible = known : bSeason.Visible = known
        If tv AndAlso Current IsNot Nothing AndAlso _news.Remove(Library.SeriesKey(Current)) Then Repaint(Current)
        For Each c As Control In New Control() {nSeason, lEpisode, nEpisode}
            c.Visible = tv AndAlso Not known
        Next
        pRight.RowStyles(3).Height = If(known, 100, 0) : gEp.Visible = known
        If Not known Then _shown = Nothing : _shownFor = "" : Return
        Dim it = Current
        If it.Season <= 0 OrElse it.Episode <= 0 Then
            Dim n = If(it.Season > 0, list.FirstOrDefault(Function(x) x.Season = it.Season), Catalog.NextEpisode(list, Function(s, e) _set.Watched.Contains(EpisodeKey(it, s, e)), Date.UtcNow))
            If n IsNot Nothing Then ChooseEpisode(n, False)
        End If
        Dim same = _shownFor = SeriesKey(it) AndAlso list Is _shown
        _shown = list : _shownFor = SeriesKey(it)
        _loading = True
        If Not same Then
            cSeason.Items.Clear()
            For Each s In list.Select(Function(x) x.Season).Distinct()
                cSeason.Items.Add(New SeasonEntry With {.Number = s, .Text = If(s = 0, L("Specials", "Έξτρα"), L("Season ", "Σεζόν ") & s)})
            Next
        End If
        Dim at = cSeason.Items.Cast(Of SeasonEntry)().ToList().FindIndex(Function(x) x.Number = it.Season)
        cSeason.SelectedIndex = Math.Max(0, at)
        _loading = False
        FillSeason(False)
    End Sub

    Private Class SeasonEntry
        Public Property Number As Integer
        Public Property Text As String
        Public Overrides Function ToString() As String
            Return Text
        End Function
    End Class

    Private Sub FillSeason(first As Boolean)
        Dim it = Current, s = TryCast(cSeason.SelectedItem, SeasonEntry)
        If it Is Nothing OrElse s Is Nothing OrElse _shown Is Nothing Then Return
        gEp.Rows.Clear()
        For Each x In _shown.Where(Function(y) y.Season = s.Number)
            Dim soon = x.Aired.HasValue AndAlso x.Aired.Value > Date.UtcNow
            Dim row = gEp.Rows(gEp.Rows.Add(x.Number.ToString(), x.Title, If(x.Aired.HasValue, x.Aired.Value.ToLocalTime().ToString("d MMM yyyy", Globalization.CultureInfo.GetCultureInfo(If(Ui.Greek, "el-GR", "en-GB"))), ""), ""))
            row.Tag = x
            If soon Then row.DefaultCellStyle.ForeColor = Ui.Dim2
        Next
        MarkEpisodes()
        gEp.ClearSelection()
        For Each row As DataGridViewRow In gEp.Rows
            Dim x = CType(row.Tag, EpisodeInfo)
            If x.Season = it.Season AndAlso x.Number = it.Episode Then gEp.CurrentCell = row.Cells(1) : row.Selected = True
        Next
        If first AndAlso gEp.Rows.Count > 0 AndAlso it.Season <> s.Number Then gEp.FirstDisplayedScrollingRowIndex = 0
    End Sub

    ''' <summary>A tick for a watched episode, the minute for one that was left in the middle.</summary>
    Private Sub MarkEpisodes()
        Dim it = Current
        If it Is Nothing OrElse Not gEp.Visible Then Return
        For Each row As DataGridViewRow In gEp.Rows
            Dim x = CType(row.Tag, EpisodeInfo), k = EpisodeKey(it, x.Season, x.Number), at = 0
            Dim half = _set.Positions.TryGetValue(k, at)
            row.Cells(3).Value = If(half, L("at ", "στο ") & (at \ 60) & L(" min", " λεπτό"), If(_set.Watched.Contains(k), "✓", ""))
            row.Cells(3).Style.ForeColor = If(half, Ui.Tan, Ui.Good)
        Next
    End Sub

    Private Sub ChooseEpisode(x As EpisodeInfo, search As Boolean)
        Dim it = Current
        If it Is Nothing OrElse _cts IsNot Nothing Then Return
        If it.Season <> x.Season OrElse it.Episode <> x.Number Then
            it.Season = x.Season : it.Episode = x.Number : it.Status = ItemStatus.Waiting
            Repaint(it)
        End If
        lTitle.Text = it.Display() & If(x.Title = "", "", " · " & x.Title)
        FillResults()
        If search AndAlso _client IsNot Nothing AndAlso Not _demo AndAlso Not _cache.ContainsKey(it.Key()) Then SearchClick(Me, EventArgs.Empty)
    End Sub

    Friend Sub DemoSeries(it As MediaItem, list As List(Of EpisodeInfo), watched As Integer)
        _episodes(SeriesKey(it)) = list
        For Each x In list.Take(watched)
            _set.Watched.Add(EpisodeKey(it, x.Season, x.Number))
        Next
        _set.Positions(EpisodeKey(it, list(watched).Season, list(watched).Number)) = 1390
        FillList(it)
    End Sub
End Class
