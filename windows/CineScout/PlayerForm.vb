Imports LibVLCSharp.Shared
Imports LibVLCSharp.WinForms

''' <summary>Watch while it downloads. Everything is removed when the window closes.</summary>
Partial Public Class PlayerForm
    Inherits Form

    Private Shared _vlc As LibVLC
    Private ReadOnly _item As MediaItem
    Private ReadOnly _rel As Release
    Private ReadOnly _target As DownloadTarget
    Private ReadOnly _set As Settings
    Private ReadOnly _cts As New CancellationTokenSource()
    Private _instead As String = "", _folder As String = StreamFolder.Inside("")
    Private ReadOnly _local As String
    Private ReadOnly _own As String()
    Private _at, _len As Long
    Private _wasMax As Boolean
    Private _player As MediaPlayer
    Private _closing, _full, _dragging, _started, _showed As Boolean
    Private _subs As New List(Of SubtitleTrack)
    ''' <summary>A subtitle or "off" was picked by hand, so nothing changes by itself any more.</summary>
    Private _picked As Boolean
    ''' <summary>The place of the language of the subtitle that was put on by itself.</summary>
    Private _autoRank As Integer = Integer.MaxValue
    Private _lastMove As Date = Date.Now
    Private _lastPoint As Point
    Private _file As String = ""
    Private _asking As Boolean
    ''' <summary>Since when the picture stands still although it should play.</summary>
    Private _still As Stopwatch
    Private _stillAt As Long = -1
    Private ReadOnly _opened As Stopwatch = Stopwatch.StartNew()
    Private _stats As (Speed As Long, Peers As Integer, Percent As Integer, File As String, Known As Integer, Got As Long, TooShort As Boolean)
    Private _before As Rectangle

    Private ReadOnly view As New VideoView With {.Dock = DockStyle.Fill, .BackColor = Color.Black, .Visible = False}
    Private ReadOnly lWait As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleCenter, .ForeColor = Ui.Fore, .BackColor = Color.Black, .UseMnemonic = False}
    Private ReadOnly seek As New TrackBar With {.Dock = DockStyle.Fill, .Maximum = 1000, .TickStyle = TickStyle.None, .AutoSize = False, .Height = 30, .Enabled = False}
    Private ReadOnly vol As New TrackBar With {.Maximum = 100, .Value = 90, .Width = 110, .TickStyle = TickStyle.None, .AutoSize = False, .Height = 30, .Margin = New Padding(0, 6, 8, 0)}
    Private ReadOnly lTime As Label = Ui.Lbl("0:00"), lInfo As Label = Ui.Lbl("", Ui.Dim2), lIp As Label = Ui.Lbl("", Ui.Dim2)
    Private ReadOnly bPlay, bSub, bAudio, bTv, bFull As Button
    Private ReadOnly bars As TableLayoutPanel
    Private ReadOnly _row As FlowLayoutPanel, _line As TableLayoutPanel
    Private ReadOnly hover As New System.Windows.Forms.Timer With {.Interval = 120}
    Private _menuOpen, _cursorHidden As Boolean
    Private ReadOnly tick As New System.Windows.Forms.Timer With {.Interval = 500}

    Public Sub New(item As MediaItem, rel As Release, target As DownloadTarget, s As Settings, Optional file As String = "", Optional ownSubs As IEnumerable(Of String) = Nothing)
        _item = item : _rel = rel : _target = target : _set = s : _local = file : _own = If(ownSubs, Array.Empty(Of String)()).ToArray()
        Ui.Dress(Me)
        Text = item.Display() & " – CineScout"
        BackColor = Color.Black : ClientSize = New Size(1100, 680) : MinimumSize = New Size(960, 520) : StartPosition = FormStartPosition.CenterParent : KeyPreview = True
        bPlay = Ui.Btn(L("Pause", "Παύση"), Sub() Toggle(), True)
        bSub = Ui.Btn(L("Subtitles", "Υπότιτλοι"), AddressOf SubMenu)
        bAudio = Ui.Btn(L("Audio", "Ήχος"), AddressOf AudioMenu)
        bTv = Ui.Btn(L("TV", "TV"), AddressOf TvClick)
        bFull = Ui.Btn(L("Full screen", "Πλήρης οθόνη"), Sub() FullScreen())
        seek.AccessibleName = L("Position", "Θέση") : vol.AccessibleName = L("Volume", "Ένταση")
        Dim row = Ui.Flow(bPlay, lTime, bSub, bAudio, bTv, vol, bFull, lInfo)
        lTime.Margin = New Padding(4, 9, 12, 0) : lInfo.Margin = New Padding(8, 9, 0, 0)
        row.WrapContents = False
        Dim line As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 2, .RowCount = 1, .Height = 30, .Margin = New Padding(0)}
        line.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100)) : line.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        seek.Margin = New Padding(3, 0, 3, 0) : lIp.Margin = New Padding(6, 5, 4, 0)
        line.Controls.Add(seek, 0, 0) : line.Controls.Add(lIp, 1, 0) : _line = line
        bars = Ui.Stack(line, row) : bars.AutoSize = False : _row = row
        ' It lies over the picture, so the video does not change size when it comes and goes.
        bars.Dock = DockStyle.None : bars.BackColor = Ui.Back : bars.Padding = New Padding(10, 6, 10, 2)
        view.MediaPlayer = Nothing
        Controls.Add(view) : Controls.Add(lWait) : Controls.Add(bars)
        lWait.BringToFront() : bars.BringToFront()
        AddHandler Resize, Sub()
                                PlaceBars() : PlaceAsk()
                            End Sub
        AddHandler hover.Tick, AddressOf OnHover
        For Each b As Control In New Control() {bPlay, bSub, bAudio, bTv}
            b.Enabled = False
        Next
        AddHandler seek.MouseDown, Sub() _dragging = True
        AddHandler seek.MouseUp, Sub()
                                     _dragging = False
                                     If _player IsNot Nothing AndAlso _player.Length > 0 Then DebugLog.Write("player", $"jump from {_player.Time \ 1000} s to {CLng(seek.Value / 1000.0 * _player.Length) \ 1000} s") : _player.Time = CLng(seek.Value / 1000.0 * _player.Length)
                                 End Sub
        AddHandler vol.ValueChanged, Sub() If _player IsNot Nothing Then _player.Volume = vol.Value
        AddHandler view.DoubleClick, Sub() FullScreen()
        AddHandler view.Click, Sub() ActiveControl = Nothing
        AddHandler tick.Tick, AddressOf OnTick
        lWait.Text = L("Looking for the video…", "Αναζήτηση του βίντεο…")
    End Sub

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        If _local <> "" Then
            tick.Start() : hover.Start() : PlaceBars()
            Try
                _file = Path.GetFileName(_local)
                StartPlayer(New System.Uri(_local))
                ' The last one is the one that shows, so the first choice goes last.
                For Each f In _own.Where(Function(x) File.Exists(x)).Reverse()
                    _player.AddSlave(MediaSlaveType.Subtitle, New System.Uri(f).AbsoluteUri, _set.AutoSubtitles)
                Next
                _subs = Await Catalog.SubtitlesAsync(_item, _rel.Title, _cts.Token)
            Catch ex As Exception When _player IsNot Nothing
            Catch ex As Exception
                Fail(Ui.Explain(ex))
            End Try
            Return
        End If
        If _target Is Nothing Then Return
        WatchAddress()
        tick.Start() : hover.Start() : PlaceBars()
        Try
            Dim subsTask = Catalog.SubtitlesAsync(_item, _rel.Title, _cts.Token)
            Dim want = _set.StreamIn ' a sleeping drive takes a while
            Dim place = Await Task.Run(Function() StreamFolder.Ready(want))
            _folder = place.Folder
            If place.Instead Then
                _instead = L(" · the chosen folder is not available, the Windows temp folder is used", " · ο φάκελος που διάλεξες δεν είναι διαθέσιμος, χρησιμοποιείται ο προσωρινός των Windows")
                DebugLog.Write("player", "the chosen streaming folder can't be used, the temp folder takes its place")
            End If
            Directory.CreateDirectory(_folder)
            Dim free = StreamFolder.Free(_folder)
            If _closing Then Return
            Dim opened = Await NetEngine.OpenAsync(_target, _item.Season, _item.Episode, free, Nothing, _cts.Token, _folder, Titles(), Minutes)
            Dim url = opened.Url, inside = OwnSubsAsync(opened.Id)
            _file = opened.File
            If _closing Then Return
            If opened.Odd <> "" AndAlso Not Await AskFakeAsync(FakeTexts.Explain(opened.Odd)) OrElse _closing Then Return
            StartPlayer(New System.Uri(url))
            Try
                Dim found = Await subsTask
                _subs = _subs.Concat(found).ToList()
                If Not _closing Then Await AutoSubtitle()
            Catch ex As Exception When Not _closing
            End Try
        Catch ex As OperationCanceledException
        Catch ex As Exception
            If Not _closing Then Fail(Ui.Explain(ex))
        End Try
    End Sub

    Private Sub StartPlayer(source As System.Uri, Optional from As Integer = -1)
        _source = source
        Dim v = Vlc(_set)
        _player = New MediaPlayer(v) With {.EnableKeyInput = False, .EnableMouseInput = False}
        view.MediaPlayer = _player
        view.Visible = True : _started = True
        AddHandler _player.EndReached, Sub() Later(AddressOf Ended)
        AddHandler _player.EncounteredError, Sub() Later(Sub() Fail(L("This video can't be played.", "Αυτό το βίντεο δεν παίζει.")))
        Dim m As New Media(v, source)
        If _local <> "" Then m.AddOption(":no-sub-autodetect-file")
        Dim start = 0
        If from >= 0 Then start = If(from > 3, from + 3, 0) Else _set.Positions.TryGetValue(_item.Key(), start)
        If start > 60 OrElse from > 3 Then m.AddOption(":start-time=" & Math.Max(0, start - 5))
        If _tv IsNot Nothing Then m.AddOption($":sout=#chromecast{{ip={_tv.Address},port={_tv.Port}}}") : m.AddOption(":demux-filter=demux_chromecast")
        DebugLog.Write("player", $"play {If(_local <> "", "file", "stream")} {_file} from {start} s, TV {_tv IsNot Nothing}")
        _player.Play(m)
        m.Dispose()
        For Each b As Control In New Control() {bPlay, bSub, bAudio, bTv, seek}
            b.Enabled = True
        Next
    End Sub

    ''' <summary>A broken connection also looks like the end of the video, so the position tells which one it is.</summary>
    Private Sub Ended()
        If _len > 0 AndAlso _at < _len * 0.9 AndAlso _target IsNot Nothing Then
            Fail(L("The video stopped coming. Close this and press Watch again: it goes on from the same minute.", "Σταμάτησε να έρχεται το βίντεο. Κλείσε το και πάτησε ξανά «Προβολή»: συνεχίζει από το ίδιο λεπτό."))
            Return
        End If
        _at = _len
        Close()
    End Sub

    Private Sub Later(a As Action)
        If Not _closing AndAlso IsHandleCreated Then BeginInvoke(a)
    End Sub

    Private Sub Fail(t As String)
        DebugLog.Write("player", $"failed at {_at \ 1000} of {_len \ 1000} s: {t}")
        tick.Stop() : hover.Stop() : PointerHidden(False) : bars.Visible = True
        view.Visible = False : lWait.Visible = True : lWait.Text = t : lWait.ForeColor = Ui.Bad
    End Sub

    Private Shared Function Clock(ms As Long) As String
        Dim t = TimeSpan.FromMilliseconds(Math.Max(0, ms))
        Return If(t.TotalHours >= 1, $"{CInt(Math.Floor(t.TotalHours))}:{t.Minutes:00}:{t.Seconds:00}", $"{t.Minutes}:{t.Seconds:00}")
    End Function

    ''' <summary>The address that the other side sees, asked through the very same way that the video comes.</summary>
    Private Async Sub WatchAddress()
        Dim way = If(_set.Net = NetMode.WireGuard, "WireGuard", _set.NetCard), old = ""
        While Not _closing
            Try
                Dim ip = Await NetEngine.CheckAsync()
                If _closing Then Return
                lIp.ForeColor = If(_set.Net = NetMode.Direct, Ui.Tan, Ui.Good)
                lIp.Text = "IP " & ip & " · " & If(_set.Net = NetMode.Direct, L("normal connection", "κανονική σύνδεση"), L("only through ", "μόνο από ") & way)
            Catch ex As Exception When TypeOf ex Is NetException OrElse TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException
                If _closing Then Return
                lIp.ForeColor = Ui.Bad
                lIp.Text = If(_set.Net = NetMode.Direct, L("IP: no answer", "IP: καμία απάντηση"), way & L(": no answer, nothing goes out another way", ": καμία απάντηση, δεν βγαίνει τίποτα από αλλού"))
            End Try
            If lIp.Text <> old Then old = lIp.Text : DebugLog.Write("player", "seen from outside as " & old)
            Try
                Await Task.Delay(30000, _cts.Token)
            Catch ex As OperationCanceledException
                Return
            End Try
        End While
    End Sub

    ''' <summary>What happens while nothing can be seen yet: how many people answered and how much has come.</summary>
    Private Function Progress() As String
        If _stats.Known = 0 AndAlso _stats.Peers = 0 Then Return L("Looking for people who have it…", "Αναζήτηση για όσους το έχουν…")
        Return L($"Connected to {_stats.Peers} of {Math.Max(_stats.Known, _stats.Peers)} people", $"Σύνδεση με {_stats.Peers} από {Math.Max(_stats.Known, _stats.Peers)} άτομα") & vbCrLf &
            TextTools.FormatSize(_stats.Got).Replace("–", "0 KB") & L(" so far · ", " ως τώρα · ") & TextTools.FormatSize(_stats.Speed).Replace("–", "0 KB") & "/s"
    End Function

    ''' <summary>A picture that waits for its data looks frozen, so the bar comes up and says what happens. True while it waits.</summary>
    Private Function Waits() As Boolean
        Dim now = _player.Time, state = _player.State
        If Not _showed OrElse _tv IsNot Nothing OrElse now <> _stillAt OrElse Not (state = VLCState.Playing OrElse state = VLCState.Buffering OrElse state = VLCState.Opening) Then
            If _still IsNot Nothing AndAlso _still.ElapsedMilliseconds > 1500 Then DebugLog.Write("player", $"picture stood still for {_still.Elapsed.TotalSeconds:0.0} s at {_stillAt \ 1000} s, now {now \ 1000} s, {TextTools.FormatSize(_stats.Speed)}/s, {_stats.Peers} people")
            _stillAt = now : _still = Stopwatch.StartNew()
            Return False
        End If
        Return _still.ElapsedMilliseconds > 1200
    End Function

    Private _waits As Boolean
    ''' <summary>Once for each time that the picture stands still, the engine is told to collect more before it goes on.</summary>
    Private _toldStill As Boolean

    ''' <summary>Pictures that came too late to be shown: then it is the computer that can't keep up, not the network.</summary>
    Private Function Pictures() As String
        If _player Is Nothing Then Return ""
        Using m = _player.Media
            If m Is Nothing Then Return ""
            Dim s = m.Statistics
            Return $", pictures shown {s.DisplayedPictures}, lost {s.LostPictures}"
        End Using
    End Function

    Private Async Sub OnTick(o As Object, e As EventArgs)
        If _closing Then Return
        If Not _asking AndAlso _local = "" Then
            _asking = True
            Try
                Dim still = _waits AndAlso Not _toldStill
                _stats = Await NetEngine.StatsAsync(_cts.Token, _len \ 1000, still)
                _toldStill = _waits AndAlso (_toldStill OrElse still)
            Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is NetException
            End Try
            _asking = False
        End If
        If _closing Then Return
        Dim net = TextTools.FormatSize(_stats.Speed).Replace("–", "0 KB") & "/s · " & _stats.Peers & L(" peers", " συνδέσεις")
        If _player Is Nothing OrElse Not _showed Then
            If _player IsNot Nothing AndAlso _player.Time > 0 Then
                If Not _showed Then DebugLog.Write("player", $"first picture after {_opened.Elapsed.TotalSeconds:0.0} s, {_stats.Peers} of {_stats.Known} people, {TextTools.FormatSize(_stats.Got)}")
                _showed = True : lWait.Visible = _tv IsNot Nothing
                If _tv Is Nothing Then _player.Volume = vol.Value Else lWait.Text = L("Playing on ", "Παίζει στην ") & _tv.Name
            Else
                lWait.Text = If(_local <> "", _file, If(_file = "", L("Looking for the video…", "Αναζήτηση του βίντεο…"), L("Filling the first part…", "Γεμίζει το πρώτο κομμάτι…") & vbCrLf & _file) & vbCrLf & vbCrLf & Progress())
            End If
        End If
        lInfo.Text = If(_local <> "", "", net & If(_file = "", "", " · " & _stats.Percent & "%") & _instead)
        If _player Is Nothing Then Return
        Dim len = _player.Length
        _waits = Waits()
        If _waits AndAlso _local = "" Then lInfo.Text = L("Loading… ", "Φορτώνει… ") & lInfo.Text
        If len > 0 AndAlso _player.Time > 0 Then _at = _player.Time : _len = len
        If _stats.TooShort AndAlso _showed Then AskShort()
        If _player.IsPlaying Then Ui.StayAwake(True)
        lTime.Text = Clock(_player.Time) & " / " & Clock(len)
        If len > 0 AndAlso Not _dragging Then seek.Value = Math.Clamp(CInt(_player.Time * 1000 \ len), 0, 1000)
        vol.Enabled = _tv Is Nothing
        bPlay.Text = If(_player.IsPlaying, L("Pause", "Παύση"), L("Play", "Αναπαραγωγή"))
    End Sub

    Private Sub PlaceBars()
        If bars.IsDisposed OrElse ClientSize.Width < 50 Then Return
        Dim h = _line.Height + _line.Margin.Vertical + _row.PreferredSize.Height + bars.Padding.Vertical
        bars.SetBounds(0, ClientSize.Height - h, ClientSize.Width, h)
    End Sub

    ''' <summary>While the video plays, the bar and the mouse pointer go away and come back when the mouse moves.</summary>
    Private Sub OnHover(o As Object, e As EventArgs)
        If _closing Then Return
        Dim p = Cursor.Position
        If Math.Abs(p.X - _lastPoint.X) + Math.Abs(p.Y - _lastPoint.Y) > 3 Then
            _lastPoint = p
            If Bounds.Contains(p) Then _lastMove = Date.Now
        End If
        Dim show = _tv IsNot Nothing OrElse Not _showed OrElse _player Is Nothing OrElse Not _player.IsPlaying OrElse _dragging OrElse _menuOpen OrElse _waits OrElse (Date.Now - _lastMove).TotalSeconds < 2.5
        If bars.Visible <> show Then
            If Not show Then ActiveControl = Nothing
            bars.Visible = show
            If show Then PlaceBars() : bars.BringToFront()
        End If
        PointerHidden(Not show AndAlso ActiveForm Is Me AndAlso RectangleToScreen(ClientRectangle).Contains(p))
    End Sub

    ' Windows counts hides and shows, so each hide gets exactly one show.
    Private Sub PointerHidden(hide As Boolean)
        If hide = _cursorHidden Then Return
        _cursorHidden = hide
        If hide Then Cursor.Hide() Else Cursor.Show()
    End Sub

    Private Sub KeepOpen(m As ContextMenuStrip)
        _menuOpen = True
        AddHandler m.Closed, Sub()
                                 _menuOpen = False : _lastMove = Date.Now
                             End Sub
    End Sub

    Private Sub Toggle()
        If _player Is Nothing Then Return
        If _player.IsPlaying Then _player.Pause() Else _player.Play()
    End Sub

    Private Sub Jump(seconds As Integer)
        If _player IsNot Nothing AndAlso _player.Length > 0 Then DebugLog.Write("player", $"jump of {seconds} s at {_player.Time \ 1000} s") : _player.Time = Math.Clamp(_player.Time + seconds * 1000L, 0, _player.Length - 1000)
    End Sub

    Private Sub FullScreen()
        _full = Not _full
        If _full Then
            _wasMax = WindowState = FormWindowState.Maximized
            _before = If(_wasMax, RestoreBounds, Bounds)
            WindowState = FormWindowState.Normal : FormBorderStyle = FormBorderStyle.None
            Bounds = Screen.FromControl(Me).Bounds
        Else
            FormBorderStyle = FormBorderStyle.Sizable : Bounds = _before
            If _wasMax Then WindowState = FormWindowState.Maximized
        End If
        _lastMove = Date.Now
    End Sub

    ' Here and not in KeyDown, because a focused button or slider would take the arrow keys.
    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        If keyData <> Keys.Escape AndAlso keyData <> Keys.F AndAlso keyData <> Keys.F11 Then _lastMove = Date.Now
        If _ask IsNot Nothing AndAlso keyData <> Keys.Escape Then Return MyBase.ProcessCmdKey(msg, keyData)
        Select Case keyData
            Case Keys.Space : Toggle()
            Case Keys.F, Keys.F11 : FullScreen()
            Case Keys.Escape : If _full Then FullScreen() Else Close()
            Case Keys.Left : Jump(-10)
            Case Keys.Right : Jump(10)
            Case Keys.Up : vol.Value = Math.Min(100, vol.Value + 5)
            Case Keys.Down : vol.Value = Math.Max(0, vol.Value - 5)
            Case Else : Return MyBase.ProcessCmdKey(msg, keyData)
        End Select
        Return True
    End Function

    ''' <summary>Files that came with the torrent fit best, so they go before the others as soon as they are here.</summary>
    Private Async Function OwnSubsAsync(id As String) As Task
        Try
            Dim found = Await NetEngine.SubsAsync(id, _cts.Token)
            If _closing OrElse found.Count = 0 Then Return
            _subs = found.Concat(_subs).ToList()
            Await AutoSubtitle()
        Catch ex As Exception When TypeOf ex Is NetException OrElse TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is ObjectDisposedException
        End Try
    End Function

    ''' <summary>Shows the best one: the first language, and there the torrent's own file. Changes only for something better, and never what was picked.</summary>
    Private Async Function AutoSubtitle() As Task
        If _picked OrElse Not _set.AutoSubtitles OrElse _player Is Nothing Then Return
        Dim order = _set.Languages()
        Dim rank = Function(s As SubtitleTrack) Array.IndexOf(order, s.Language) * 2 + If(s.Data Is Nothing, 1, 0)
        For Each s In _subs.OrderBy(rank).Take(4).ToList()
            If rank(s) >= _autoRank Then Return
            If Await UseSubtitle(s) Then _autoRank = rank(s) : Return
        Next
    End Function

    Private Async Function UseSubtitle(s As SubtitleTrack) As Task(Of Boolean)
        Try
            Dim f = Await Catalog.DownloadSubtitleAsync(s, Path.Combine(_folder, "subs"), _cts.Token)
            If _closing OrElse _player Is Nothing Then Return False
            _shownSub = f
            _player.AddSlave(MediaSlaveType.Subtitle, New System.Uri(f).AbsoluteUri, True)
            DebugLog.Write("player", $"subtitles {s.Language} from {If(s.Source = "", "the torrent", s.Source)}")
            Return True
        Catch ex As Exception When Not _closing
            lInfo.Text = L("The subtitles did not load.", "Οι υπότιτλοι δεν φορτώθηκαν.")
        End Try
        Return False
    End Function

    Private Sub SubtitleFile()
        Using d As New OpenFileDialog With {.Filter = "*.srt;*.ass;*.ssa;*.sub;*.vtt;*.zip|*.srt;*.ass;*.ssa;*.sub;*.vtt;*.zip"}
            If d.ShowDialog(Me) <> DialogResult.OK OrElse _player Is Nothing Then Return
            Dim f = d.FileName
            If Path.GetExtension(f).Equals(".zip", StringComparison.OrdinalIgnoreCase) Then
                Try
                    Dim one = _item.Kind = MediaKind.Series, r = SubSources.Open(File.ReadAllBytes(f), "", If(one, _item.Season, 0), If(one, _item.Episode, 0))
                    Dim folder = Path.Combine(_folder, "subs")
                    Directory.CreateDirectory(folder)
                    f = Path.Combine(folder, "sub-" & Guid.NewGuid().ToString("N").Substring(0, 8) & r.Ext)
                    File.WriteAllText(f, r.Text, New System.Text.UTF8Encoding(True))
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                    lInfo.Text = L("There are no fitting subtitles in this file.", "Δεν υπάρχουν κατάλληλοι υπότιτλοι σε αυτό το αρχείο.")
                    Return
                End Try
            End If
            _picked = True : _shownSub = f
            _player.AddSlave(MediaSlaveType.Subtitle, New System.Uri(f).AbsoluteUri, True)
        End Using
    End Sub

    Private Sub OpenSubs4Free()
        Try
            Clipboard.SetText(_item.Title)
            If _player.IsPlaying Then Toggle()
            If _full Then FullScreen()
            Ui.OpenShell("https://www.subs4free.club/")
            lInfo.Text = L("The title was copied. Open the zip with Subtitles → From a file or zip.", "Ο τίτλος αντιγράφηκε. Άνοιξε το zip με Υπότιτλοι → Από αρχείο ή zip.")
        Catch ex As Exception When TypeOf ex Is ComponentModel.Win32Exception OrElse TypeOf ex Is Runtime.InteropServices.ExternalException
        End Try
    End Sub

    Private Sub SubMenu(o As Object, e As EventArgs)
        Dim m As New ContextMenuStrip()
        For Each t In _player.SpuDescription
            Dim id = t.Id
            Dim name = If(id = -1, L("Off", "Χωρίς υπότιτλους"), t.Name)
            CType(m.Items.Add(name, Nothing, Sub()
                                               _picked = True : _player.SetSpu(id)
                                           End Sub), ToolStripMenuItem).Checked = _player.Spu = id
        Next
        m.Items.Add(New ToolStripSeparator())
        For Each lang In _set.Languages()
            Dim found = _subs.Where(Function(s) s.Language = lang).ToList()
            Dim head = New ToolStripMenuItem(Languages.Name(lang) & $" ({found.Count})") With {.Enabled = found.Count > 0}
            For Each s In found
                Dim x = s
                head.DropDownItems.Add(If(s.Source = "", L("From the torrent", "Από το torrent"), s.Source) & "  ·  " & If(s.Name = "", s.Language, s.Name.Replace("&", "&&")), Nothing, Async Sub()
                                                                                                                                                                                          _picked = True : Await UseSubtitle(x)
                                                                                                                                                                                      End Sub)
            Next
            m.Items.Add(head)
        Next
        If Catalog.SubdlRefused Then m.Items.Add(L("SubDL did not accept the key in Settings", "Το SubDL δεν δέχτηκε το κλειδί των Ρυθμίσεων")).Enabled = False
        m.Items.Add(L("From a file or zip…", "Από αρχείο ή zip…"), Nothing, Sub() SubtitleFile())
        ' This site keeps programs out, so the person looks there in the browser.
        If _set.Languages().Contains("ell") Then m.Items.Add(L("Look on subs4free, in the browser", "Ψάξε στο subs4free, στον browser"), Nothing, Sub() OpenSubs4Free())
        m.Items.Add(New ToolStripSeparator())
        m.Items.Add(L("0.5 s earlier", "0,5 δευτ. νωρίτερα"), Nothing, Sub() _player.SetSpuDelay(_player.SpuDelay - 500000))
        m.Items.Add(L("0.5 s later", "0,5 δευτ. αργότερα"), Nothing, Sub() _player.SetSpuDelay(_player.SpuDelay + 500000))
        Dim auto = CType(m.Items.Add(L("Load subtitles by themselves", "Αυτόματη φόρτωση υποτίτλων"), Nothing, Sub() _set.AutoSubtitles = Not _set.AutoSubtitles), ToolStripMenuItem)
        auto.Checked = _set.AutoSubtitles
        LookMenu(m)
        KeepOpen(m)
        m.Show(bSub, 0, -m.PreferredSize.Height)
    End Sub

    Private Sub AudioMenu(o As Object, e As EventArgs)
        Dim m As New ContextMenuStrip()
        For Each t In _player.AudioTrackDescription.Where(Function(x) x.Id <> -1) ' only what the video has, without the line that turns the sound off
            Dim id = t.Id
            CType(m.Items.Add(t.Name, Nothing, Sub() _player.SetAudioTrack(id)), ToolStripMenuItem).Checked = _player.AudioTrack = id
        Next
        If m.Items.Count = 0 Then m.Items.Add(L("This video has no audio", "Αυτό το βίντεο δεν έχει ήχο")).Enabled = False
        KeepOpen(m) : m.Show(bAudio, 0, -m.PreferredSize.Height)
    End Sub

    Public ReadOnly Property AtSeconds As Integer
        Get
            Return CInt(_at \ 1000)
        End Get
    End Property

    Public ReadOnly Property LengthSeconds As Integer
        Get
            Return CInt(_len \ 1000)
        End Get
    End Property

    Protected Overrides Async Sub OnFormClosing(e As FormClosingEventArgs)
        MyBase.OnFormClosing(e)
        If _closing Then Return
        _closing = True : e.Cancel = True
        DebugLog.Write("player", $"closed at {_at \ 1000} of {_len \ 1000} s, {_stats.Peers} peers, {_stats.Percent}% here{Pictures()}")
        tick.Stop() : hover.Stop() : PointerHidden(False) : _cts.Cancel() : Hide()
        Dim p = _player
        If p IsNot Nothing Then
            view.MediaPlayer = Nothing
            Await Task.Run(Sub()
                               p.Stop()
                               p.Dispose()
                           End Sub)
        End If
        If _target IsNot Nothing Then Await NetEngine.StopWatchingAsync()
        Close()
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        MyBase.OnFormClosed(e)
        tick.Dispose() : hover.Dispose()
    End Sub

    ''' <summary>For the README picture, without a video.</summary>
    Friend Sub Demo(frame As Image)
        tick.Stop()
        lWait.Visible = False : view.Visible = False
        Dim p As New PictureBox With {.Dock = DockStyle.Fill, .Image = frame, .SizeMode = PictureBoxSizeMode.Zoom, .BackColor = Color.Black}
        Controls.Add(p) : p.BringToFront() : PlaceBars() : bars.BringToFront()
        lTime.Text = "0:42:10 / 2:28:00" : lInfo.Text = "4.2 MB/s · 38" & L(" peers", " συνδέσεις") & " · 41%" : lIp.ForeColor = Ui.Good : lIp.Text = "IP 203.0.113.7 (NL) · " & L("only through ", "μόνο από ") & "MyVPN" : seek.Value = 285
        For Each b As Control In New Control() {bPlay, bSub, bAudio, bTv, seek}
            b.Enabled = True
        Next
    End Sub

    ''' <summary>For the automatic check: a file instead of a torrent.</summary>
    Friend Sub PlayFile(path As String)
        tick.Start() : hover.Start() : PlaceBars()
        StartPlayer(New System.Uri(path))
    End Sub

    Friend Function Report() As (Time As Long, Bar As Boolean, BarHeight As Integer, Video As Size, Inside As Size)
        Return (If(_player Is Nothing, 0, _player.Time), bars.Visible, bars.Height, view.Size, ClientSize)
    End Function
End Class
