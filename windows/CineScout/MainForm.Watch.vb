''' <summary>Playing, "Continue watching", whole seasons, new episodes and the sync with the phone.</summary>
Partial Public Class MainForm
    Private _lib As Library
    Private ReadOnly strip As New ContinueStrip()
    Private bSeason As Button
    Private _tray As NotifyIcon
    Private _trayItem As MediaItem
    Private ReadOnly _news As New HashSet(Of String)
    Private _nextAlerts As Date = Date.Now.AddSeconds(20)
    Private _sync As SyncServer
    Private _table As SyncTable

    Private Sub MakeWatch()
        _lib = New Library(_set.Watched, _set.Positions, _set.Continues, Path.Combine(Settings.DataDir, "torrents"))
        bSeason = Ui.Btn(L("Download season", "Λήψη σεζόν"), AddressOf SeasonClick)
        AddHandler strip.Picked, AddressOf ContinueClick
        AddHandler strip.Removed, Sub(e)
                                      _lib.Forget(e.Item)
                                      SaveNow() : ShowStrip() : MarkEpisodes()
                                  End Sub
        AddHandler tFind.TextChanged, Sub() ShowStrip()
    End Sub

    ' ---- playing

    ''' <summary>Opens the player and remembers afterwards what was seen.</summary>
    Private Async Function PlayAsync(owner As Form, it As MediaItem, release As String, target As DownloadTarget, Optional file As String = "", Optional subs As IEnumerable(Of String) = Nothing, Optional look As Boolean = False) As Task
        Dim copy = Library.Copy(it) ' the title on the screen may change meanwhile
        Dim at, len As Integer
        Using f As New PlayerForm(copy, New Release With {.Title = release}, target, _set, file, subs)
            f.LooksAtIt = look : f.Minutes = If(copy.Kind = MediaKind.Series, -1, Fakes.Minutes(InfoOf(copy)?.Runtime))
            f.ShowDialog(owner)
            If f.Refused Then KeepPlace(AddressOf FillResults) : NoteFakes() : Return
            at = f.AtSeconds : len = f.LengthSeconds
        End Using
        Dim following As MediaItem = Nothing
        If len > 0 AndAlso at > len * 0.94 AndAlso copy.Kind = MediaKind.Series Then following = Await FollowingAsync(copy)
        If _closing Then Return
        _lib.Played(copy, at, len, release, target, following, Date.UtcNow)
        SaveNow() : MarkEpisodes() : ShowStrip()
    End Function

    Private Async Function EpisodesOfAsync(it As MediaItem, fresh As Boolean) As Task(Of List(Of EpisodeInfo))
        Dim k = SeriesKey(it), list As List(Of EpisodeInfo) = Nothing
        If Not fresh AndAlso _episodes.TryGetValue(k, list) Then Return list
        Try
            Using cts As New CancellationTokenSource(30000)
                Dim id = Await Catalog.FindImdbAsync(it, cts.Token)
                If id = "" Then Return New List(Of EpisodeInfo)
                list = Await Catalog.EpisodesAsync(id, cts.Token)
                If list.Count > 0 Then _episodes(k) = list
                Return list
            End Using
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is Text.Json.JsonException
            Return If(list, New List(Of EpisodeInfo))
        End Try
    End Function

    Private Async Function FollowingAsync(it As MediaItem) As Task(Of MediaItem)
        Dim n = Catalog.Following(Await EpisodesOfAsync(it, False), it.Season, it.Episode, Date.UtcNow)
        Return If(n Is Nothing, Nothing, Library.Copy(it, n.Season, n.Number))
    End Function

    ' ---- continue watching

    Private Sub ShowStrip()
        Dim cards As New List(Of ContinueStrip.Card)
        If tFind.Text = "" Then
            For Each e In _lib.Latest().Take(12)
                Dim left = Math.Max(1, (e.Length - e.At) \ 60)
                cards.Add(New ContinueStrip.Card With {.Entry = e, .Title = e.Item.Title, .Part = If(e.Length > 0, e.At / e.Length, 0),
                    .Note = String.Join(" · ", {e.Item.EpisodeCode(), If(e.At > 0 AndAlso e.Length > 0, L($"{left} min left", $"ακόμα {left} λ"), L("next", "επόμενο"))}.Where(Function(x) x <> ""))})
            Next
        End If
        strip.Offline = _demo
        strip.Fill(cards)
    End Sub

    ''' <summary>A downloaded file plays at once, otherwise the same release as last time; if neither is known, the results open.</summary>
    Private Async Sub ContinueClick(e As ContinueEntry)
        If _cts IsNot Nothing OrElse _demo Then Return
        Dim kept = _down.Find(e.Item)
        If kept IsNot Nothing AndAlso kept.State = DownloadState.Done Then Await PlayAsync(Me, e.Item, kept.Release, Nothing, kept.File, kept.Subtitles) : Return
        Dim t = If(e.HasTarget, _lib.Target(e), Nothing)
        If t IsNot Nothing Then
            If Not Await NetworkReadyAsync() OrElse Not Agreed() Then Return
            Await PlayAsync(Me, e.Item, e.Release, t)
            Return
        End If
        Dim it = Library.Copy(e.Item), have = _set.Items.FirstOrDefault(Function(x) x.Key() = it.Key())
        _picked = If(have, it)
        ShowItem()
    End Sub

    Private Async Function NetworkReadyAsync() As Task(Of Boolean)
        If _set.Net = NetMode.Direct OrElse (Await NetEngine.StatusAsync()).Up Then Return True
        Say(L("The chosen network is down, so nothing is sent. See Network.", "Το δίκτυο που διάλεξες είναι εκτός, οπότε δεν στέλνεται τίποτα. Δες το «Δίκτυο»."), True)
        Return False
    End Function

    ' ---- a whole season

    Private _seasonBusy As Boolean
    Private ReadOnly _seasonText As String = L("Download season", "Λήψη σεζόν")

    Private Async Sub SeasonClick(o As Object, e As EventArgs)
        If _seasonBusy Then _cts?.Cancel() : Return
        Dim it = Current, s = TryCast(cSeason.SelectedItem, SeasonEntry)
        If it Is Nothing OrElse s Is Nothing OrElse _shown Is Nothing OrElse _client Is Nothing OrElse _cts IsNot Nothing Then Return
        Dim todo = _shown.Where(Function(x) x.Season = s.Number AndAlso (Not x.Aired.HasValue OrElse x.Aired.Value <= Date.UtcNow)).
            Select(Function(x) Library.Copy(it, x.Season, x.Number)).Where(Function(x) _down.Find(x) Is Nothing).ToList()
        If todo.Count = 0 Then Say(L("All its episodes are already in Downloads.", "Όλα τα επεισόδιά της είναι ήδη στις Λήψεις.")) : ShowDownloads() : Return
        If Not Agreed() Then Return
        Dim name = Library.Copy(it, s.Number, 0).Display()
        Dim plan As New List(Of (Item As MediaItem, Rel As Release)), pack As Release = Nothing, packTarget As DownloadTarget = Nothing
        _cts = New CancellationTokenSource() : _seasonBusy = True
        bar.Value = 0 : bar.Maximum = todo.Count + 1 : bar.Style = ProgressBarStyle.Blocks : bar.Visible = True
        Buttons()
        Try
            Say(L("Looking for the whole season: ", "Αναζήτηση ολόκληρης της σεζόν: ") & name)
            If todo.Count > 1 Then
                pack = Chooser.Best(Await _client.SearchAsync(Library.Copy(it, s.Number, 0), _set.Quality, _cts.Token), True)
                If pack IsNot Nothing Then packTarget = Await _client.ResolveAsync(pack, _cts.Token)
            End If
            For i = 0 To todo.Count - 1
                If pack IsNot Nothing Then plan.Add((todo(i), pack)) : Continue For
                Say(L("Searching", "Αναζήτηση") & $" {i + 1}/{todo.Count}: {todo(i).Display()}")
                bar.Value = i + 1
                Dim r = Chooser.Best(Await _client.SearchAsync(todo(i), _set.Quality, _cts.Token), False)
                If r IsNot Nothing Then plan.Add((todo(i), r))
            Next
            If _closing Then Return
            If plan.Count = 0 Then Say(L("No good release was found for this season.", "Δεν βρέθηκε καλή έκδοση για αυτή τη σεζόν."), True) : Return
            Dim size = TextTools.FormatSize(If(pack IsNot Nothing, pack.Size, plan.Sum(Function(x) x.Rel.Size)))
            If MessageBox.Show(Me, name & vbCrLf & vbCrLf & L($"{plan.Count} episodes with subtitles, about {size}.", $"{plan.Count} επεισόδια με υπότιτλους, περίπου {size}.") &
                               If(plan.Count < todo.Count, vbCrLf & L($"{todo.Count - plan.Count} were not found.", $"Δεν βρέθηκαν {todo.Count - plan.Count}."), "") & vbCrLf & vbCrLf & L("Download them?", "Να κατέβουν;"),
                               "CineScout", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Say(L("Nothing was downloaded.", "Δεν κατέβηκε τίποτα.")) : Return
            Dim failed = 0
            For Each x In plan
                Try
                    _down.Add(x.Item, x.Rel.Title, If(packTarget, Await _client.ResolveAsync(x.Rel, _cts.Token)), DownloadsPage.Root(_set))
                Catch ex As Exception When (TypeOf ex Is ProwlarrException OrElse TypeOf ex Is Net.Http.HttpRequestException) AndAlso Not _cts.IsCancellationRequested
                    failed += 1
                End Try
            Next
            Say(L($"Downloading {plan.Count - failed} episodes, with subtitles.", $"Κατεβαίνουν {plan.Count - failed} επεισόδια, μαζί με υπότιτλους.") & If(failed > 0, L($" {failed} links did not open.", $" {failed} σύνδεσμοι δεν άνοιξαν."), ""), failed > 0)
            ShowDownloads()
        Catch ex As OperationCanceledException When _cts.IsCancellationRequested
            If Not _closing Then Say(L("Stopped", "Διακόπηκε"))
        Catch ex As Exception
            If Not _closing Then Say(Ui.Explain(ex), True)
        Finally
            _cts.Dispose() : _cts = Nothing : _seasonBusy = False
            If Not _closing Then bar.Visible = False : Buttons()
        End Try
    End Sub

    ' ---- new episodes

    Private Async Function LookForEpisodesAsync() As Task
        If Not _set.Alerts OrElse Date.Now < _nextAlerts OrElse _demo Then Return
        _nextAlerts = Date.Now.AddHours(3)
        Dim found As New List(Of (Item As MediaItem, Ep As EpisodeInfo))
        For Each it In _set.Items.Concat(_set.Continues.Select(Function(c) c.Item)).Where(Function(x) x.Kind = MediaKind.Series).DistinctBy(Function(x) Library.SeriesKey(x)).ToArray()
            Dim newest = EpisodeAlerts.Newest(Await EpisodesOfAsync(it, True), Date.UtcNow)
            If _closing Then Return
            If newest Is Nothing Then Continue For
            Dim k = Library.SeriesKey(it), told = ""
            _set.Told.TryGetValue(k, told)
            If EpisodeAlerts.IsNews(newest, If(told, "")) Then found.Add((it, newest)) : _news.Add(k)
            _set.Told(k) = EpisodeAlerts.Code(newest)
        Next
        SaveNow()
        If found.Count = 0 Then Return
        For Each it In _set.Items
            Repaint(it)
        Next
        MakeTray()
        If _tray Is Nothing Then Return
        _trayItem = Library.Copy(found(0).Item, found(0).Ep.Season, found(0).Ep.Number)
        _tray.Visible = True
        _tray.ShowBalloonTip(15000, If(found.Count = 1, L("New episode", "Νέο επεισόδιο"), L("New episodes", "Νέα επεισόδια")),
            String.Join(vbCrLf, found.Take(4).Select(Function(x) Library.Copy(x.Item, x.Ep.Season, x.Ep.Number).Title & " " & Library.Copy(x.Item, x.Ep.Season, x.Ep.Number).EpisodeCode() & If(x.Ep.Title = "", "", " · " & x.Ep.Title))), ToolTipIcon.None)
        Say(L("New episode: ", "Νέο επεισόδιο: ") & _trayItem.Display())
    End Function

    Private Sub OpenNews()
        If Not StaysOn() Then _tray.Visible = False
        ShowMe()
        If _trayItem Is Nothing OrElse _cts IsNot Nothing OrElse Not CanFocus Then Return
        ShowTab(True)
        _picked = _trayItem : ShowItem()
        _trayItem = Nothing
    End Sub

    ' ---- settings and sync

    Private Sub SettingsClick(o As Object, e As EventArgs)
        Dim lang = Ui.Greek, tmdb = _set.TmdbKey, blank = _set.HideBlank, streamIn = _set.StreamIn
        Dim f As SettingsForm = Nothing
        f = New SettingsForm(_set, Function() SaveLogAsync(f))
        f.ShowDialog(Me) : f.Dispose()
        Catalog.SubtitleLanguages = _set.Languages() : Catalog.SubdlKey = _set.SubdlKey.Trim() : Catalog.SubdlRefused = False
        DebugLog.Enabled = _set.DebugLog : HideSecrets()
        SaveNow() : StartSync()
        If _set.StreamIn <> streamIn Then Dim old = Task.Run(Sub() StreamFolder.Clean(StreamFolder.Inside(streamIn)))
        If _set.TmdbKey <> tmdb Then ForgetInfos()
        If _set.HideBlank <> blank Then grid.HideBlank = _set.HideBlank : Dim c = LoadCatalog(True)
        If _server.WantDebug <> _set.DebugLog Then Dim t = ConnectAsync()
        If _set.Alerts Then _nextAlerts = Date.Now
        If (_set.Language = "el") <> lang AndAlso _set.Language <> "" Then Program.Restart = True : Close()
    End Sub

    ''' <summary>One QR code for both: Prowlarr, when it is open to the home network, and the sync.</summary>
    Private Sub InstallAndroid()
        StartSync()
        Dim ip = Home.Address(), again = False
        Using f As New InstallForm(If(ip = "" OrElse _sync Is Nothing, "", ip & ":" & _sync.Port))
            again = f.ShowDialog(Me) = DialogResult.Yes
        End Using
        If again Then ConnectPhone(Me)
    End Sub

    Public Sub ConnectPhone(owner As Form)
        _set.SyncOn = True
        StartSync()
        Dim ip = Home.Address()
        If ip = "" Then
            MessageBox.Show(owner, L("This computer has no home network connection.", "Ο υπολογιστής δεν έχει σύνδεση στο δίκτυο του σπιτιού."), "CineScout", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim text = PairText(ip)
        Using f As New ConnectForm(text, ip, text.Contains("&k="), _sync)
            f.ShowDialog(owner)
        End Using
    End Sub

    Private Shared ReadOnly Property TableFile As String
        Get
            Return Path.Combine(Settings.DataDir, "sync.json")
        End Get
    End Property

    Private Sub LoadTable()
        If _table IsNot Nothing Then Return
        Try
            If File.Exists(TableFile) Then _table = SyncTable.FromJson(File.ReadAllText(TableFile))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is Text.Json.JsonException OrElse TypeOf ex Is InvalidOperationException
        End Try
        If _table Is Nothing Then _table = New SyncTable()
    End Sub

    ''' <summary>Notes the changes of this computer with their time. Called whenever something is saved.</summary>
    Private Sub TrackChanges()
        If _table Is Nothing Then Return
        If _table.Track(_lib.Snapshot(_set.Items), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) Then SaveTable()
    End Sub

    Private Sub SaveTable()
        Try
            Dim t = TableFile & ".tmp"
            File.WriteAllText(t, _table.ToJson())
            File.Move(t, TableFile, True)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    ''' <summary>The phone's table comes in on another thread; the joining happens on the window's own.</summary>
    Private Function MergeAsync(json As String) As Task(Of String)
        Dim other = SyncTable.FromJson(json)
        Dim done As New TaskCompletionSource(Of String)(TaskCreationOptions.RunContinuationsAsynchronously)
        If _closing OrElse Not IsHandleCreated OrElse Not _set.SyncOn Then Throw New InvalidOperationException()
        BeginInvoke(Sub()
                        Try
                            TrackChanges()
                            If _table.Merge(other, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) Then
                                _lib.Apply(_table, _set.Items)
                                SaveTable() : SaveNow()
                                FillList(If(_discover, Nothing, Current)) : MarkEpisodes() : ShowStrip() : Buttons()
                            End If
                            _set.LastSync = Date.Now
                            done.SetResult(_table.ToJson())
                        Catch ex As Exception
                            done.SetException(ex)
                        End Try
                    End Sub)
        Return done.Task.WaitAsync(TimeSpan.FromSeconds(15))
    End Function
End Class
