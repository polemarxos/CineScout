''' <summary>The list of downloads. It can stay open next to the main window.</summary>
Public Class DownloadsForm
    Inherits Form

    Private ReadOnly _set As Settings
    Private ReadOnly _man As DownloadManager
    Private ReadOnly _play As Action(Of DownloadItem)
    Private ReadOnly g As DataGridView = Ui.Grid()
    Private ReadOnly bPlay, bFolder, bPause, bRemove, bWhere As Button
    Private ReadOnly lWhere As Label = Ui.Lbl("", Ui.Dim2), lNone As Label = Ui.Lbl("", Ui.Dim2, 11)
    Private ReadOnly _timer As New System.Windows.Forms.Timer With {.Interval = 1000}

    Public Sub New(s As Settings, man As DownloadManager, play As Action(Of DownloadItem))
        _set = s : _man = man : _play = play
        Ui.Dress(Me)
        Text = L("Downloads", "Λήψεις") & " – CineScout"
        ClientSize = New Size(900, 440) : MinimumSize = New Size(700, 320) : StartPosition = FormStartPosition.CenterParent : KeyPreview = True
        bPlay = Ui.Btn(L("Play", "Αναπαραγωγή"), Sub() PlayChosen(), True)
        bFolder = Ui.Btn(L("Show in folder", "Εμφάνιση στον φάκελο"), AddressOf FolderClick)
        bPause = Ui.Btn(L("Pause", "Παύση"), AddressOf PauseClick)
        bRemove = Ui.Btn(L("Remove", "Αφαίρεση"), AddressOf RemoveClick)
        bWhere = Ui.Btn(L("Change folder…", "Αλλαγή φακέλου…"), AddressOf WhereClick)
        Ui.Col(g, L("Title", "Τίτλος"), 100) : Ui.Col(g, L("Status", "Κατάσταση"), 90) : Ui.Col(g, L("Size", "Μέγεθος"), 0, True)
        AddHandler g.SelectionChanged, Sub() Buttons()
        AddHandler g.CellDoubleClick, Sub(o, e) If e.RowIndex >= 0 Then PlayChosen()
        AddHandler KeyDown, Sub(o, e) If e.KeyCode = Keys.Escape Then Close()
        lNone.Text = L("Nothing here yet. Choose a title and press Download.", "Τίποτα ακόμα. Διάλεξε έναν τίτλο και πάτησε «Λήψη».")
        lNone.AutoSize = False : lNone.Dock = DockStyle.Fill : lNone.TextAlign = ContentAlignment.MiddleCenter : lNone.BackColor = Ui.Panel
        Dim host As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 0, 10), .BackColor = Ui.Panel}
        host.Controls.Add(lNone) : host.Controls.Add(g)
        Dim t As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3, .Padding = New Padding(14, 14, 14, 6)}
        t.RowStyles.Add(New RowStyle(SizeType.Percent, 100)) : t.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : t.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        lWhere.Margin = New Padding(0, 9, 0, 0)
        t.Controls.Add(host, 0, 0) : t.Controls.Add(Ui.Flow(bPlay, bPause, bFolder, bRemove), 0, 1) : t.Controls.Add(Ui.Flow(bWhere, lWhere), 0, 2)
        Controls.Add(t)
        AddHandler _timer.Tick, Sub() Fill()
        Fill() : _timer.Start()
    End Sub

    Private ReadOnly Property Chosen As DownloadItem
        Get
            Return TryCast(g.CurrentRow?.Tag, DownloadItem)
        End Get
    End Property

    Public Shared Function StateText(d As DownloadItem) As String
        Select Case d.State
            Case DownloadState.Waiting : Return L("Waiting its turn", "Περιμένει τη σειρά του")
            Case DownloadState.Finding : Return L("Looking for sources…", "Αναζήτηση πηγών…")
            Case DownloadState.Paused : Return L("Paused", "Σε παύση") & If(d.Percent > 0, $" · {d.Percent}%", "")
            Case DownloadState.Failed : Return Ui.Explain(New NetException(d.ErrorCode, d.ErrorText))
            Case DownloadState.Done
                If d.Subtitles.Count > 0 Then Return L("Ready · subtitles: ", "Έτοιμο · υπότιτλοι: ") & String.Join(", ", d.Subtitles.Select(Function(f) If(f.EndsWith(".el.srt", StringComparison.Ordinal), L("Greek", "Ελληνικά"), L("English", "Αγγλικά"))))
                Return If(d.SubtitleTries < 6, L("Ready · looking for subtitles…", "Έτοιμο · αναζήτηση υποτίτλων…"), L("Ready · no subtitles found", "Έτοιμο · δεν βρέθηκαν υπότιτλοι"))
        End Select
        Dim left = If(d.Speed > 20000, TimeSpan.FromSeconds((d.Size - d.Have) / d.Speed), TimeSpan.Zero)
        Return $"{d.Percent}% · " & If(d.Speed > 0, TextTools.FormatSize(d.Speed) & "/s", L("no data right now", "χωρίς δεδομένα τώρα")) &
            If(left > TimeSpan.Zero AndAlso left.TotalHours < 48, " · " & If(left.TotalHours >= 1, $"{Math.Floor(left.TotalHours):0}{L(" h ", " ώ ")}{left.Minutes}{L(" min", " λ")}", $"{Math.Max(1, Math.Ceiling(left.TotalMinutes)):0}{L(" min", " λ")}"), "")
    End Function

    Private Sub Fill()
        If IsDisposed Then Return
        Dim same = g.Rows.Count = _man.Items.Count
        For i = 0 To If(same, g.Rows.Count - 1, -1)
            If g.Rows(i).Tag IsNot _man.Items(i) Then same = False
        Next
        If Not same Then
            Dim keep = Chosen
            g.Rows.Clear()
            For Each d In _man.Items
                Dim r = g.Rows(g.Rows.Add(d.Item.Display()))
                r.Tag = d
                If d Is keep Then g.CurrentCell = r.Cells(0)
            Next
        End If
        For Each r As DataGridViewRow In g.Rows
            Dim d = CType(r.Tag, DownloadItem), t = StateText(d), z = TextTools.FormatSize(d.Size)
            If CStr(r.Cells(1).Value) <> t Then r.Cells(1).Value = t
            If CStr(r.Cells(2).Value) <> z Then r.Cells(2).Value = z
            r.Cells(1).Style.ForeColor = If(d.State = DownloadState.Done, Ui.Good, If(d.State = DownloadState.Failed, Ui.Bad, If(d.State = DownloadState.Loading, Ui.Fore, Ui.Dim2)))
        Next
        g.Visible = g.Rows.Count > 0 : lNone.Visible = g.Rows.Count = 0
        lWhere.Text = Root(_set)
        Buttons()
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
        MessageBox.Show(Me, L("The video is no longer there:", "Το βίντεο δεν υπάρχει πια εκεί:") & vbCrLf & d.File, "CineScout", MessageBoxButtons.OK, MessageBoxIcon.Information)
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
            Dim a = TaskDialog.ShowDialog(Me, page)
            If a IsNot both AndAlso a IsNot only Then Return
            files = a Is both
        ElseIf MessageBox.Show(Me, L("Stop this download and delete what has come so far?", "Να σταματήσει η λήψη και να σβηστεί ό,τι έχει κατέβει;") & vbCrLf & vbCrLf & d.Item.Display(), "CineScout", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then
            Return
        End If
        Await _man.RemoveAsync(d, files)
        Fill()
    End Sub

    Private Sub WhereClick(o As Object, e As EventArgs)
        Using f As New FolderBrowserDialog With {.Description = L("Folder for new downloads", "Φάκελος για νέες λήψεις"), .UseDescriptionForTitle = True, .SelectedPath = Root(_set)}
            If f.ShowDialog(Me) = DialogResult.OK Then _set.DownloadFolder = f.SelectedPath
        End Using
        Fill()
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        MyBase.OnFormClosed(e)
        _timer.Dispose()
    End Sub

    Friend Sub Demo()
        _timer.Stop()
        lWhere.Text = "D:\Videos\CineScout"
    End Sub
End Class
