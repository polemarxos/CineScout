Imports LibVLCSharp.Shared

''' <summary>Showing the video on a TV (Chromecast), and the look of the subtitles.</summary>
Partial Public Class PlayerForm
    Private Shared _look As String = ""
    Private ReadOnly _tvs As New List(Of TvInfo)
    Private _tv As TvInfo
    Private _finding As Boolean
    Private _tvMenu As ContextMenuStrip
    Private _source As System.Uri
    Private _shownSub As String = ""
    Private _switching As Boolean

    ''' <summary>One VLC for the whole app. The look of the subtitles can only be given when it starts, so another look means another VLC.</summary>
    Private Shared Function Vlc(s As Settings) As LibVLC
        Dim c = Settings.SubColors(Math.Clamp(s.SubColor, 0, 3))
        Dim look = $"{s.SubSize}|{s.SubColor}|{s.SubBox}"
        If _vlc IsNot Nothing AndAlso look = _look Then Return _vlc
        If _vlc Is Nothing Then LibVLCSharp.Shared.Core.Initialize() Else _vlc.Dispose()
        _look = look
        _vlc = New LibVLC("--no-video-title-show", "--network-caching=2500", "--subsdec-encoding=UTF-8", "--no-snapshot-preview", "--sout-chromecast-show-perf-warning=0",
            "--freetype-rel-fontsize=" & {20, 16, 13, 10}(Math.Clamp(s.SubSize, 0, 3)), "--freetype-color=" & (c.R * 65536 + c.G * 256 + c.B), "--freetype-background-opacity=" & If(s.SubBox, 170, 0))
        Dim left = 3000
        AddHandler _vlc.Log, Sub(o, a)
                                 If a.Level >= LogLevel.Warning AndAlso left > 0 Then left -= 1 : DebugLog.Write("vlc", a.Level.ToString() & " " & a.Module & ": " & a.Message)
                             End Sub
        Return _vlc
    End Function

    ''' <summary>Stops, and goes on from the same second: on another screen or with another look.</summary>
    Private Async Function AgainAsync(change As Action) As Task
        If _switching OrElse _closing OrElse _player Is Nothing Then Return
        _switching = True
        For Each b As Control In New Control() {bPlay, bSub, bAudio, bTv, seek}
            b.Enabled = False
        Next
        Dim old = _player, at = CInt(_at \ 1000)
        _player = Nothing : view.MediaPlayer = Nothing
        Await Task.Run(Sub()
                           old.Stop()
                           old.Dispose()
                       End Sub)
        If Not _closing Then
            change()
            _showed = False : lWait.ForeColor = Ui.Fore : lWait.Visible = True
            StartPlayer(_source, at)
            Dim subs = If(_shownSub <> "", {_shownSub}, _own.Where(Function(x) File.Exists(x)).Reverse().ToArray())
            For Each f In subs
                _player.AddSlave(MediaSlaveType.Subtitle, New System.Uri(f).AbsoluteUri, True)
            Next
        End If
        _switching = False
    End Function

    Private Sub TvClick(o As Object, e As EventArgs)
        Dim m As New ContextMenuStrip()
        CType(m.Items.Add(L("This computer", "Αυτός ο υπολογιστής"), Nothing, Async Sub() Await UseTvAsync(Nothing)), ToolStripMenuItem).Checked = _tv Is Nothing
        m.Items.Add(New ToolStripSeparator())
        m.Items.Add(L("Looking for TVs with Chromecast…", "Αναζήτηση για τηλεοράσεις με Chromecast…")).Enabled = False
        _tvMenu = m
        For Each r In _tvs
            Offer(r)
        Next
        KeepOpen(m)
        m.Show(bTv, 0, -m.PreferredSize.Height)
        FindTvs()
    End Sub

    ''' <summary>Looks for as long as the menu is open.</summary>
    Private Async Sub FindTvs()
        If _finding Then Return
        _finding = True
        Try
            For i = 1 To 10
                If _closing OrElse _tvMenu Is Nothing OrElse _tvMenu.IsDisposed OrElse Not _tvMenu.Visible Then Exit For
                For Each t In Await NetEngine.TvsAsync(_cts.Token)
                    If Not _tvs.Any(Function(x) x.Name = t.Name) Then DebugLog.Write("tv", $"found {t.Name} at {t.Address}:{t.Port}")
                    Found(t)
                Next
            Next
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is NetException
        End Try
        _finding = False
    End Sub

    Private Sub Found(r As TvInfo)
        If _closing OrElse _tvs.Any(Function(x) x.Name = r.Name) Then Return
        _tvs.Add(r)
        If _tvMenu IsNot Nothing AndAlso Not _tvMenu.IsDisposed AndAlso _tvMenu.Visible Then
            Offer(r)
            _tvMenu.Show(bTv, 0, -_tvMenu.PreferredSize.Height)
        End If
    End Sub

    Private Sub Offer(r As TvInfo)
        Dim i As New ToolStripMenuItem(r.Name.Replace("&", "&&"), Nothing, Async Sub() Await UseTvAsync(r)) With {.Checked = _tv IsNot Nothing AndAlso _tv.Name = r.Name}
        _tvMenu.Items.Insert(_tvMenu.Items.Count - 1, i)
    End Sub

    Private Async Function UseTvAsync(r As TvInfo) As Task
        If If(r?.Name, "") = If(_tv?.Name, "") Then Return
        DebugLog.Write("tv", "send to " & If(r Is Nothing, "this computer", $"{r.Name} at {r.Address}:{r.Port}"))
        Await AgainAsync(Sub() _tv = r)
    End Function

    ''' <summary>Size, colour and box right in the player. The settings page has the same.</summary>
    Private Sub LookMenu(m As ContextMenuStrip)
        Dim size = New ToolStripMenuItem(L("Size", "Μέγεθος")), color = New ToolStripMenuItem(L("Colour", "Χρώμα"))
        Dim k = 0
        For Each t In {L("Small", "Μικρό"), L("Normal", "Κανονικό"), L("Large", "Μεγάλο"), L("Very large", "Πολύ μεγάλο")}
            Dim n = k
            size.DropDownItems.Add(New ToolStripMenuItem(t, Nothing, Async Sub() Await AgainAsync(Sub() _set.SubSize = n)) With {.Checked = _set.SubSize = n})
            k += 1
        Next
        k = 0
        For Each t In {L("White", "Λευκό"), L("Yellow", "Κίτρινο"), L("Light green", "Ανοιχτό πράσινο"), L("Light blue", "Γαλάζιο")}
            Dim n = k
            color.DropDownItems.Add(New ToolStripMenuItem(t, Nothing, Async Sub() Await AgainAsync(Sub() _set.SubColor = n)) With {.Checked = _set.SubColor = n})
            k += 1
        Next
        m.Items.Add(size) : m.Items.Add(color)
        m.Items.Add(New ToolStripMenuItem(L("Dark box", "Σκούρο πλαίσιο"), Nothing, Async Sub() Await AgainAsync(Sub() _set.SubBox = Not _set.SubBox)) With {.Checked = _set.SubBox})
    End Sub

    ''' <summary>For the automatic check: waits for a TV, or takes the address, and sends the video to it.</summary>
    Friend Async Function CastTest(seconds As Integer, address As String) As Task(Of String)
        Dim before = _at
        _player.Pause() ' the test video is short
        If address <> "" Then
            _tvs.Add(New TvInfo With {.Name = address, .Address = address, .Port = 8009})
        Else
            TvClick(Me, EventArgs.Empty)
            For i = 1 To seconds * 5
                If _tvs.Count > 0 Then Exit For
                Await Task.Delay(200)
            Next
            If _tvs.Count = 0 Then Return "no TV found"
            _tvMenu.Close()
        End If
        Await UseTvAsync(_tvs(0))
        For i = 1 To 75
            Await Task.Delay(200)
            If _closing OrElse (_player IsNot Nothing AndAlso _showed AndAlso _at > before + 3000) Then Exit For
        Next
        Await Task.Delay(2000)
        Return $"tv={_tv?.Name} address={_tv?.Address} from={before} at={_at} text={lWait.Text.Replace(vbCrLf, " ")}"
    End Function
End Class
