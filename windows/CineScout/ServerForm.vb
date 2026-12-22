Imports System.ComponentModel
Imports QRCoder

''' <summary>Set up the portable Prowlarr, or connect to one that already runs somewhere.</summary>
Public Class ServerForm
    Inherits Form

    Private ReadOnly _set As Settings
    Private ReadOnly _srv As PortableServer
    Private ReadOnly _phone As Action(Of Form)
    Private _busy As Boolean

    Private ReadOnly lState As Label = Ui.Lbl("", Ui.Dim2), lMsg As Label = Ui.Lbl("", Ui.Dim2), lTest As Label = Ui.Lbl("", Ui.Dim2)
    Private ReadOnly bInstall, bStart, bOpen, bPhone, bPass, bImport, bBackup As Button
    Private ReadOnly cLan, cStart, cKeep As CheckBox
    Private ReadOnly tUrl As TextBox = Ui.Txt(300), tKey As TextBox = Ui.Txt(300)
    Private ReadOnly tUser As TextBox = Ui.Txt(220), tPass As TextBox = Ui.Txt(220)
    Private ReadOnly pLogin As TableLayoutPanel
    Private ReadOnly bar As New ProgressBar With {.Width = 640, .Height = 10, .Visible = False, .Margin = New Padding(0, 4, 0, 8)}
    Private _running As Boolean

    Public Sub New(s As Settings, srv As PortableServer, phone As Action(Of Form))
        _phone = phone : _set = s : _srv = srv
        Ui.Dress(Me)
        Text = L("Prowlarr server", "Διακομιστής Prowlarr")
        FormBorderStyle = FormBorderStyle.FixedDialog : MaximizeBox = False : MinimizeBox = False : StartPosition = FormStartPosition.CenterParent
        AutoSize = True : AutoSizeMode = AutoSizeMode.GrowAndShrink

        bInstall = Ui.Btn("", AddressOf InstallClick, True)
        bStart = Ui.Btn("", AddressOf StartClick)
        bOpen = Ui.Btn(L("Open Prowlarr", "Άνοιγμα Prowlarr"), Sub() Ui.OpenShell(_srv.LocalUrl))
        bPhone = Ui.Btn(L("Connect phone…", "Σύνδεση κινητού…"), AddressOf PhoneClick)
        bPass = Ui.Btn(L("New password", "Νέος κωδικός"), AddressOf PassClick)
        bImport = Ui.Btn(L("Import settings…", "Εισαγωγή ρυθμίσεων…"), AddressOf ImportClick)
        bBackup = Ui.Btn(L("Save backup…", "Αποθήκευση αντιγράφου…"), AddressOf BackupClick)
        cLan = Ui.Chk(L("Allow phones and other devices in my home network", "Να συνδέονται κινητά και άλλες συσκευές του σπιτιού"), srv.IsInstalled AndAlso srv.LanAllowed)
        cStart = Ui.Chk(L("Start Prowlarr together with CineScout", "Εκκίνηση του Prowlarr μαζί με το CineScout"), s.StartServer)
        cKeep = Ui.Chk(L("Keep Prowlarr running when I close CineScout", "Το Prowlarr να μένει ανοιχτό όταν κλείνω το CineScout"), s.KeepServer)
        AddHandler cStart.CheckedChanged, Sub() _set.StartServer = cStart.Checked
        AddHandler cKeep.CheckedChanged, Sub() _set.KeepServer = cKeep.Checked
        AddHandler cLan.Click, AddressOf LanClick

        If Not s.UsePortable Then tUrl.Text = s.Url : tKey.Text = s.ApiKey
        tUrl.PlaceholderText = "http://192.168.1.10:9696" : tKey.UseSystemPasswordChar = True
        lMsg.MaximumSize = New Size(640, 0) : lTest.MaximumSize = New Size(640, 0) : lState.MaximumSize = New Size(640, 0)
        Dim intro = Ui.Lbl(L("Prowlarr goes in the ""tools"" folder next to CineScout. No Windows service, no administrator rights. Copy the folder and it all moves with you.",
                             "Το Prowlarr μπαίνει στον φάκελο «tools» δίπλα στο CineScout. Χωρίς υπηρεσία Windows και χωρίς δικαιώματα διαχειριστή. Αντιγράφεις τον φάκελο και μεταφέρονται όλα μαζί."), Ui.Dim2)
        intro.MaximumSize = New Size(640, 0)
        Dim lKeep = Ui.Lbl(L("Write the password down, then press Open Prowlarr and add your indexers.", "Σημείωσε τον κωδικό, πάτησε «Άνοιγμα Prowlarr» και πρόσθεσε τους indexers σου."), Ui.Good)
        lKeep.MaximumSize = New Size(640, 0)
        pLogin = Ui.Stack(CopyRow(L("User", "Χρήστης"), tUser), CopyRow(L("Password", "Κωδικός"), tPass), lKeep)
        pLogin.Visible = False
        Dim line As New Panel With {.Height = 1, .Width = 640, .BackColor = Ui.Line, .Margin = New Padding(0, 8, 0, 10)}
        Dim t = Ui.Stack(
            Ui.Lbl(L("Portable Prowlarr on this computer", "Portable Prowlarr σε αυτόν τον υπολογιστή"), size:=12, bold:=True), intro, lState,
            Ui.Flow(bInstall, bStart, bOpen, bPhone), bar, cLan, cStart, cKeep, Ui.Flow(bBackup, bImport, bPass), lMsg, pLogin, line,
            Ui.Lbl(L("Or a Prowlarr that already runs", "Ή ένα Prowlarr που ήδη τρέχει"), size:=12, bold:=True),
            Ui.Flow(Ui.Lbl(L("Address", "Διεύθυνση")), tUrl), Ui.Flow(Ui.Lbl(L("API key", "Κλειδί API")), tKey),
            Ui.Flow(Ui.Btn(L("Test and use", "Δοκιμή και χρήση"), AddressOf TestClick), Ui.Btn(L("Close", "Κλείσιμο"), Sub() Close())), lTest)
        For Each f As Control In New Control() {tUrl.Parent, tKey.Parent}
            f.Controls(0).AutoSize = False : f.Controls(0).Size = New Size(110, 26)
        Next
        t.Padding = New Padding(18, 14, 18, 10)
        Controls.Add(t)
        Ui.Fit(Me, t)
        Refresh2()
    End Sub

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        If _srv.IsInstalled Then
            _running = Await _srv.IsRunningAsync()
            If Not IsDisposed Then Refresh2()
        End If
    End Sub

    Private Sub Refresh2()
        Dim i = _srv.IsInstalled
        lState.Text = If(Not i, L("Not installed", "Δεν έχει εγκατασταθεί"), If(_running, L("Running at ", "Τρέχει στο ") & _srv.LocalUrl, L("Installed, stopped", "Εγκατεστημένο, σταματημένο")))
        lState.ForeColor = If(_running, Ui.Good, Ui.Tan)
        bInstall.Text = If(i, L("Update Prowlarr", "Ενημέρωση Prowlarr"), L("Install Prowlarr", "Εγκατάσταση Prowlarr"))
        bStart.Text = If(_running, L("Stop", "Διακοπή"), L("Start", "Εκκίνηση"))
        cLan.Checked = i AndAlso _srv.LanAllowed
        bInstall.Enabled = Not _busy
        For Each c As Control In New Control() {bStart, cLan, cStart, cKeep}
            c.Enabled = i AndAlso Not _busy
        Next
        For Each c As Control In New Control() {bOpen, bPass}
            c.Enabled = _running AndAlso Not _busy
        Next
        bImport.Enabled = i AndAlso Not _busy : bBackup.Enabled = bImport.Enabled
        bPhone.Enabled = _running AndAlso Not _busy
    End Sub

    Private Sub Say(t As String, Optional c As Color? = Nothing)
        lMsg.ForeColor = If(c, Ui.Dim2) : lMsg.Text = t
    End Sub

    Private Async Function Work(text As String, job As Func(Of Task)) As Task(Of Boolean)
        pLogin.Visible = False
        _busy = True : Say(text) : Refresh2()
        Dim ok = True
        Try
            Await job()
            Say("")
        Catch ex As Exception
            ok = False
            Say(Ui.Explain(ex), Ui.Bad)
        End Try
        _running = Await _srv.IsRunningAsync()
        _busy = False : bar.Visible = False
        If Not IsDisposed Then Refresh2()
        Return ok
    End Function

    Private Async Sub InstallClick(o As Object, e As EventArgs)
        Dim first = Not _srv.IsInstalled
        Dim found As (Indexers As Integer, Clients As Integer) = (0, 0)
        Dim defaults = first AndAlso File.Exists(_srv.DefaultsPath)
        Dim pass = PortableServer.NewPassword()
        bar.Value = 0 : bar.Visible = True
        Dim p As New Progress(Of Double)(Sub(v) If Not IsDisposed Then bar.Value = Math.Min(100, CInt(v * 100)))
        Dim ok = Await Work(L("Downloading Prowlarr from its official page, about 100 MB…", "Λήψη του Prowlarr από την επίσημη σελίδα του, περίπου 100 MB…"),
            Async Function()
                Await _srv.StopAsync()
                Await _srv.InstallAsync(p, CancellationToken.None)
                Say(L("Starting Prowlarr…", "Ξεκινά το Prowlarr…"))
                If defaults Then
                    found = Await _srv.ImportAsync(_srv.DefaultsPath, ProxyPort(), NetEngine.Token, True, CancellationToken.None)
                Else
                    Await _srv.StartAsync(CancellationToken.None)
                End If
                If first Then
                    Using c As New ProwlarrClient(_srv.LocalUrl, _srv.ApiKey)
                        Await c.SetLoginAsync("cinescout", pass, CancellationToken.None)
                    End Using
                End If
            End Function)
        If Not ok Then Return
        _set.UsePortable = True : _set.Url = _srv.LocalUrl : _set.ApiKey = _srv.ApiKey
        If defaults Then _set.ProxySet = _set.Net <> NetMode.Direct
        If first Then ShowLogin(pass, If(defaults, Imported(found), "")) Else Say(L("Prowlarr is up to date.", "Το Prowlarr είναι ενημερωμένο."), Ui.Good)
    End Sub

    Private Sub ShowLogin(pass As String, Optional before As String = "")
        Say(before & L("Done. Sign in to Prowlarr with:", "Έτοιμο. Σύνδεση στο Prowlarr με:"), Ui.Good)
        tUser.Text = "cinescout" : tPass.Text = pass
        pLogin.Visible = True
    End Sub

    ''' <summary>One line of the sign-in: name, value and a button that copies it.</summary>
    Private Shared Function CopyRow(name As String, value As TextBox) As FlowLayoutPanel
        Dim head = Ui.Lbl(name, Ui.Good)
        head.AutoSize = False : head.Size = New Size(110, 26) : head.Margin = New Padding(0, 6, 8, 0)
        value.ReadOnly = True : value.Margin = New Padding(0, 6, 8, 4) : value.AccessibleName = name
        Dim b As Button = Nothing
        b = Ui.Btn(L("Copy", "Αντιγραφή"), Async Sub()
                                                 Try
                                                     Clipboard.SetText(value.Text)
                                                     b.Text = L("Copied", "Αντιγράφηκε")
                                                 Catch ex As Runtime.InteropServices.ExternalException
                                                     ' Another program holds the clipboard; the text is selected for Ctrl+C.
                                                     value.Focus() : value.SelectAll()
                                                     Return
                                                 End Try
                                                 Await Task.Delay(1500)
                                                 If Not b.IsDisposed Then b.Text = L("Copy", "Αντιγραφή")
                                             End Sub)
        b.Margin = New Padding(0, 0, 0, 6)
        b.AccessibleName = L("Copy", "Αντιγραφή") & " " & name
        Dim f = Ui.Flow(head, value, b)
        f.WrapContents = False
        Return f
    End Function

    Private Function ProxyPort() As Integer
        Return If(_set.Net = NetMode.Direct, 0, If(NetEngine.ProxyPort > 0, NetEngine.ProxyPort, 9))
    End Function

    Private Shared Function Imported(n As (Indexers As Integer, Clients As Integer)) As String
        Return L($"Imported: {n.Indexers} indexers, {n.Clients} download clients.", $"Εισαγωγή: {n.Indexers} indexers, {n.Clients} προγράμματα λήψης.") & vbCrLf
    End Function

    Private Async Sub BackupClick(o As Object, e As EventArgs)
        Dim name As String
        Using d As New SaveFileDialog With {.Filter = "Prowlarr backup|*.zip", .FileName = "CineScout-Prowlarr-" & Date.Now.ToString("yyyy-MM-dd") & ".zip", .Title = L("Save the Prowlarr settings and API key", "Αποθήκευση ρυθμίσεων και κλειδιού API του Prowlarr")}
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
            name = d.FileName
        End Using
        If Await Work(L("Saving the backup…", "Αποθήκευση αντιγράφου…"), Function() Task.Run(Sub() _srv.SaveBackup(name))) Then
            Say(L("Saved, with the API key: ", "Αποθηκεύτηκε, μαζί με το κλειδί API: ") & name & vbCrLf & L("It holds the keys of your indexers too. Keep it private.", "Περιέχει και τα κλειδιά των indexers σου. Μην το μοιράζεσαι."), Ui.Good)
        End If
    End Sub

    ''' <summary>Takes the backup file of another Prowlarr. The portable one gets a new password.</summary>
    Private Async Sub ImportClick(o As Object, e As EventArgs)
        Dim name As String
        Using d As New OpenFileDialog With {.Filter = "Prowlarr backup|*.zip", .Title = L("Backup of the other Prowlarr (System, Backup)", "Αντίγραφο του άλλου Prowlarr (System, Backup)")}
            Dim usual = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Prowlarr", "Backups")
            If Directory.Exists(usual) Then d.InitialDirectory = usual
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
            name = d.FileName
        End Using
        Dim yes As New TaskDialogButton(L("Import", "Εισαγωγή")), hasKey = PortableServer.BackupKey(name) <> ""
        Dim page As New TaskDialogPage With {.Caption = "CineScout", .Heading = L("Replace the settings of the portable Prowlarr?", "Αντικατάσταση των ρυθμίσεων του portable Prowlarr;"),
            .Text = L("Its indexers, download clients and other settings will become those of the backup. Links to Sonarr, Radarr and similar apps are imported switched off, so that two Prowlarrs don't change them.",
                      "Οι indexers, τα προγράμματα λήψης και οι άλλες ρυθμίσεις του θα γίνουν αυτές του αντιγράφου. Οι συνδέσεις με Sonarr, Radarr και παρόμοια μπαίνουν απενεργοποιημένες, για να μην τα αλλάζουν δύο Prowlarr.")}
        If hasKey Then page.Verification = New TaskDialogVerificationCheckBox(L("Use the API key of the backup too (phones connected with another key must scan the QR code again)", "Και το κλειδί API του αντιγράφου (κινητά συνδεδεμένα με άλλο κλειδί πρέπει να ξανασκανάρουν το QR)"), True)
        page.Buttons.Add(yes) : page.Buttons.Add(TaskDialogButton.Cancel)
        If TaskDialog.ShowDialog(Me, page) IsNot yes Then Return
        Dim takeKey = hasKey AndAlso page.Verification.Checked
        Dim pass = PortableServer.NewPassword()
        Dim found As (Indexers As Integer, Clients As Integer) = (0, 0)
        If Not Await Work(L("Importing the settings…", "Εισαγωγή ρυθμίσεων…"),
            Async Function()
                found = Await _srv.ImportAsync(name, ProxyPort(), NetEngine.Token, takeKey, CancellationToken.None)
                Using c As New ProwlarrClient(_srv.LocalUrl, _srv.ApiKey)
                    Await c.SetLoginAsync("cinescout", pass, CancellationToken.None)
                End Using
            End Function) Then Return
        _set.UsePortable = True : _set.Url = _srv.LocalUrl : _set.ApiKey = _srv.ApiKey
        _set.ProxySet = _set.Net <> NetMode.Direct
        ShowLogin(pass, Imported(found))
    End Sub

    Private Async Sub PassClick(o As Object, e As EventArgs)
        Dim pass = PortableServer.NewPassword()
        If Await Work(L("Changing the password…", "Αλλαγή κωδικού…"),
            Async Function()
                Using c As New ProwlarrClient(_srv.LocalUrl, _srv.ApiKey)
                    Await c.SetLoginAsync("cinescout", pass, CancellationToken.None)
                End Using
            End Function) Then ShowLogin(pass)
    End Sub

    Private Async Sub StartClick(o As Object, e As EventArgs)
        _srv.UserStopped = _running
        If _running Then
            Await Work(L("Stopping…", "Διακοπή…"), Function() _srv.StopAsync())
        ElseIf Await Work(L("Starting…", "Εκκίνηση…"), Function() _srv.StartAsync(CancellationToken.None)) Then
            _set.UsePortable = True
        End If
    End Sub

    Private Async Sub LanClick(o As Object, e As EventArgs)
        Dim allow = cLan.Checked, was = _running
        Await Work(L("Restarting Prowlarr…", "Επανεκκίνηση του Prowlarr…"),
            Async Function()
                Await _srv.StopAsync()
                _srv.SetLan(allow)
                If was Then Await _srv.StartAsync(CancellationToken.None)
            End Function)
        If allow AndAlso _srv.LanAllowed Then Say(L("If Windows asks, allow access on private networks. Then press Connect phone.", "Αν ρωτήσουν τα Windows, επίτρεψε την πρόσβαση σε ιδιωτικά δίκτυα. Μετά πάτησε «Σύνδεση κινητού»."), Ui.Tan)
    End Sub

    Private Async Sub PhoneClick(o As Object, e As EventArgs)
        If Not _srv.LanAllowed Then
            If MessageBox.Show(Me, L("For searches from the phone, Prowlarr has to be open to the devices of your home. It still asks for its key. Open it?", "Για αναζητήσεις από το κινητό, το Prowlarr πρέπει να είναι ανοιχτό στις συσκευές του σπιτιού. Ζητά πάντα το κλειδί του. Να ανοίξει;"),
                               "CineScout", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes AndAlso
                Not Await Work(L("Restarting Prowlarr…", "Επανεκκίνηση του Prowlarr…"),
                    Async Function()
                        Await _srv.StopAsync()
                        _srv.SetLan(True)
                        Await _srv.StartAsync(CancellationToken.None)
                    End Function) Then Return
        End If
        _phone(Me)
    End Sub

    Private Async Sub TestClick(o As Object, e As EventArgs)
        lTest.ForeColor = Ui.Dim2 : lTest.Text = L("Testing…", "Δοκιμή…")
        Try
            Using c As New ProwlarrClient(tUrl.Text, tKey.Text), cts As New CancellationTokenSource(15000)
                Dim v = Await c.VersionAsync(cts.Token)
                _set.UsePortable = False : _set.Url = ProwlarrClient.CleanUrl(tUrl.Text) : _set.ApiKey = tKey.Text.Trim()
                lTest.ForeColor = Ui.Good : lTest.Text = L("Connected: ", "Συνδέθηκε: ") & "Prowlarr " & v
            End Using
        Catch ex As Exception
            lTest.ForeColor = Ui.Bad : lTest.Text = Ui.Explain(ex)
        End Try
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If _busy Then e.Cancel = True
        MyBase.OnFormClosing(e)
    End Sub

    Friend Sub Demo()
        lState.Text = L("Running at ", "Τρέχει στο ") & "http://127.0.0.1:9696" : lState.ForeColor = Ui.Good
        bInstall.Text = L("Update Prowlarr", "Ενημέρωση Prowlarr") : bStart.Text = L("Stop", "Διακοπή") : cLan.Checked = True
        For Each c As Control In New Control() {bInstall, bStart, bOpen, bPhone, bPass, bImport, bBackup, cLan, cStart, cKeep}
            c.Enabled = True
        Next
        ShowLogin("example-only")
    End Sub
End Class

Public Class PhoneForm
    Inherits Form

    Private ReadOnly lMsg As Label = Ui.Lbl("", Ui.Dim2)

    Public Sub New(code As String, ip As String, server As Boolean, ports As List(Of Integer))
        Ui.Dress(Me)
        Text = L("Connect phone", "Σύνδεση κινητού")
        FormBorderStyle = FormBorderStyle.FixedDialog : MaximizeBox = False : MinimizeBox = False : StartPosition = FormStartPosition.CenterParent
        Dim img As Image
        Using g As New QRCodeGenerator(), d = g.CreateQrCode(code, QRCodeGenerator.ECCLevel.M)
            img = Image.FromStream(New MemoryStream(New PngByteQRCode(d).GetGraphic(8)))
        End Using
        Dim how = Ui.Lbl(L("In CineScout on the phone: Settings, Scan QR code. The phone must be on the same Wi-Fi.", "Στο CineScout του κινητού: Ρυθμίσεις, Σάρωση QR. Το κινητό πρέπει να είναι στο ίδιο Wi-Fi.") & vbCrLf &
            If(server, L("It connects the searches and the sync.", "Συνδέει τις αναζητήσεις και τον συγχρονισμό."), L("It connects only the sync, because Prowlarr is not open to the home network.", "Συνδέει μόνο τον συγχρονισμό, γιατί το Prowlarr δεν είναι ανοιχτό στο δίκτυο του σπιτιού.")))
        Dim warn = Ui.Lbl(L("The code contains your keys. Don't share a picture of it.", "Ο κωδικός περιέχει τα κλειδιά σου. Μη μοιράζεσαι φωτογραφία του."), Ui.Tan)
        For Each x In {how, warn, lMsg}
            x.MaximumSize = New Size(400, 0)
        Next
        Dim s = Ui.Stack(how, New PictureBox With {.Image = img, .SizeMode = PictureBoxSizeMode.Zoom, .Size = New Size(340, 340), .BackColor = Color.White}, warn,
            Ui.Flow(Ui.Btn(L("Close", "Κλείσιμο"), Sub() Close(), True), Ui.Btn(L("Copy code", "Αντιγραφή κωδικού"), Sub() Clipboard.SetText(code)), Ui.Btn(L("It doesn't connect", "Δεν συνδέεται"), Sub() Allow(ports))), lMsg)
        s.Padding = New Padding(18)
        Controls.Add(s)
        Ui.Fit(Me, s)
    End Sub

    ''' <summary>The only step that needs administrator rights, and only if the user presses it.</summary>
    Private Sub Allow(ports As List(Of Integer))
        If ports.Count = 0 OrElse MessageBox.Show(Me, L("Let devices of your home network reach CineScout through the Windows firewall? Windows will ask for your permission.", "Να επιτρέπεται στις συσκευές του σπιτιού να βρίσκουν το CineScout μέσα από το τείχος προστασίας; Τα Windows θα ζητήσουν την άδειά σου."), "CineScout", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
        Try
            Dim cmd = "/c netsh advfirewall firewall delete rule name=""CineScout Prowlarr"" & netsh advfirewall firewall add rule name=""CineScout Prowlarr"" dir=in action=allow protocol=TCP localport=" & String.Join(",", ports) & " profile=private remoteip=localsubnet"
            Using p = Process.Start(New ProcessStartInfo("cmd.exe", cmd) With {.UseShellExecute = True, .Verb = "runas", .WindowStyle = ProcessWindowStyle.Hidden})
                p.WaitForExit(15000)
                Dim ok = p.HasExited AndAlso p.ExitCode = 0
                lMsg.ForeColor = If(ok, Ui.Good, Ui.Bad)
                lMsg.Text = If(ok, L("Allowed for your private home network. If it still fails, set this Wi-Fi as Private in Windows.", "Επιτράπηκε για το ιδιωτικό δίκτυο του σπιτιού. Αν πάλι δεν γίνεται, όρισε αυτό το Wi-Fi ως Ιδιωτικό στα Windows."), L("The rule was not added.", "Ο κανόνας δεν προστέθηκε."))
            End Using
        Catch ex As Win32Exception
            lMsg.ForeColor = Ui.Tan : lMsg.Text = L("Cancelled. Nothing changed.", "Ακυρώθηκε. Δεν άλλαξε τίποτα.")
        End Try
    End Sub
End Class
