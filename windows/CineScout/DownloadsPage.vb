Imports System.ComponentModel

''' <summary>The page with the downloads: what comes down, and under which address the torrents are seen.</summary>
Public Class DownloadsPage
    Inherits TableLayoutPanel

    Private ReadOnly _set As Settings
    Private _man As DownloadManager
    Private ReadOnly _play As Action(Of DownloadItem)
    Private ReadOnly g As New DownloadList With {.Dock = DockStyle.Fill}
    Private ReadOnly net As New AddressBar With {.Dock = DockStyle.Fill}
    Private ReadOnly bPlay, bFolder, bPause, bRemove, bWhere As Button
    Private ReadOnly lWhere As Label = Ui.Lbl("", Ui.Dim2), lNone As Label = Ui.Lbl("", Ui.Dim2, 11)
    Private _demo As Boolean

    ''' <summary>The address that a web page sees through the same way, with its country. "" = no answer.</summary>
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property Address As String = ""
    ''' <summary>The chosen card or WireGuard; "" = the normal connection.</summary>
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property Way As String = ""
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property Asked As Boolean

    Public Sub New(s As Settings, man As DownloadManager, play As Action(Of DownloadItem))
        _set = s : _man = man : _play = play
        bPlay = Ui.Btn(L("Play", "Αναπαραγωγή"), Sub() PlayChosen(), True)
        bPause = Ui.Btn(L("Pause", "Παύση"), AddressOf PauseClick)
        bFolder = Ui.Btn(L("Show in folder", "Εμφάνιση στον φάκελο"), AddressOf FolderClick)
        bRemove = Ui.Btn(L("Remove", "Αφαίρεση"), AddressOf RemoveClick)
        bWhere = Ui.Btn(L("Change folder…", "Αλλαγή φακέλου…"), AddressOf WhereClick)
        AddHandler g.Changed, Sub() Buttons()
        AddHandler g.DoubleClick, Sub() PlayChosen()
        lNone.Text = L("Nothing here yet. Open a title and press Download.", "Τίποτα ακόμα. Άνοιξε έναν τίτλο και πάτησε «Λήψη».")
        lNone.AutoSize = False : lNone.Dock = DockStyle.Fill : lNone.TextAlign = ContentAlignment.MiddleCenter
        Dim host As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 0, 10)}
        host.Controls.Add(lNone) : host.Controls.Add(g)
        Dock = DockStyle.Fill : ColumnCount = 1 : RowCount = 5 : Padding = New Padding(16, 14, 16, 0) : Margin = New Padding(0)
        For Each r In {SizeType.AutoSize, SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize, SizeType.AutoSize}
            RowStyles.Add(New RowStyle(r, 100))
        Next
        Dim head = Ui.Lbl(L("Downloads", "Λήψεις"), size:=17, bold:=True) : head.Margin = New Padding(0, 0, 0, 10)
        lWhere.Margin = New Padding(0, 9, 0, 0)
        Controls.Add(head, 0, 0) : Controls.Add(net, 0, 1) : Controls.Add(host, 0, 2)
        Controls.Add(Ui.Flow(bPlay, bPause, bFolder, bRemove), 0, 3) : Controls.Add(Ui.Flow(bWhere, lWhere), 0, 4)
    End Sub

    Private ReadOnly Property Chosen As DownloadItem
        Get
            Return g.Chosen
        End Get
    End Property

    Public Shared Function StateText(d As DownloadItem) As String
        Select Case d.State
            Case DownloadState.Waiting : Return L("Waiting its turn", "Περιμένει τη σειρά του")
            Case DownloadState.Finding : Return L("Looking for sources…", "Αναζήτηση πηγών…")
            Case DownloadState.Paused : Return L("Paused", "Σε παύση") & If(d.Percent > 0, $" · {d.Percent}%", "")
            Case DownloadState.Failed : Return Ui.Explain(New NetException(d.ErrorCode, d.ErrorText))
            Case DownloadState.Done
                If d.Subtitles.Count > 0 Then Return L("Ready · subtitles: ", "Έτοιμο · υπότιτλοι: ") & String.Join(", ", d.Subtitles.Select(Function(f) Languages.OfFile(f)))
                Return If(d.SubtitleTries < 6, L("Ready · looking for subtitles…", "Έτοιμο · αναζήτηση υποτίτλων…"), L("Ready · no subtitles found", "Έτοιμο · δεν βρέθηκαν υπότιτλοι"))
        End Select
        Dim left = If(d.Speed > 20000, TimeSpan.FromSeconds((d.Size - d.Have) / d.Speed), TimeSpan.Zero)
        Return $"{d.Percent}% · " & If(d.Speed > 0, TextTools.FormatSize(d.Speed) & "/s", L("no data right now", "χωρίς δεδομένα τώρα")) &
            If(left > TimeSpan.Zero AndAlso left.TotalHours < 48, " · " & If(left.TotalHours >= 1, $"{Math.Floor(left.TotalHours):0}{L(" h ", " ώ ")}{left.Minutes}{L(" min", " λ")}", $"{Math.Max(1, Math.Ceiling(left.TotalMinutes)):0}{L(" min", " λ")}"), "")
    End Function

    Public Sub Fill()
        If IsDisposed Then Return
        g.SetAll(_man.Items, Function(d) Seen(d))
        g.Visible = _man.Items.Count > 0 : lNone.Visible = _man.Items.Count = 0
        If Not _demo Then lWhere.Text = Root(_set)
        ShowAddress()
        Buttons()
    End Sub

    ''' <summary>What the other people of this torrent say. Another address than the web page saw is worth a second look.</summary>
    Private Function Seen(d As DownloadItem) As (Text As String, Color As Color)
        If d.Odd <> "" Then Return ("⚠ " & L("May not be the movie. ", "Ίσως δεν είναι η ταινία. ") & FakeTexts.Explain(d.Odd), Ui.Tan)
        If Not d.Active OrElse d.State = DownloadState.Waiting Then Return ("", Ui.Dim2)
        If d.Seen = "" Then Return (L("IP: nobody connected yet", "IP: δεν συνδέθηκε κανείς ακόμα"), Ui.Dim2)
        Dim same = Address = "" OrElse Address.StartsWith(d.Seen & " ", StringComparison.Ordinal)
        Return ("IP " & d.Seen & If(d.SeenElse = "", "", ", " & d.SeenElse) & " · " & If(d.SeenBy = 1, L("seen by 1 person", "τη βλέπει 1 άτομο"), L($"seen by {d.SeenBy} people", $"τη βλέπουν {d.SeenBy} άτομα")),
                If(Way = "" OrElse Not same OrElse d.SeenElse <> "", Ui.Tan, Ui.Good))
    End Function

    Private Sub ShowAddress()
        If Not Asked Then net.SetText(L("Checking your address…", "Έλεγχος της διεύθυνσής σου…"), "", Ui.Dim2) : Return
        If Way = "" Then
            net.SetText(L("Torrents are seen as ", "Τα torrent φαίνονται ως ") & If(Address = "", "–", Address),
                L("This is your normal connection. To hide it, choose your VPN in Network.", "Αυτή είναι η κανονική σου σύνδεση. Για να μη φαίνεται, διάλεξε το VPN σου στο «Δίκτυο»."), Ui.Tan)
        ElseIf Address = "" Then
            net.SetText(Way & L(" does not answer", " δεν απαντά"), L("Downloads wait. Nothing goes out another way.", "Οι λήψεις περιμένουν. Τίποτα δεν βγαίνει από αλλού."), Ui.Bad)
        Else
            Dim other = _man.Items.Any(Function(d) d.Active AndAlso d.Seen <> "" AndAlso (d.SeenElse <> "" OrElse Not Address.StartsWith(d.Seen & " ", StringComparison.Ordinal)))
            net.SetText(L("Torrents are seen as ", "Τα torrent φαίνονται ως ") & Address,
                If(other, L("Some people in the torrents see another address, shown below. Check that it belongs to your VPN too.", "Κάποιοι στα torrent βλέπουν άλλη διεύθυνση, φαίνεται πιο κάτω. Δες αν ανήκει κι αυτή στο VPN σου."),
                L($"Only through {Way}. If it goes down, downloads stop and nothing goes out another way.", $"Μόνο από {Way}. Αν πέσει, οι λήψεις σταματούν και τίποτα δεν βγαίνει από αλλού.")), If(other, Ui.Tan, Ui.Good))
        End If
    End Sub

    Private Sub Buttons()
        Dim d = Chosen
        bPlay.Enabled = d IsNot Nothing AndAlso d.State = DownloadState.Done
        bFolder.Enabled = d IsNot Nothing AndAlso d.State = DownloadState.Done
        bRemove.Enabled = d IsNot Nothing
        bPause.Enabled = d IsNot Nothing AndAlso d.State <> DownloadState.Done
        bPause.Text = If(d IsNot Nothing AndAlso d.State = DownloadState.Failed, L("Try again", "Νέα προσπάθεια"), If(d IsNot Nothing AndAlso d.State = DownloadState.Paused, L("Continue", "Συνέχεια"), L("Pause", "Παύση")))
    End Sub

    ''' <summary>The folder for new downloads.</summary>
    Public Shared Function Root(s As Settings) As String
        If s.DownloadFolder <> "" Then Return s.DownloadFolder
        Dim v = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
        Return Path.Combine(If(v = "", AppContext.BaseDirectory, v), "CineScout")
    End Function

    Private Function StillThere(d As DownloadItem) As Boolean
        If File.Exists(d.File) Then Return True
        MessageBox.Show(FindForm(), L("The video is no longer there:", "Το βίντεο δεν υπάρχει πια εκεί:") & vbCrLf & d.File, "CineScout", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Return False
    End Function

    Private Sub PlayChosen()
        Dim d = Chosen
        If d IsNot Nothing AndAlso d.State = DownloadState.Done AndAlso StillThere(d) Then _play(d)
    End Sub

    Private Sub FolderClick(o As Object, e As EventArgs)
        If StillThere(Chosen) Then Process.Start(New ProcessStartInfo("explorer.exe", "/select,""" & Chosen.File & """") With {.UseShellExecute = False})?.Dispose()
    End Sub

    Private Async Sub PauseClick(o As Object, e As EventArgs)
        Dim d = Chosen
        If d Is Nothing Then Return
        If d.Active Then Await _man.PauseAsync(d) Else _man.Resume(d)
        Fill()
    End Sub

    Private Async Sub RemoveClick(o As Object, e As EventArgs)
        Dim d = Chosen, files = False
        If d Is Nothing Then Return
        If d.State = DownloadState.Done Then
            Dim both As New TaskDialogButton(L("Delete the video too", "Διαγραφή και του βίντεο")), only As New TaskDialogButton(L("Only from this list", "Μόνο από τη λίστα"))
            Dim page As New TaskDialogPage With {.Caption = "CineScout", .Heading = d.Item.Display(), .Text = L("The video and its subtitles are in your folder. What should go?", "Το βίντεο και οι υπότιτλοι είναι στον φάκελό σου. Τι να αφαιρεθεί;"), .DefaultButton = only}
            page.Buttons.Add(only) : page.Buttons.Add(both) : page.Buttons.Add(TaskDialogButton.Cancel)
            Dim a = TaskDialog.ShowDialog(FindForm(), page)
            If a IsNot both AndAlso a IsNot only Then Return
            files = a Is both
        ElseIf MessageBox.Show(FindForm(), L("Stop this download and delete what has come so far?", "Να σταματήσει η λήψη και να σβηστεί ό,τι έχει κατέβει;") & vbCrLf & vbCrLf & d.Item.Display(), "CineScout", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then
            Return
        End If
        Await _man.RemoveAsync(d, files)
        Fill()
    End Sub

    Private Sub WhereClick(o As Object, e As EventArgs)
        Using f As New FolderBrowserDialog With {.Description = L("Folder for new downloads", "Φάκελος για νέες λήψεις"), .UseDescriptionForTitle = True, .SelectedPath = Root(_set)}
            If f.ShowDialog(FindForm()) = DialogResult.OK Then _set.DownloadFolder = f.SelectedPath
        End Using
        Fill()
    End Sub

    Friend Sub Demo(man As DownloadManager)
        _demo = True : _man = man : Way = "WireGuard" : Address = "203.0.113.24 (NL)" : Asked = True
        lWhere.Text = "D:\Videos\CineScout"
        g.Offline = True
        For i = 0 To man.Items.Count - 1
            g.SetPicture(man.Items(i).Id, Program.Scene(i, 200, 300))
        Next
        Fill() : g.Choose(2)
    End Sub
End Class

''' <summary>One line with a coloured dot: the address, and what it means.</summary>
Public Class AddressBar
    Inherits Control
    Private _head As String = "", _text As String = "", _color As Color = Ui.Dim2
    Private ReadOnly _big As New Font("Segoe UI", 11.5F, FontStyle.Bold)

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        Height = 64 : Margin = New Padding(0, 0, 0, 12) : AccessibleRole = AccessibleRole.StaticText
    End Sub

    Public Sub SetText(head As String, text As String, color As Color)
        If head = _head AndAlso text = _text AndAlso color = _color Then Return
        _head = head : _text = text : _color = color : AccessibleName = head & ". " & text
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics, r As New Rectangle(0, 0, Width - 1, Height - 1), d = Look.Px(Me, 10)
        g.Clear(SoftButton.Ground(Me))
        Look.Fill(g, r, Look.Px(Me, 9), Look.Mix(Ui.Panel, _color, 0.12))
        Look.Fill(g, New Rectangle(Look.Px(Me, 16), Look.Px(Me, 17), d, d), d \ 2, _color)
        Dim x = Look.Px(Me, 38), f = TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix
        TextRenderer.DrawText(g, _head, _big, New Rectangle(x, Look.Px(Me, 9), Width - x - 8, Look.Px(Me, 25)), Ui.Fore, f)
        TextRenderer.DrawText(g, _text, Font, New Rectangle(x, Look.Px(Me, 35), Width - x - 8, Look.Px(Me, 22)), Ui.Dim2, f)
    End Sub
End Class

''' <summary>The downloads as cards: poster, title, state, bar, size and the address that the others see.</summary>
Public Class DownloadList
    Inherits ScrollableControl
    Private _items As New List(Of DownloadItem), _seen As Func(Of DownloadItem, (Text As String, Color As Color)) = Function(d) ("", Ui.Dim2)
    Private ReadOnly _pics As New Dictionary(Of String, Image), _asked As New HashSet(Of String)
    Private ReadOnly _bold As New Font("Segoe UI", 11.0F, FontStyle.Bold)
    Private _hover As Integer = -1
    Public Event Changed()

    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property Offline As Boolean
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property Chosen As DownloadItem

    Public Sub New()
        SetStyle(ControlStyles.Selectable Or ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        TabStop = True : AutoScroll = True : BackColor = Ui.Back : AccessibleRole = AccessibleRole.List
        Ui.DarkBars(Me)
    End Sub

    Public Sub SetAll(items As List(Of DownloadItem), seen As Func(Of DownloadItem, (Text As String, Color As Color)))
        _items = items : _seen = seen
        If Chosen Is Nothing OrElse Not items.Contains(Chosen) Then Chosen = items.FirstOrDefault()
        Dim h = items.Count * Look.Px(Me, 104)
        If AutoScrollMinSize.Height <> h Then AutoScrollMinSize = New Size(0, h)
        Invalidate()
    End Sub

    Private Function Row(i As Integer) As Rectangle
        Return New Rectangle(0, i * Look.Px(Me, 104) + AutoScrollPosition.Y, ClientSize.Width - Look.Px(Me, 4), Look.Px(Me, 96))
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic
        Dim one = TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix, right = one Or TextFormatFlags.Right
        For i = 0 To _items.Count - 1
            Dim r = Row(i), d = _items(i)
            If r.Bottom < 0 Then Continue For
            If r.Top > ClientSize.Height Then Exit For
            Look.Fill(g, r, Look.Px(Me, 9), If(i = _hover AndAlso d IsNot Chosen, Look.Mix(Ui.Panel, Color.White, 0.04), Ui.Panel))
            If d Is Chosen Then Look.Outline(g, Rectangle.Inflate(r, -1, -1), Look.Px(Me, 9), Ui.Teal, Look.Px(Me, 2))
            Dim p As New Rectangle(r.X + Look.Px(Me, 10), r.Y + Look.Px(Me, 9), Look.Px(Me, 52), Look.Px(Me, 78)), img As Image = Nothing
            If _pics.TryGetValue(d.Id, img) Then
                Look.Picture(g, img, p, Look.Px(Me, 5))
            Else
                Look.Fill(g, p, Look.Px(Me, 5), Ui.Field)
                If _asked.Add(d.Id) Then Fetch(d)
            End If
            Dim x = p.Right + Look.Px(Me, 14), w = r.Right - x - Look.Px(Me, 16), side = Look.Px(Me, 250)
            Dim z = If(d.Size <= 0, "", If(d.State = DownloadState.Done, TextTools.FormatSize(d.Size), TextTools.FormatSize(d.Have) & " / " & TextTools.FormatSize(d.Size)))
            TextRenderer.DrawText(g, d.Item.Display(), _bold, New Rectangle(x, r.Y + Look.Px(Me, 10), w - side, Look.Px(Me, 25)), Ui.Fore, one)
            TextRenderer.DrawText(g, z, Font, New Rectangle(x + w - side, r.Y + Look.Px(Me, 12), side, Look.Px(Me, 22)), Ui.Dim2, right)
            Dim live = d.State = DownloadState.Loading OrElse (d.State = DownloadState.Paused AndAlso d.Percent > 0)
            If live Then
                Dim b As New Rectangle(x, r.Y + Look.Px(Me, 43), w, Look.Px(Me, 7))
                Look.Fill(g, b, b.Height \ 2, Ui.Field)
                b.Width = Math.Max(b.Height, CInt(b.Width * If(d.Size > 0, d.Have / d.Size, 0)))
                Look.Fill(g, b, b.Height \ 2, If(d.State = DownloadState.Paused, Ui.Dim2, Ui.Teal))
            End If
            Dim y = r.Y + Look.Px(Me, If(live, 60, 40)), s = _seen(d), sw = If(s.Text = "", 0, Math.Min(w \ 2 + Look.Px(Me, 40), Look.Px(Me, 380)))
            TextRenderer.DrawText(g, DownloadsPage.StateText(d) & If(d.State = DownloadState.Loading, " · " & d.Peers & L(" peers", " συνδέσεις"), ""), Font, New Rectangle(x, y, w - sw, Look.Px(Me, 22)),
                If(d.State = DownloadState.Done, Ui.Good, If(d.State = DownloadState.Failed, Ui.Bad, If(d.State = DownloadState.Loading, Ui.Fore, Ui.Dim2))), one)
            If sw > 0 Then TextRenderer.DrawText(g, s.Text, Font, New Rectangle(x + w - sw, y, sw, Look.Px(Me, 22)), s.Color, right)
        Next
    End Sub

    Private Async Sub Fetch(d As DownloadItem)
        If Offline Then Return
        Try
            Dim img = Await PosterGrid.PictureAsync(d.Item.ImdbId, d.Item)
            If img Is Nothing Then Return
            If IsDisposed Then img.Dispose() : Return
            _pics(d.Id) = img : Invalidate()
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is Text.Json.JsonException OrElse TypeOf ex Is ArgumentException
        End Try
    End Sub

    Friend Sub SetPicture(id As String, img As Image)
        _pics(id) = img
    End Sub

    Public Sub Choose(i As Integer)
        If i < 0 OrElse i >= _items.Count Then Return
        Chosen = _items(i)
        Dim r = Row(i)
        If r.Top < 0 Then AutoScrollPosition = New Point(0, -AutoScrollPosition.Y + r.Top)
        If r.Bottom > ClientSize.Height Then AutoScrollPosition = New Point(0, -AutoScrollPosition.Y + r.Bottom - ClientSize.Height)
        Invalidate() : RaiseEvent Changed()
    End Sub

    Private Function At(y As Integer) As Integer
        For i = 0 To _items.Count - 1
            If y >= Row(i).Top AndAlso y < Row(i).Bottom Then Return i
        Next
        Return -1
    End Function

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        Focus() : Choose(At(e.Y))
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        If At(e.Y) <> _hover Then _hover = At(e.Y) : Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        _hover = -1 : Invalidate()
    End Sub

    Protected Overrides Sub OnScroll(se As ScrollEventArgs)
        MyBase.OnScroll(se)
        Invalidate()
    End Sub

    Protected Overrides Function IsInputKey(k As Keys) As Boolean
        Return k = Keys.Up OrElse k = Keys.Down OrElse MyBase.IsInputKey(k)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If e.KeyCode = Keys.Up OrElse e.KeyCode = Keys.Down Then Choose(_items.IndexOf(Chosen) + If(e.KeyCode = Keys.Up, -1, 1)) : e.Handled = True
    End Sub
End Class
