Imports System.ComponentModel
Imports QRCoder

''' <summary>What the server window needs from the main one.</summary>
Public Class ServerTools
    Public Property Network As Func(Of Form, Task) = Function(f) Task.CompletedTask
    Public Property NetworkText As Func(Of String) = Function() L("Prowlarr's network: normal connection", "Δίκτυο του Prowlarr: κανονική σύνδεση")
    Public Property Log As Func(Of Form, Task) = Function(f) Task.CompletedTask
    ''' <summary>Called after every change, so that everything follows while the window is still open.</summary>
    Public Property Changed As Func(Of Task) = Function() Task.CompletedTask
    Public Property Open As Action = Sub() Return
    ''' <summary>Text while CineScout sets Prowlarr up by itself, otherwise "".</summary>
    Public Property Setup As Func(Of String) = Function() ""
    Public Property SetupPercent As Func(Of Integer) = Function() 0
    ''' <summary>The password was changed inside Prowlarr.</summary>
    Public Property Stale As Func(Of Boolean) = Function() False
    Public Property KnownLogin As Action = Sub() Return
End Class

''' <summary>Set up the portable Prowlarr, or connect to one that already runs somewhere.</summary>
Public Class ServerForm
    Inherits Form

    Private ReadOnly _set As Settings
    Private ReadOnly _srv As PortableServer
    Private ReadOnly _phone As Action(Of Form)
    Private ReadOnly _tools As ServerTools
    Private ReadOnly lNet As Label = Ui.Lbl("", Ui.Dim2)
    Private ReadOnly cWin As ComboBox
    Private ReadOnly bNet, bOut, bAuto As Button
    Private _busy As Boolean

    Private ReadOnly lState As Label = Ui.Lbl("", Ui.Dim2), lMsg As Label = Ui.Lbl("", Ui.Dim2), lTest As Label = Ui.Lbl("", Ui.Dim2)
    Private ReadOnly bInstall, bStart, bOpen, bPhone, bPass, bFire, bImport, bBackup, bSaveIdx, bLoadIdx, bGuide As Button
    Private ReadOnly cLan, cStart, cKeep As CheckBox
    Private ReadOnly tUrl As TextBox = Ui.Txt(300), tKey As TextBox = Ui.Txt(300)
    Private ReadOnly tUser As TextBox = Ui.Txt(200), tPass As TextBox = Ui.Txt(200), tAddr As TextBox = Ui.Txt(200), tApi As TextBox = Ui.Txt(200)
    Private ReadOnly lKeep As Label
    Private ReadOnly _watch As New System.Windows.Forms.Timer With {.Interval = 400}
    Private _setting As Boolean
    Private ReadOnly pLogin As TableLayoutPanel
    Private ReadOnly bar As New ProgressBar With {.Width = 640, .Height = 10, .Visible = False, .Margin = New Padding(0, 4, 0, 8)}
    Private _running As Boolean
    Private ReadOnly lFire As Label = Ui.Lbl("", Ui.Tan)

    Public Sub New(s As Settings, srv As PortableServer, phone As Action(Of Form), Optional tools As ServerTools = Nothing)
        _tools = If(tools, New ServerTools()) : _phone = phone : _set = s : _srv = srv
        Ui.Dress(Me)
        Text = If(s.ServerOnly, "CineScout Server", L("Prowlarr server", "Διακομιστής Prowlarr"))
        FormBorderStyle = FormBorderStyle.FixedDialog : MaximizeBox = False : MinimizeBox = False : StartPosition = FormStartPosition.CenterParent
        AutoSize = True : AutoSizeMode = AutoSizeMode.GrowAndShrink

        bInstall = Ui.Btn("", AddressOf InstallClick, True)
        bStart = Ui.Btn("", AddressOf StartClick)
        bOpen = Ui.Btn(L("Open Prowlarr", "Άνοιγμα Prowlarr"), Sub() _tools.Open.Invoke())
        bFire = Ui.Btn(L("Allow in the Windows firewall", "Άδεια στο τείχος προστασίας"), AddressOf FireClick)
        bFire.Visible = False : lFire.Visible = False : lFire.MaximumSize = New Size(640, 0)
        bPhone = Ui.Btn(L("Connect Android…", "Σύνδεση Android…"), AddressOf PhoneClick)
        bPass = Ui.Btn(L("New password", "Νέος κωδικός"), AddressOf PassClick)
        bImport = Ui.Btn(L("Import settings…", "Εισαγωγή ρυθμίσεων…"), AddressOf ImportClick)
        bBackup = Ui.Btn(L("Save backup…", "Αποθήκευση αντιγράφου…"), AddressOf BackupClick)
        bSaveIdx = Ui.Btn(L("Save Indexers", "Αποθήκευση Indexers"), AddressOf SaveIndexersClick)
        bLoadIdx = Ui.Btn(L("Import Indexers", "Εισαγωγή Indexers"), AddressOf ImportIndexersClick)
        bGuide = Ui.Btn(L("How to add indexers", "Πώς προσθέτω indexers"), Sub()
                                                                               Using f As New GuideForm(_tools.Open)
                                                                                   f.ShowDialog(Me)
                                                                               End Using
                                                                           End Sub)
        cLan = Ui.Chk(L("Allow phones and other devices in my home network", "Να συνδέονται κινητά και άλλες συσκευές του σπιτιού"), s.LanOn)
        cStart = Ui.Chk(L("Start Prowlarr together with CineScout", "Εκκίνηση του Prowlarr μαζί με το CineScout"), s.StartServer)
        cKeep = Ui.Chk(L("Keep Prowlarr running when I close CineScout", "Το Prowlarr να μένει ανοιχτό όταν κλείνω το CineScout"), s.KeepsServer)
        bNet = Ui.Btn(L("Prowlarr's network…", "Δίκτυο του Prowlarr…"), Async Sub()
                                                                             Await _tools.Network.Invoke(Me)
                                                                             If IsDisposed Then Return
                                                                             _running = Await _srv.IsRunningAsync()
                                                                             If Not IsDisposed Then Refresh2()
                                                                         End Sub)
        bOut = Ui.Btn(L("Use from outside the home…", "Χρήση εκτός σπιτιού…"), Sub()
                                                                                Using f As New OutsideForm(_set, _srv, _phone)
                                                                                    f.ShowDialog(Me)
                                                                                End Using
                                                                            End Sub)
        bAuto = Ui.Btn("", AddressOf AutoClick)
        cWin = Ui.Combo(330, L("No", "Όχι"), L("After I sign in to Windows", "Αφού συνδεθώ στα Windows"), L("When the computer turns on, without sign-in", "Όταν ανάβει ο υπολογιστής, χωρίς σύνδεση χρήστη"))
        cWin.SelectedIndex = Math.Clamp(s.WithWindows, 0, 2)
        AddHandler cWin.SelectionChangeCommitted, AddressOf WinChanged
        AddHandler cStart.CheckedChanged, Sub() _set.StartServer = cStart.Checked
        AddHandler cKeep.Click, Sub() _set.KeepServer = cKeep.Checked
        AddHandler cLan.Click, AddressOf LanClick

        If Not s.UsePortable Then tUrl.Text = s.Url : tKey.Text = s.ApiKey
        tUrl.PlaceholderText = "http://192.168.1.10:9696" : tKey.UseSystemPasswordChar = True
        lMsg.MaximumSize = New Size(640, 0) : lTest.MaximumSize = New Size(640, 0) : lState.MaximumSize = New Size(640, 0)
        Dim intro = Ui.Lbl(L("Prowlarr goes in the ""tools"" folder next to CineScout. No Windows service, no administrator rights. Copy the folder and it all moves with you.",
                             "Το Prowlarr μπαίνει στον φάκελο «tools» δίπλα στο CineScout. Χωρίς υπηρεσία Windows και χωρίς δικαιώματα διαχειριστή. Αντιγράφεις τον φάκελο και μεταφέρονται όλα μαζί."), Ui.Dim2)
        intro.MaximumSize = New Size(640, 0)
        lKeep = Ui.Lbl("", Ui.Dim2)
        lKeep.MaximumSize = New Size(740, 0)
        Dim info As New TableLayoutPanel With {.ColumnCount = 2, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Margin = New Padding(0)}
        info.Controls.Add(CopyRow(L("User", "Χρήστης"), tUser), 0, 0) : info.Controls.Add(CopyRow(L("Password", "Κωδικός"), tPass), 1, 0)
        info.Controls.Add(CopyRow(L("Address", "Διεύθυνση"), tAddr), 0, 1) : info.Controls.Add(CopyRow(L("API key", "Κλειδί API"), tApi), 1, 1)
        For Each c As Control In info.Controls
            If info.GetColumn(c) = 1 Then c.Margin = New Padding(14, 0, 0, 0)
        Next
        pLogin = Ui.Stack(info, lKeep)
        pLogin.Visible = False
        Dim lWin = Ui.Lbl(L("Start CineScout with Windows", "Εκκίνηση του CineScout με τα Windows"))
        cWin.AccessibleName = lWin.Text : lNet.MaximumSize = New Size(640, 0)
        Dim start = Ui.Flow(lWin, cWin) : start.WrapContents = False
        Dim line As New Panel With {.Height = 1, .Width = 640, .BackColor = Ui.Line, .Margin = New Padding(0, 8, 0, 10)}
        ' On a computer that is only a server there is no other Prowlarr to use.
        Dim pOther = Ui.Stack(line, Ui.Lbl(L("Or a Prowlarr that already runs", "Ή ένα Prowlarr που ήδη τρέχει"), size:=12, bold:=True),
            Ui.Flow(Ui.Lbl(L("Address", "Διεύθυνση")), tUrl), Ui.Flow(Ui.Lbl(L("API key", "Κλειδί API")), tKey),
            Ui.Flow(Ui.Btn(L("Test and use", "Δοκιμή και χρήση"), AddressOf TestClick)), lTest)
        Dim bLog = Ui.Btn(L("Save debug log…", "Αποθήκευση debug log…"), Async Sub() Await _tools.Log.Invoke(Me))
        Dim bFull = Ui.Btn(L("Open the full CineScout", "Άνοιγμα ολόκληρου του CineScout"), Sub()
                                                                                                    _set.ServerOnly = False
                                                                                                    Close()
                                                                                                End Sub)
        pOther.Visible = Not s.ServerOnly : cStart.Visible = Not s.ServerOnly : cKeep.Visible = Not s.ServerOnly : bAuto.Visible = Not s.ServerOnly : bLog.Visible = s.ServerOnly
        bFull.Visible = s.ServerOnly AndAlso Directory.Exists(Path.Combine(AppContext.BaseDirectory, "libvlc"))
        Dim t = Ui.Stack(
            Ui.Lbl(L("Portable Prowlarr on this computer", "Portable Prowlarr σε αυτόν τον υπολογιστή"), size:=12, bold:=True), intro, lState,
            Ui.Flow(bInstall, bStart, bOpen, bPhone), bar, pLogin, cLan, lFire, bFire, start, bAuto, cStart, cKeep, lNet, Ui.Flow(bNet, bOut), Ui.Flow(bGuide, bSaveIdx, bLoadIdx), Ui.Flow(bBackup, bImport, bPass), lMsg, pOther,
            Ui.Flow(Ui.Btn(L("Close", "Κλείσιμο"), Sub() Close(), s.ServerOnly), bLog, bFull))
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
        AddHandler _watch.Tick, AddressOf WatchSetup
        _watch.Start() : WatchSetup(Me, e)
        If _srv.IsInstalled Then
            _running = Await _srv.IsRunningAsync()
            If Not IsDisposed Then Refresh2()
        End If
        Await ShowFireAsync()
    End Sub

    ''' <summary>Follows what CineScout does by itself at its first start.</summary>
    Private Async Sub WatchSetup(o As Object, e As EventArgs)
        Dim t = _tools.Setup.Invoke()
        If t <> "" Then
            If Not _setting Then _setting = True : Refresh2()
            bar.Visible = True : bar.Value = _tools.SetupPercent.Invoke()
            lState.ForeColor = Ui.Tan : lState.Text = t
        ElseIf _setting Then
            _setting = False : bar.Visible = False
            _running = _srv.IsInstalled AndAlso Await _srv.IsRunningAsync()
            If Not IsDisposed Then Refresh2() : Await ShowFireAsync()
        End If
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        MyBase.OnFormClosed(e)
        _watch.Dispose()
    End Sub

    ''' <summary>The address for the whole home when it is open, otherwise the one that only this computer knows.</summary>
    Private Function Address() As String
        Dim a = If(_srv.LanAllowed, _srv.LanUrl(), "")
        Return If(a = "", _srv.LocalUrl, a)
    End Function

    ''' <summary>Says what stands between the phone and this computer, if anything does.</summary>
    Private Async Function ShowFireAsync() As Task
        Dim closed = _set.LanOn AndAlso _srv.IsInstalled AndAlso Not Await Firewall.IsOpenAsync()
        Dim cafe = _set.LanOn AndAlso _srv.IsInstalled AndAlso Not closed AndAlso Await Firewall.IsPublicAsync()
        Dim blocks = If(_set.LanOn AndAlso _srv.IsInstalled, Firewall.Blocks(), New List(Of String))
        If IsDisposed Then Return
        lFire.Text = If(blocks.Count > 0, Firewall.BlockText(blocks), If(closed, L("The Windows firewall may keep your phone and TV out.", "Το τείχος προστασίας των Windows ίσως δεν αφήνει το κινητό και την τηλεόραση."),
            L("Windows treats this network as Public, so other devices are kept out. If it is your home, set it to Private: Settings, Network & internet, Properties.", "Τα Windows θεωρούν αυτό το δίκτυο Δημόσιο και κρατούν έξω τις άλλες συσκευές. Αν είναι του σπιτιού σου, κάνε το Ιδιωτικό: Ρυθμίσεις, Δίκτυο και Internet, Ιδιότητες.")))
        lFire.Visible = closed OrElse cafe OrElse blocks.Count > 0 : bFire.Visible = closed OrElse blocks.Count > 0
    End Function

    Private Async Sub FireClick(o As Object, e As EventArgs)
        bFire.Enabled = False
        _set.FirewallAsked = True
        If Not Await Firewall.OpenAsync() AndAlso Not IsDisposed Then Say(L("The firewall was not changed.", "Το τείχος προστασίας δεν άλλαξε."), Ui.Tan)
        If IsDisposed Then Return
        bFire.Enabled = True
        Await ShowFireAsync()
    End Sub

    Private Sub Refresh2()
        Dim i = _srv.IsInstalled AndAlso Not _setting
        pLogin.Visible = i AndAlso _set.SrvPass <> ""
        If pLogin.Visible Then
            tUser.Text = _set.SrvUser : tPass.Text = _set.SrvPass : tAddr.Text = Address() : tApi.Text = _srv.ApiKey
            Dim old = _tools.Stale.Invoke()
            lKeep.ForeColor = If(old, Ui.Tan, Ui.Dim2)
            lKeep.Text = If(old, L("The password was changed inside Prowlarr, so this one no longer opens it. Press New password.", "Ο κωδικός άλλαξε μέσα στο Prowlarr και αυτός δεν το ανοίγει πια. Πάτησε «Νέος κωδικός»."),
                L("Filled in by itself. CineScout is connected, and Open Prowlarr signs you in without typing. Add your indexers there.", "Συμπληρώθηκαν μόνα τους. Το CineScout είναι συνδεδεμένο, και το «Άνοιγμα Prowlarr» σε συνδέει χωρίς να γράψεις τίποτα. Εκεί πρόσθεσε τους indexers σου."))
        End If
        lState.Text = If(Not i, L("Not installed", "Δεν έχει εγκατασταθεί"), If(_running, L("Running at ", "Τρέχει στο ") & Address(), L("Installed, stopped", "Εγκατεστημένο, σταματημένο")))
        lState.ForeColor = If(_running, Ui.Good, Ui.Tan)
        bInstall.Text = If(i, L("Update Prowlarr", "Ενημέρωση Prowlarr"), L("Install Prowlarr", "Εγκατάσταση Prowlarr"))
        bStart.Text = If(_running, L("Stop", "Διακοπή"), L("Start", "Εκκίνηση"))
        cLan.Checked = _set.LanOn
        bInstall.Enabled = Not _busy AndAlso Not _setting
        For Each c As Control In New Control() {bStart, cLan, cStart, cKeep}
            c.Enabled = i AndAlso Not _busy
        Next
        For Each c As Control In New Control() {bOpen, bPass}
            c.Enabled = _running AndAlso Not _busy
        Next
        lNet.Text = _tools.NetworkText.Invoke()
        cLan.Visible = i : cStart.Visible = i AndAlso Not _set.ServerOnly : cKeep.Visible = cStart.Visible : lNet.Visible = i
        bNet.Enabled = i AndAlso Not _busy : bOut.Enabled = bNet.Enabled : cWin.Enabled = Not _busy
        bAuto.Enabled = i AndAlso Not _busy
        bAuto.Text = If(_set.ServerAlone OrElse _set.WithWindows > 0, L("Stop starting with Windows", "Διακοπή εκκίνησης με τα Windows"), L("Start Prowlarr with Windows", "Εκκίνηση του Prowlarr με τα Windows"))
        cWin.SelectedIndex = Math.Clamp(_set.WithWindows, 0, 2)
        cKeep.Checked = _set.KeepsServer : cKeep.Enabled = cKeep.Enabled AndAlso Not _set.ServerAlone
        bImport.Enabled = i AndAlso Not _busy : bBackup.Enabled = bImport.Enabled : bSaveIdx.Enabled = bImport.Enabled : bLoadIdx.Enabled = bImport.Enabled
        bPhone.Enabled = _running AndAlso Not _busy
    End Sub

    Private Sub Say(t As String, Optional c As Color? = Nothing)
        lMsg.ForeColor = If(c, Ui.Dim2) : lMsg.Text = t
    End Sub

    Private Async Function Work(text As String, job As Func(Of Task)) As Task(Of Boolean)
        _busy = True : Say(text) : Refresh2()
        Dim ok = True
        Try
            While _srv.Applying ' an update of Prowlarr that began by itself
                Await Task.Delay(200)
            End While
            Await job()
            Await _tools.Changed.Invoke()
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
        If first Then Await Firewall.OfferAsync(Me, _set)
        If IsDisposed Then Return
        Dim found As (Indexers As Integer, Clients As Integer) = (0, 0)
        Dim defaults = first AndAlso File.Exists(_srv.DefaultsPath)
        Dim pass = PortableServer.NewPassword()
        DebugLog.Hide(pass)
        bar.Value = 0 : bar.Visible = True
        Dim p As New Progress(Of Double)(Sub(v) If Not IsDisposed Then bar.Value = Math.Min(100, CInt(v * 100)))
        Dim ok = Await Work(L("Downloading Prowlarr from its official page, about 100 MB…", "Λήψη του Prowlarr από την επίσημη σελίδα του, περίπου 100 MB…"),
            Async Function()
                _srv.WantLan = _set.LanOn : _srv.WantDebug = _set.DebugLog
                If first Then Await _srv.InstallAsync(p, CancellationToken.None) Else Await _srv.PrepareAsync(p, CancellationToken.None)
                Say(L("Starting Prowlarr…", "Ξεκινά το Prowlarr…"))
                If first Then
                    found = Await _srv.FirstStartAsync(pass, CancellationToken.None)
                    NewLogin(pass)
                Else
                    Await _srv.ApplyAsync()
                    _srv.UserStopped = False : _set.SrvBad = ""
                End If
                _set.UsePortable = True : _set.Url = _srv.LocalUrl : _set.ApiKey = _srv.ApiKey
                If defaults Then _set.ProxySet = ServerNet.Wanted
            End Function)
        If ok Then Say(If(first, If(defaults, Imported(found), "") & L("Done.", "Έτοιμο."), L("Prowlarr is up to date.", "Το Prowlarr είναι ενημερωμένο.")), Ui.Good)
    End Sub

    Private Sub NewLogin(pass As String)
        DebugLog.Hide(pass)
        _set.SrvUser = PortableServer.User : _set.SrvPass = pass
        _tools.KnownLogin.Invoke()
    End Sub

    ''' <summary>One line of the sign-in: name, value and a button that copies it.</summary>
    Private Shared Function CopyRow(name As String, value As TextBox) As FlowLayoutPanel
        Dim head = Ui.Lbl(name, Ui.Good)
        head.AutoSize = False : head.Size = New Size(84, 26) : head.Margin = New Padding(3, 6, 4, 0)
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

    ''' <summary>In the middle of something; the window must stay.</summary>
    Public ReadOnly Property Busy As Boolean
        Get
            Return _busy
        End Get
    End Property

    Private _winBusy As Boolean

    Private Async Sub WinChanged(o As Object, e As EventArgs)
        If _winBusy OrElse cWin.SelectedIndex = _set.WithWindows Then Return
        _winBusy = True : cWin.Enabled = False
        Dim want = cWin.SelectedIndex, ok = Await WithWindows.ApplyAsync(want, _set.WithWindows)
        If ok Then
            _set.WithWindows = want
            ' CineScout brings its Prowlarr along, so one of the two is enough.
            If want > 0 AndAlso _set.ServerAlone Then _set.ServerAlone = False : WithWindows.ServerAlone(False)
        End If
        _winBusy = False
        If IsDisposed Then Return
        cWin.Enabled = True : Refresh2()
        If ok Then
            Say({L("It does not start with Windows any more.", "Δεν ξεκινά πια με τα Windows."),
                 L("From the next sign-in it starts by itself, next to the clock.", "Από την επόμενη σύνδεση ξεκινά μόνο του, δίπλα στο ρολόι."),
                 L("From now on it starts whenever the computer turns on, also when nobody signs in. Open CineScout to see its window. To connect a new phone, sign in and open it first.",
                   "Από εδώ και πέρα ξεκινά κάθε φορά που ανάβει ο υπολογιστής, ακόμη κι αν δεν συνδεθεί κανείς. Άνοιξε το CineScout για να δεις το παράθυρό του. Για να συνδέσεις νέο κινητό, κάνε πρώτα σύνδεση στα Windows και άνοιξέ το.")}(want), Ui.Good)
        Else
            Say(L("Nothing was changed: Windows needs your permission for this.", "Δεν άλλαξε τίποτα: τα Windows χρειάζονται την άδειά σου γι' αυτό."), Ui.Tan)
        End If
    End Sub

    ''' <summary>Prowlarr alone from the next sign-in on, or, when anything starts with Windows, nothing any more.</summary>
    Private Async Sub AutoClick(o As Object, e As EventArgs)
        If _winBusy OrElse _busy Then Return
        Dim off = _set.ServerAlone OrElse _set.WithWindows > 0
        If off AndAlso _set.WithWindows > 0 Then
            _winBusy = True : bAuto.Enabled = False
            Dim ok = Await WithWindows.ApplyAsync(0, _set.WithWindows)
            _winBusy = False
            If ok Then _set.WithWindows = 0
            If IsDisposed Then Return
            If Not ok Then Refresh2() : Say(L("Nothing was changed: Windows needs your permission for this.", "Δεν άλλαξε τίποτα: τα Windows χρειάζονται την άδειά σου γι' αυτό."), Ui.Tan) : Return
        End If
        If Not Await Work("", Function()
                                  WithWindows.ServerAlone(Not off)
                                  _set.ServerAlone = Not off
                                  Return Task.CompletedTask
                              End Function) Then Return
        Say(If(off, L("Nothing starts with Windows any more.", "Δεν ξεκινά πια τίποτα με τα Windows."),
            L("From the next sign-in to Windows, Prowlarr starts by itself and goes on without CineScout. It also stays on when you close CineScout.", "Από την επόμενη σύνδεση στα Windows, το Prowlarr ξεκινά μόνο του και συνεχίζει χωρίς το CineScout. Μένει ανοιχτό και όταν κλείνεις το CineScout.")), Ui.Good)
    End Sub

    Private Function ProxyPort() As Integer
        Return If(ServerNet.Wanted, ServerNet.Port, 0)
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

    Private Async Sub SaveIndexersClick(o As Object, e As EventArgs)
        Dim name As String, n = 0
        Using d As New SaveFileDialog With {.Filter = L("Indexers", "Indexers") & "|*.json", .FileName = "CineScout-Indexers-" & Date.Now.ToString("yyyy-MM-dd") & ".json", .Title = L("Save Indexers", "Αποθήκευση Indexers")}
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
            name = d.FileName
        End Using
        If Not Await Work(L("Saving the indexers…", "Αποθήκευση των indexers…"), Async Function()
                                                                                       n = Await Task.Run(Function() _srv.SaveIndexers(name))
                                                                                   End Function) Then Return
        If n = 0 Then Say(L("There are no indexers yet. See ""How to add indexers"".", "Δεν υπάρχουν ακόμη indexers. Δες «Πώς προσθέτω indexers»."), Ui.Tan) : Return
        Say(L($"Saved {n} indexers: ", $"Αποθηκεύτηκαν {n} indexers: ") & name & vbCrLf & L("The file holds their keys and passwords. Keep it private.", "Το αρχείο περιέχει τα κλειδιά και τους κωδικούς τους. Μην το μοιράζεσαι."), Ui.Good)
    End Sub

    ''' <summary>Only the indexers, from the small file or out of a whole backup. Everything else in Prowlarr stays, also the password.</summary>
    Private Async Sub ImportIndexersClick(o As Object, e As EventArgs)
        Dim name As String, n As (Added As Integer, Replaced As Integer) = (0, 0)
        Using d As New OpenFileDialog With {.Filter = L("Saved indexers or a Prowlarr backup", "Αποθηκευμένοι indexers ή αντίγραφο του Prowlarr") & "|*.json;*.zip", .Title = L("Import Indexers", "Εισαγωγή Indexers")}
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
            name = d.FileName
        End Using
        If Not Await Work(L("Importing the indexers. Prowlarr restarts…", "Εισαγωγή των indexers. Το Prowlarr επανεκκινεί…"), Async Function()
                                                                                                                             _srv.WantLan = _set.LanOn : _srv.WantDebug = _set.DebugLog
                                                                                                                             n = Await _srv.ImportIndexersAsync(name, CancellationToken.None)
                                                                                                                         End Function) Then Return
        Say(L($"Done: {n.Added} indexers added, {n.Replaced} replaced. All other settings stayed as they were.", $"Έτοιμο: μπήκαν {n.Added} indexers, αντικαταστάθηκαν {n.Replaced}. Οι άλλες ρυθμίσεις έμειναν όπως ήταν."), Ui.Good)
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
                    Await c.SetLoginAsync(PortableServer.User, pass, CancellationToken.None)
                End Using
                NewLogin(pass)
            End Function) Then Return
        _set.UsePortable = True : _set.Url = _srv.LocalUrl : _set.ApiKey = _srv.ApiKey
        _set.ProxySet = ServerNet.Wanted
        Refresh2()
        Say(Imported(found) & L("Done. Prowlarr has a new password, shown above.", "Έτοιμο. Το Prowlarr έχει νέο κωδικό, φαίνεται πιο πάνω."), Ui.Good)
    End Sub

    Private Async Sub PassClick(o As Object, e As EventArgs)
        Dim pass = PortableServer.NewPassword()
        If Await Work(L("Changing the password…", "Αλλαγή κωδικού…"),
            Async Function()
                Using c As New ProwlarrClient(_srv.LocalUrl, _srv.ApiKey)
                    Await c.SetLoginAsync(PortableServer.User, pass, CancellationToken.None)
                End Using
                NewLogin(pass)
            End Function) Then Say(L("Prowlarr has a new password.", "Το Prowlarr έχει νέο κωδικό."), Ui.Good)
    End Sub

    Private Async Sub StartClick(o As Object, e As EventArgs)
        _srv.UserStopped = _running
        If _running Then
            Await Work(L("Stopping…", "Διακοπή…"), Function() _srv.StopAsync())
        Else
            _srv.WantLan = _set.LanOn : _srv.WantDebug = _set.DebugLog
        End If
        If Not _srv.UserStopped AndAlso Await Work(L("Starting…", "Εκκίνηση…"), Function() _srv.StartAsync(CancellationToken.None)) Then
            _set.UsePortable = True
        End If
    End Sub

    Private Async Sub LanClick(o As Object, e As EventArgs)
        _set.LanOn = cLan.Checked
        Await Work(L("Restarting Prowlarr…", "Επανεκκίνηση του Prowlarr…"), AddressOf SettleAsync)
        Await ShowFireAsync()
    End Sub

    Private Async Function SettleAsync() As Task
        _srv.WantLan = _set.LanOn : _srv.WantDebug = _set.DebugLog
        Await _srv.SettleAsync()
    End Function

    Private Async Sub PhoneClick(o As Object, e As EventArgs)
        If Not _set.LanOn AndAlso MessageBox.Show(Me, L("For searches from the phone, Prowlarr has to be open to the devices of your home. It still asks for its key. Open it?", "Για αναζητήσεις από το κινητό, το Prowlarr πρέπει να είναι ανοιχτό στις συσκευές του σπιτιού. Ζητά πάντα το κλειδί του. Να ανοίξει;"),
                               "CineScout", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes Then
            _set.LanOn = True
            If Not Await Work(L("Restarting Prowlarr…", "Επανεκκίνηση του Prowlarr…"), AddressOf SettleAsync) Then Return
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
        lState.Text = L("Running at ", "Τρέχει στο ") & "http://192.168.1.10:9696" : lState.ForeColor = Ui.Good
        bInstall.Text = L("Update Prowlarr", "Ενημέρωση Prowlarr") : bStart.Text = L("Stop", "Διακοπή") : cLan.Checked = True
        For Each c As Control In New Control() {bInstall, bStart, bOpen, bPhone, bPass, bImport, bBackup, cLan, cStart, cKeep}
            c.Enabled = True
        Next
        cLan.Visible = True : lNet.Visible = True : cStart.Visible = Not _set.ServerOnly : cKeep.Visible = cStart.Visible
        For Each c As Control In New Control() {bNet, bOut, bAuto, bStart, bSaveIdx, bLoadIdx, bGuide}
            c.Enabled = True
        Next
        pLogin.Visible = True
        tUser.Text = "cinescout" : tPass.Text = "example-only" : tAddr.Text = "http://192.168.1.10:9696" : tApi.Text = "0123456789abcdef0123456789abcdef"
        lKeep.Text = L("Filled in by itself. CineScout is connected, and Open Prowlarr signs you in without typing. Add your indexers there.", "Συμπληρώθηκαν μόνα τους. Το CineScout είναι συνδεδεμένο, και το «Άνοιγμα Prowlarr» σε συνδέει χωρίς να γράψεις τίποτα. Εκεί πρόσθεσε τους indexers σου.")
    End Sub
End Class

''' <summary>The two ways to connect: four digits for a TV or a box without a camera, a QR code for a phone.</summary>
Public Class ConnectForm
    Inherits Form

    Private ReadOnly lMsg As Label = Ui.Lbl("", Ui.Dim2), lDigits As Label = Ui.Lbl("", Ui.Tan, 40, True), lLeft As Label = Ui.Lbl("", Ui.Dim2)
    Private ReadOnly bNew As Button
    Private ReadOnly _sync As SyncServer
    Private ReadOnly _timer As New System.Windows.Forms.Timer With {.Interval = 500}
    Private _code As TempCode
    Private _joined As Boolean

    Public Sub New(code As String, ip As String, server As Boolean, sync As SyncServer)
        _sync = sync
        Ui.Dress(Me)
        Text = L("Connect Android", "Σύνδεση Android")
        FormBorderStyle = FormBorderStyle.FixedDialog : MaximizeBox = False : MinimizeBox = False : StartPosition = FormStartPosition.CenterParent
        Dim img As Image
        Using g As New QRCodeGenerator(), d = g.CreateQrCode(code, QRCodeGenerator.ECCLevel.M)
            img = Image.FromStream(New MemoryStream(New PngByteQRCode(d).GetGraphic(8)))
        End Using
        bNew = Ui.Btn(L("New code", "Νέος κωδικός"), Sub() NewCode())
        lDigits.Margin = New Padding(0, 2, 0, 0) : lDigits.AccessibleName = L("Four-digit code", "Τετραψήφιος κωδικός")
        Dim tv = Ui.Stack(Head(L("TV, or any device", "Τηλεόραση ή όποια συσκευή")),
            Wide(L("In CineScout on the TV or phone: Settings, Type the 4 digits.", "Στο CineScout της τηλεόρασης ή του κινητού: Ρυθμίσεις, Γράψε τα 4 ψηφία.")),
            lDigits, lLeft, bNew,
            Wide(L("If it asks for the address of this computer: ", "Αν ζητήσει τη διεύθυνση αυτού του υπολογιστή: ") & ip))
        Dim phone = Ui.Stack(Head(L("Phone with a camera", "Κινητό με κάμερα")),
            Wide(L("In CineScout on the phone: Settings, Scan QR code.", "Στο CineScout του κινητού: Ρυθμίσεις, Σάρωση QR.")),
            New PictureBox With {.Image = img, .SizeMode = PictureBoxSizeMode.Zoom, .Size = New Size(230, 230), .BackColor = Color.White, .Margin = New Padding(0, 6, 0, 6)},
            Wide(L("The picture contains your keys. Don't share it.", "Η εικόνα περιέχει τα κλειδιά σου. Μην τη μοιράζεσαι.")))
        For Each x In {tv, phone}
            x.BackColor = Ui.Panel : x.Padding = New Padding(16, 12, 16, 12) : x.Dock = DockStyle.Fill : x.Margin = New Padding(0, 0, If(x Is tv, 12, 0), 12)
        Next
        Dim two As New TableLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .ColumnCount = 2, .RowCount = 1, .Margin = New Padding(0)}
        two.Controls.Add(tv, 0, 0) : two.Controls.Add(phone, 1, 0)
        Dim how = Ui.Lbl(L("The device must be on the same home network. ", "Η συσκευή πρέπει να είναι στο ίδιο δίκτυο του σπιτιού. ") &
            If(server, L("It connects the searches and the sync.", "Συνδέει τις αναζητήσεις και τον συγχρονισμό."), L("It connects only the sync, because Prowlarr is not open to the home network.", "Συνδέει μόνο τον συγχρονισμό, γιατί το Prowlarr δεν είναι ανοιχτό στο δίκτυο του σπιτιού.")), Ui.Dim2)
        For Each x In {how, lMsg}
            x.MaximumSize = New Size(600, 0)
        Next
        Dim s = Ui.Stack(how, two, lMsg, Ui.Flow(Ui.Btn(L("Close", "Κλείσιμο"), Sub() Close(), True), Ui.Btn(L("Copy as text", "Αντιγραφή ως κείμενο"), Sub() Clipboard.SetText(code)),
            Ui.Btn(L("It doesn't connect", "Δεν συνδέεται"), Sub() Allow(Me, lMsg))))
        s.Padding = New Padding(18)
        Controls.Add(s)
        If _sync IsNot Nothing Then AddHandler _sync.Joined, AddressOf Joined
        Dim blocks = Firewall.Blocks()
        If blocks.Count > 0 Then lMsg.ForeColor = Ui.Tan : lMsg.Text = Firewall.BlockText(blocks)
        NewCode()
        Ui.Fit(Me, s)
        AddHandler _timer.Tick, Sub() Tell()
        _timer.Start()
    End Sub

    Private Shared Function Head(t As String) As Label
        Return Ui.Lbl(t, size:=12, bold:=True)
    End Function

    Private Shared Function Wide(t As String) As Label
        Dim x = Ui.Lbl(t, Ui.Dim2) : x.MaximumSize = New Size(260, 0)
        Return x
    End Function

    Private Sub NewCode()
        _code = New TempCode() : _joined = False
        If _sync IsNot Nothing Then _sync.Code = _code
        lDigits.Text = String.Join(" ", _code.Digits.ToCharArray())
        Tell()
    End Sub

    Private Sub Tell()
        If _joined Then Return
        ' Time that ran out brings new digits; wrong tries do not, so that nobody can go on guessing.
        If Date.UtcNow >= _code.Until Then NewCode() : Return
        Dim t = _code.Until - Date.UtcNow
        lLeft.ForeColor = If(_code.Alive, Ui.Dim2, Ui.Tan)
        lLeft.Text = If(_code.Alive, L($"Works for {t.Minutes}:{t.Seconds:00} more", $"Ισχύει για {t.Minutes}:{t.Seconds:00} ακόμα"), L("Too many wrong tries. Press New code.", "Πολλές λάθος προσπάθειες. Πάτησε «Νέος κωδικός»."))
        If Not _code.Alive Then lDigits.Text = "– – – –"
    End Sub

    Private Sub Joined(name As String)
        If IsDisposed OrElse Not IsHandleCreated Then Return
        BeginInvoke(Sub()
                        _joined = True
                        lDigits.Text = "✓" : lLeft.ForeColor = Ui.Good : lLeft.Text = L("Connected: ", "Συνδέθηκε: ") & name
                    End Sub)
    End Sub

    Friend Sub Demo()
        _timer.Stop() : lDigits.Text = "4 0 7 2" : lLeft.Text = L("Works for 4:31 more", "Ισχύει για 4:31 ακόμα")
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        MyBase.OnFormClosed(e)
        _timer.Dispose()
        If _sync IsNot Nothing Then RemoveHandler _sync.Joined, AddressOf Joined : _sync.Code = Nothing
    End Sub

    ''' <summary>The only step that needs administrator rights, and only if the user presses it.</summary>
    Friend Shared Async Sub Allow(owner As Form, lMsg As Label)
        If MessageBox.Show(owner, L("Let devices of your home network reach CineScout and Prowlarr through the Windows firewall? Windows will ask for your permission.", "Να επιτρέπεται στις συσκευές του σπιτιού να βρίσκουν το CineScout και το Prowlarr μέσα από το τείχος προστασίας; Τα Windows θα ζητήσουν την άδειά σου."), "CineScout", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
        Dim ok = Await Firewall.OpenAsync(), cafe = Await Firewall.IsPublicAsync()
        ' Some firewall programs put their rule back at once.
        If ok Then Await Task.Delay(2500)
        If owner.IsDisposed Then Return
        Dim blocks = Firewall.Blocks()
        If blocks.Count > 0 Then lMsg.ForeColor = Ui.Tan : lMsg.Text = Firewall.BlockText(blocks) : Return
        lMsg.ForeColor = If(ok AndAlso Not cafe, Ui.Good, Ui.Tan)
        lMsg.Text = If(Not ok, L("The firewall was not changed.", "Το τείχος προστασίας δεν άλλαξε."), If(cafe, L("Allowed, but Windows treats this network as Public. If it is your home, set it to Private in the network settings of Windows.", "Επιτράπηκε, αλλά τα Windows θεωρούν αυτό το δίκτυο Δημόσιο. Αν είναι του σπιτιού σου, κάνε το Ιδιωτικό στις ρυθμίσεις δικτύου των Windows."),
            L("Allowed. Try again on the device.", "Επιτράπηκε. Δοκίμασε ξανά στη συσκευή.")))
    End Sub
End Class

''' <summary>Brings the app to a phone (QR code) or a TV (an address short enough to type).</summary>
Public Class InstallForm
    Inherits Form

    ''' <summary>address = this computer with its port, "" when there is no home network.</summary>
    Public Sub New(address As String)
        Ui.Dress(Me)
        Text = L("Install on Android", "Εγκατάσταση σε Android")
        FormBorderStyle = FormBorderStyle.FixedDialog : MaximizeBox = False : MinimizeBox = False : StartPosition = FormStartPosition.CenterParent
        Dim lMsg = Ui.Lbl("", Ui.Dim2), img As Image
        Using g As New QRCodeGenerator(), d = g.CreateQrCode(Updater.Apk, QRCodeGenerator.ECCLevel.M)
            img = Image.FromStream(New MemoryStream(New PngByteQRCode(d).GetGraphic(8)))
        End Using
        Dim head = Function(t As String) Ui.Lbl(t, size:=12, bold:=True)
        Dim wide = Function(t As String, w As Integer) As Label
                       Dim x = Ui.Lbl(t, Ui.Dim2) : x.MaximumSize = New Size(w, 0)
                       Return x
                   End Function
        Dim phone = Ui.Stack(head(L("Phone or tablet", "Κινητό ή tablet")), wide(L("Scan it with the camera. It downloads the newest CineScout.apk.", "Σάρωσέ το με την κάμερα. Κατεβάζει το νεότερο CineScout.apk."), 260),
            New PictureBox With {.Image = img, .SizeMode = PictureBoxSizeMode.Zoom, .Size = New Size(230, 230), .BackColor = Color.White, .Margin = New Padding(0, 6, 0, 6)})
        Dim both As New TableLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .ColumnCount = 2, .RowCount = 1, .Margin = New Padding(0)}
        both.Controls.Add(phone, 0, 0)
        Dim tv As TableLayoutPanel = Nothing
        If address <> "" Then
            Dim link = Ui.Lbl(address, Ui.Tan, 17, True) : link.Margin = New Padding(0, 6, 0, 6)
            tv = Ui.Stack(head(L("Android TV", "Android TV")),
                wide(L("Install the app ""Downloader"" from the TV's store, open it and type:", "Εγκατάστησε την εφαρμογή «Downloader» από το κατάστημα της τηλεόρασης, άνοιξέ την και γράψε:"), 270), link,
                wide(L("It also works in the browser of a phone. The device must be on the same home network, and CineScout open here.", "Δουλεύει και στον browser ενός κινητού. Η συσκευή πρέπει να είναι στο ίδιο δίκτυο του σπιτιού και το CineScout ανοιχτό εδώ."), 270),
                Ui.Btn(L("It doesn't open", "Δεν ανοίγει"), Sub() ConnectForm.Allow(Me, lMsg)))
            both.Controls.Add(tv, 1, 0)
        End If
        For Each x In {phone, tv}
            If x Is Nothing Then Continue For
            x.BackColor = Ui.Panel : x.Padding = New Padding(16, 12, 16, 12) : x.Dock = DockStyle.Fill : x.Margin = New Padding(0, 0, If(x Is phone AndAlso tv IsNot Nothing, 12, 0), 12)
        Next
        lMsg.MaximumSize = New Size(600, 0)
        Dim s = Ui.Stack(both, wide(L("Android asks once whether the browser may install apps: allow it. Then press Connect here. Android 8 or newer.", "Το Android ρωτά μία φορά αν ο browser μπορεί να εγκαθιστά εφαρμογές: επίτρεψέ το. Μετά πάτησε εδώ «Σύνδεση». Android 8 ή νεότερο."), If(tv Is Nothing, 280, 600)), lMsg,
            Ui.Flow(Ui.Btn(L("Close", "Κλείσιμο"), Sub() Close(), True), Ui.Btn(L("Copy link", "Αντιγραφή συνδέσμου"), Sub()
                                                                                                                              Clipboard.SetText(Updater.Apk)
                                                                                                                              lMsg.ForeColor = Ui.Good : lMsg.Text = L("Copied: ", "Αντιγράφηκε: ") & Updater.Apk
                                                                                                                          End Sub),
                Ui.Btn(L("Connect…", "Σύνδεση…"), Sub() DialogResult = DialogResult.Yes)))
        s.Padding = New Padding(18)
        Controls.Add(s)
        Ui.Fit(Me, s)
    End Sub
End Class
