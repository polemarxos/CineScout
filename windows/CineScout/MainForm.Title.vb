''' <summary>The page of one title: head, and below it what can be watched, details, pictures and reviews.</summary>
Partial Public Class MainForm
    Private hero As HeroPanel
    Private tabs As NavButton()
    Private pDetail, pWatch As TableLayoutPanel
    Private ReadOnly pAbout As New TextPage(), pReviews As New TextPage(), wall As New ThumbWall()
    Private bTrailer, bClose As Button
    Private ReadOnly _infos As New Dictionary(Of String, TitleInfo)
    Private _info As TitleInfo
    Private _infoFor As String = "", _picturesFor As String = ""
    Private _tab As Integer

    Private Function MakeTitle(watch As TableLayoutPanel) As TableLayoutPanel
        bTrailer = Ui.Btn(L("▶  Trailer", "▶  Trailer"), Sub() If _info IsNot Nothing AndAlso _info.Trailers.Count > 0 Then OpenTrailer(_info.Trailers(0)))
        bClose = Ui.Btn("✕", Sub() ClosePicked())
        bClose.AccessibleName = L("Close", "Κλείσιμο") : bClose.Margin = New Padding(0)
        hero = New HeroPanel(bClose)
        hero.Actions.Controls.Add(bTrailer) : hero.Actions.Controls.Add(bKeep)
        AddHandler lTitle.TextChanged, Sub() ShowHero()
        pWatch = watch
        tabs = {New NavButton(L("Releases", "Εκδόσεις"), "", Sub() ShowPage(0), True), New NavButton(L("Details", "Πληροφορίες"), "", Sub() ShowPage(1), True),
            New NavButton(L("Trailers and images", "Trailer και εικόνες"), "", Sub() ShowPage(2), True), New NavButton(L("Reviews", "Κριτικές"), "", Sub() ShowPage(3), True)}
        AddHandler wall.Picked, AddressOf ThumbPicked
        Dim pages As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0)}
        pages.Controls.Add(watch) : pages.Controls.Add(pAbout) : pages.Controls.Add(wall) : pages.Controls.Add(pReviews)
        pDetail = New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3, .Padding = New Padding(8, 14, 16, 4), .Margin = New Padding(0)}
        pDetail.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : pDetail.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : pDetail.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        Dim row = Ui.Flow(tabs) : row.Margin = New Padding(0, 0, 0, 8)
        pDetail.Controls.Add(hero, 0, 0) : pDetail.Controls.Add(row, 0, 1) : pDetail.Controls.Add(pages, 0, 2)
        ' A low window keeps its room for the episodes and releases.
        AddHandler pDetail.Resize, Sub()
                                       Dim h = Px(Me, If(pDetail.Height < Px(Me, 720), 158, 236))
                                       If hero.Height <> h Then hero.Height = h
                                   End Sub
        ShowPage(0)
        Return pDetail
    End Function

    Private Sub ShowPage(n As Integer)
        _tab = n
        For i = 0 To tabs.Length - 1
            tabs(i).Chosen = i = n
        Next
        pWatch.Visible = n = 0 : pAbout.Visible = n = 1 : wall.Visible = n = 2 : pReviews.Visible = n = 3
        FillPage()
    End Sub

    ''' <summary>Back to the whole wall of posters.</summary>
    Private Sub ClosePicked()
        If _cts IsNot Nothing Then Return
        Dim g = If(_discover, grid, mine)
        If _discover Then _picked = Nothing Else _mine = Nothing
        g.Choose(-1) : ShowItem() : g.Focus()
    End Sub

    ' The page is there only when there is a title to show.
    Private Sub ArrangePages()
        Dim open = Current IsNot Nothing
        Dim a = If(Not open, 100.0F, 42.0F)
        If body.ColumnStyles(0).Width <> a Then
            body.SuspendLayout()
            body.ColumnStyles(0).Width = a : body.ColumnStyles(1).Width = 100 - a
            body.ResumeLayout()
            Dim wallNow = If(_discover, grid, mine)
            If open Then wallNow.Reveal()
        End If
        pDetail.Visible = open
    End Sub

    Private Sub ShowHero()
        Dim it = Current, e As CatalogEntry = Nothing
        If it Is Nothing Then Return
        If it.ImdbId <> "" Then _about.TryGetValue(it.ImdbId, e)
        tabs(0).Text = If(it.Kind = MediaKind.Series, L("Episodes", "Επεισόδια"), L("Releases", "Εκδόσεις"))
        Dim i = _info
        Dim meta = {If(If(i?.Rating, "") <> "", "★ " & i.Rating, If(e IsNot Nothing AndAlso e.Rating <> "", "★ " & e.Rating, "")), If(If(i?.Year, "") <> "", i.Year, If(it.Year > 0, it.Year.ToString(), "")),
            If(i?.Runtime, ""), If(If(i?.Genres, "") <> "", i.Genres, If(e?.Genres, ""))}
        hero.SetText(lTitle.Text, String.Join("  ·  ", meta.Where(Function(x) x <> "")), If(If(i?.Description, "") <> "", i.Description, If(e?.Description, "")))
        bTrailer.Visible = i IsNot Nothing AndAlso i.Trailers.Count > 0
    End Sub

    Private Shared ReadOnly NoInfo As New TitleInfo()

    Private Async Sub ShowAbout(it As MediaItem)
        ArrangePages()
        If it Is Nothing Then _infoFor = "" : _info = Nothing : Return
        Dim k = SeriesKey(it)
        If k = _infoFor Then ShowHero() : Return
        _infoFor = k : _info = Nothing : _picturesFor = ""
        hero.SetPictures(Nothing, Nothing)
        _infos.TryGetValue(k, _info)
        ShowHero() : FillPage()
        If _demo Then Return
        Dim id = it.ImdbId
        Try
            If id = "" AndAlso Not _ids.TryGetValue(k, id) Then id = Await Catalog.FindImdbAsync(it, CancellationToken.None) : _ids(k) = id
            If id = "" OrElse _infoFor <> k OrElse _closing Then
                If _infoFor = k AndAlso Not _closing Then _info = NoInfo : FillPage()
                Return
            End If
            Dim pic = LoadHeroAsync(k, id)
            If _info Is Nothing Then
                Dim i = Await TitleInfos.LoadAsync(it.Kind, id, Ui.Greek, _set.TmdbKey.Trim(), CancellationToken.None)
                _infos(k) = i
                If _infoFor <> k OrElse _closing Then Return
                _info = i
                ShowHero() : FillPage()
                If Current IsNot Nothing AndAlso _find Is Nothing AndAlso _cache.ContainsKey(Current.Key()) Then KeepPlace(AddressOf FillResults) : NoteFakes()
            End If
            If _info.Backdrop <> "" Then
                Dim url = _info.Backdrop, data = Await TitleInfos.PictureAsync(url, CancellationToken.None)
                Dim img = Await Task.Run(Function() PosterGrid.ToImage(data))
                If _infoFor <> k OrElse _closing Then img?.Dispose() Else hero.SetPictures(img, hero.Poster)
            End If
            Await pic
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is Text.Json.JsonException OrElse TypeOf ex Is ArgumentException
            If _infoFor = k AndAlso _info Is Nothing AndAlso Not _closing Then _info = NoInfo : FillPage() : _infoFor = "" ' asked again next time
        End Try
    End Sub

    Private Async Function LoadHeroAsync(k As String, id As String) As Task
        Try
            Dim data = Await Catalog.PosterAsync(id, CancellationToken.None)
            If data Is Nothing Then Return
            Dim img = Await Task.Run(Function() PosterGrid.ToImage(data))
            If _infoFor <> k OrElse _closing Then img?.Dispose() Else hero.SetPictures(hero.Wide, img)
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is ArgumentException
        End Try
    End Function

    Private Shared Function Head(t As String) As Label
        Dim x = Ui.Lbl(t, Ui.Tan, 9.5F, True) : x.Margin = New Padding(0, 8, 0, 0)
        Return x
    End Function

    Private Sub FillPage()
        If _tab = 0 OrElse Current Is Nothing Then Return
        Dim i = _info
        If _tab = 1 Then
            Dim rows As New List(Of Control)
            If i Is Nothing Then rows.Add(Ui.Lbl(L("Loading…", "Φόρτωση…"), Ui.Dim2))
            If i IsNot Nothing Then
                If i.Description <> "" Then rows.Add(Ui.Lbl(i.Description, size:=10.5F))
                For Each x In {(L("Cast", "Ηθοποιοί"), i.Cast), (L("Director", "Σκηνοθεσία"), i.Director), (L("Writer", "Σενάριο"), i.Writer), (L("Awards", "Βραβεία"), i.Awards), (L("Country", "Χώρα"), i.Country)}
                    If x.Item2 <> "" Then rows.Add(Head(x.Item1)) : rows.Add(Ui.Lbl(x.Item2))
                Next
                If rows.Count = 0 Then rows.Add(Ui.Lbl(L("There are no details for this title.", "Δεν υπάρχουν πληροφορίες για αυτόν τον τίτλο."), Ui.Dim2))
                Dim id = TitleId()
                If id <> "" Then rows.Add(Space(Ui.Flow(Ui.Btn(L("Open on IMDb", "Άνοιγμα στο IMDb"), Sub() Outside("https://www.imdb.com/title/" & id & "/")))))
            End If
            pAbout.Fill(rows)
        ElseIf _tab = 2 Then
            If _picturesFor = _infoFor AndAlso i IsNot Nothing Then Return
            wall.Note = If(i Is Nothing, L("Loading…", "Φόρτωση…"), L("There are no trailers or images for this title.", "Δεν υπάρχουν trailer ή εικόνες για αυτόν τον τίτλο."))
            wall.Fill(If(i Is Nothing, New List(Of Thumb), i.Trailers.Select(Function(t) New Thumb With {.Small = t.Thumb, .Large = t.Url, .Name = t.Name, .Play = True}).
                Concat(i.Pictures.Select(Function(p) New Thumb With {.Small = p.Small, .Large = p.Large})).ToList()))
            If i IsNot Nothing Then _picturesFor = _infoFor
        Else
            pReviews.Fill(ReviewRows(i))
        End If
    End Sub

    Private Shared Function Space(c As Control) As Control
        c.Margin = New Padding(0, 14, 0, 0)
        Return c
    End Function

    Private Function TitleId() As String
        Dim it = Current, id = ""
        If it Is Nothing Then Return ""
        If it.ImdbId <> "" Then Return it.ImdbId
        _ids.TryGetValue(SeriesKey(it), id)
        Return If(id, "")
    End Function

    Private Function ReviewRows(i As TitleInfo) As List(Of Control)
        Dim rows As New List(Of Control), id = TitleId()
        If i Is Nothing Then rows.Add(Ui.Lbl(L("Loading…", "Φόρτωση…"), Ui.Dim2)) : Return rows
        If id <> "" Then
            rows.Add(Ui.Flow(Ui.Btn(L("Reviews on IMDb", "Κριτικές στο IMDb"), Sub() Outside("https://www.imdb.com/title/" & id & "/reviews/")),
                Ui.Btn("Letterboxd", Sub() Outside("https://letterboxd.com/imdb/" & id & "/")), Ui.Btn("Metacritic", Sub() Outside("https://www.metacritic.com/search/" & Uri.EscapeDataString(Current.Title) & "/"))))
        End If
        For Each r In i.Reviews
            rows.Add(Head(r.Author & If(r.Rating > 0, "   ★ " & r.Rating, "") & If(r.Written = "", "", "   " & r.Written))) : rows.Add(Ui.Lbl(r.Text))
        Next
        If i.Reviews.Count > 0 Then Return rows
        Dim key = _set.TmdbKey.Trim() <> ""
        rows.Add(Space(Ui.Lbl(If(i.BadKey, L("TMDB did not accept your key. Check it in Settings.", "Το TMDB δεν δέχτηκε το κλειδί σου. Έλεγξέ το στις Ρυθμίσεις."),
            If(key, L("Nobody has written a review for this title on TMDB yet.", "Κανείς δεν έχει γράψει ακόμα κριτική για αυτόν τον τίτλο στο TMDB."),
            L("To read reviews here, add a free TMDB key once. It also brings many more images, and descriptions in Greek.", "Για να διαβάζεις κριτικές εδώ, βάλε μία φορά ένα δωρεάν κλειδί TMDB. Φέρνει επίσης πολύ περισσότερες εικόνες και περιγραφές στα ελληνικά."))), Ui.Dim2)))
        If Not key OrElse i.BadKey Then rows.Add(Ui.Flow(Ui.Btn(L("Add the key…", "Προσθήκη κλειδιού…"), AddressOf SettingsClick, True)))
        Return rows
    End Function

    Private Sub ThumbPicked(n As Integer)
        Dim t = wall.Items(n)
        If t.Play Then OpenTrailer(New TitleTrailer With {.Id = t.Large.Substring(t.Large.IndexOf("="c) + 1)}) : Return
        Dim pics = wall.Items.Where(Function(x) Not x.Play).ToList()
        Using f As New PictureForm(pics, pics.IndexOf(t), Current.Title)
            f.ShowDialog(Me)
        End Using
    End Sub

    Private Sub OpenTrailer(t As TitleTrailer)
        Outside(t.Url)
    End Sub

    ''' <summary>The browser is another program: with a chosen network it does not go through it, and that is said.</summary>
    Private Sub Outside(url As String)
        Ui.OpenShell(url)
        If _set.Net <> NetMode.Direct Then Say(L("Opened in your browser, which does not go through the network chosen here.", "Άνοιξε στον browser σου, που δεν περνά από το δίκτυο που διάλεξες εδώ."))
    End Sub

    ''' <summary>A new key: everything that was loaded without it is asked again.</summary>
    Private Sub ForgetInfos()
        _infos.Clear() : _infoFor = ""
        ShowAbout(Current)
    End Sub

    Friend Sub DemoWall()
        _picked = Nothing : grid.Choose(-1) : ShowItem()
    End Sub

    Friend Sub DemoThumbs(i As TitleInfo, scenes As List(Of Bitmap))
        For n = 0 To i.Pictures.Count - 1
            wall.SetPicture(i.Pictures(n).Small, New Bitmap(scenes(n)))
        Next
        wall.SetPicture(i.Trailers(0).Thumb, New Bitmap(scenes(4)))
    End Sub

    Friend Sub DemoInfo(it As MediaItem, i As TitleInfo, page As Integer, poster As Image, wide As Image)
        _infos(SeriesKey(it)) = i : _infoFor = ""
        ShowAbout(it) : hero.SetPictures(wide, poster) : ShowPage(page)
    End Sub
End Class
