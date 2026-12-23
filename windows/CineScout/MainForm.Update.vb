''' <summary>Looks for a new version, and installs it when the user says so.</summary>
Partial Public Class MainForm
    Private ReadOnly lVersion As New LinkLabel With {.AutoSize = True, .LinkColor = Ui.Dim2, .ActiveLinkColor = Ui.Fore, .LinkBehavior = LinkBehavior.HoverUnderline, .Margin = New Padding(12, 4, 0, 0), .Text = "CineScout " & Program.Current.ToString(3)}
    Private bUpdate As Button
    Private _update As UpdateInfo
    Private _told As String = ""
    ''' <summary>The new program, downloaded and checked, that waits for its turn.</summary>
    Private _ready As String = "", _readyFor As String = "", _afterClose As String = ""
    Private _preparing As Boolean
    ''' <summary>When it looks again: every half hour, and sooner after a try that did not work. The first look is when the app has opened.</summary>
    Private _updateLook As Date = Date.Now.AddMinutes(30)

    Private Async Function LookForUpdate(asked As Boolean) As Task
        _updateLook = Date.Now.AddMinutes(30)
        Try
            Using cts As New CancellationTokenSource(30000)
                _update = Await Updater.CheckAsync(Program.Current, cts.Token)
            End Using
            If _closing Then Return
            bUpdate.Visible = _update IsNot Nothing
            If _update IsNot Nothing Then bUpdate.Text = If(_ready <> "" AndAlso _readyFor = _update.Version.ToString(), L("Restart to update", "Επανεκκίνηση για ενημέρωση"), L("New version ", "Νέα έκδοση ") & _update.Version.ToString())
            If _update IsNot Nothing AndAlso Not asked AndAlso Not Visible AndAlso _tray IsNot Nothing AndAlso _told <> _update.Version.ToString() Then
                _told = _update.Version.ToString()
                If _tray.ContextMenuStrip.Items(0).Name <> "update" Then
                    Dim i As New ToolStripMenuItem("", Nothing, AddressOf UpdateClick) With {.Name = "update"}
                    _tray.ContextMenuStrip.Items.Insert(0, i)
                End If
                _tray.ContextMenuStrip.Items(0).Text = bUpdate.Text
                _tray.ShowBalloonTip(9000, "CineScout", bUpdate.Text, ToolTipIcon.Info)
            End If
            If _update IsNot Nothing AndAlso _set.AutoUpdate Then Dim t = PrepareAsync(_update)
            If asked Then Say(If(_update Is Nothing, L("You have the newest version.", "Έχεις τη νεότερη έκδοση."), bUpdate.Text))
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is Text.Json.JsonException
            _updateLook = Date.Now.AddMinutes(10)
            DebugLog.Write("update", "check failed: " & ex.Message)
            If asked AndAlso Not _closing Then Say(L("The check for a new version did not work: ", "Ο έλεγχος για νέα έκδοση δεν έγινε: ") & ex.Message, True)
        End Try
    End Function

    ''' <summary>Downloads the new version without a word. It goes in when CineScout closes, or at once with the button.</summary>
    Private Async Function PrepareAsync(u As UpdateInfo) As Task
        Dim v = u.Version.ToString()
        If _preparing OrElse _readyFor = v OrElse _cts IsNot Nothing Then Return
        _preparing = True
        Try
            _ready = ""
            Dim fresh = Await Updater.DownloadAsync(u, Program.UpdateDir, Nothing, _setupStop.Token)
            If _closing Then Return
            _ready = Path.Combine(fresh, "CineScout.exe") : _readyFor = v
            DebugLog.Write("update", v & " is ready")
            bUpdate.Text = L("Restart to update", "Επανεκκίνηση για ενημέρωση")
            If Visible Then Say(L($"CineScout {v} is ready. It is installed when you close the app.", $"Το CineScout {v} είναι έτοιμο. Μπαίνει όταν κλείσεις την εφαρμογή."))
        Catch ex As Exception
            DebugLog.Write("update", "download failed: " & ex.Message) ' tried again at the next check; the button still works
        Finally
            _preparing = False
        End Try
    End Function

    ''' <summary>Without a window nobody closes CineScout, so it updates when nothing goes on.</summary>
    Private Sub UpdateUnseen()
        If _ready = "" OrElse _closing OrElse Visible OrElse _cts IsNot Nothing OrElse _down.ActiveCount > 0 OrElse Not _set.AutoUpdate Then Return
        If Application.OpenForms.Cast(Of Form)().Any(Function(f) f IsNot Me AndAlso f.Visible) Then Return
        ' The copy that Windows started at boot is started again by its task within five minutes.
        Program.AfterUpdate = If(Alone, "quiet", "background") : Program.NextExe = _ready
        Close()
    End Sub

    Private Async Sub VersionClick(o As Object, e As EventArgs)
        Say(L("Looking for a new version…", "Έλεγχος για νέα έκδοση…"))
        Await LookForUpdate(True)
    End Sub

    Private Async Sub UpdateClick(o As Object, e As EventArgs)
        If _update Is Nothing OrElse _cts IsNot Nothing Then Return
        If _ready <> "" AndAlso _readyFor = _update.Version.ToString() Then Program.NextExe = _ready : Close() : Return
        If _preparing Then Say(L("The new version is on its way.", "Η νέα έκδοση κατεβαίνει.")) : Return
        Dim notes = _update.Notes.Trim()
        If notes.Length > 900 Then notes = notes.Substring(0, 900) & "…"
        If MessageBox.Show(If(Visible, Me, Nothing), bUpdate.Text & vbCrLf & vbCrLf & notes & vbCrLf & vbCrLf & L("Install it now? CineScout will restart. Your list, settings and Prowlarr stay.", "Να εγκατασταθεί τώρα; Το CineScout θα ξεκινήσει ξανά. Η λίστα, οι ρυθμίσεις και το Prowlarr μένουν."),
                           "CineScout", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
        _cts = New CancellationTokenSource()
        bar.Style = ProgressBarStyle.Blocks : bar.Value = 0 : bar.Maximum = 100 : bar.Visible = True
        Buttons() : bUpdate.Enabled = False
        Say(L("Downloading the new version…", "Λήψη της νέας έκδοσης…"))
        Try
            Dim fresh = Await Updater.DownloadAsync(_update, Program.UpdateDir, New Progress(Of Double)(Sub(v) If Not _closing Then bar.Value = CInt(Math.Clamp(v * 100, 0, 100))), _cts.Token)
            If _closing Then Return
            Program.NextExe = Path.Combine(fresh, "CineScout.exe")
        Catch ex As Exception
            If Not _closing Then Say(L("The update did not work: ", "Η ενημέρωση δεν έγινε: ") & ex.Message, Not TypeOf ex Is OperationCanceledException)
        Finally
            _cts.Dispose() : _cts = Nothing
            If Not _closing Then bar.Visible = False : bUpdate.Enabled = True : Buttons()
        End Try
        If Program.NextExe <> "" Then Close()
    End Sub
End Class
