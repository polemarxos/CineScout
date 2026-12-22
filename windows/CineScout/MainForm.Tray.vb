Imports System.ComponentModel

''' <summary>Running without a window: next to the clock, before anyone signs in, or as nothing but a server.</summary>
Partial Public Class MainForm
    ''' <summary>Set before the first show: the window stays away until somebody asks for it.</summary>
    <DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Friend Property StartHidden As Boolean
    Private _begun, _quit, _hiddenBegin As Boolean
    Private _serverForm As ServerForm

    ' Nobody can see or answer a window before signing in.
    Private Shared ReadOnly Alone As Boolean = Not Environment.UserInteractive

    Private Function StaysOn() As Boolean
        Return _set.ServerOnly OrElse _set.WithWindows > 0
    End Function

    Protected Overrides Sub SetVisibleCore(value As Boolean)
        If value AndAlso (StartHidden OrElse _set.ServerOnly OrElse Alone) AndAlso Not _demo Then
            If Not IsHandleCreated Then CreateHandle()
            MyBase.SetVisibleCore(False)
            If Not _hiddenBegin Then
                _hiddenBegin = True
                BeginInvoke(Async Sub()
                                Dim t = BeginAsync()
                                If _set.ServerOnly AndAlso Not StartHidden AndAlso Not Alone Then OpenServer()
                                StartHidden = False
                                Await t
                            End Sub)
            End If
            Return
        End If
        MyBase.SetVisibleCore(value)
    End Sub

    Private Sub MakeTray()
        If Alone OrElse _demo OrElse _closing Then Return
        If _tray Is Nothing Then
            _tray = New NotifyIcon With {.Icon = Icon, .Text = If(_set.ServerOnly, "CineScout Server", "CineScout")}
            AddHandler _tray.BalloonTipClicked, Sub() If _trayItem IsNot Nothing Then OpenNews() Else ShowMe()
            AddHandler _tray.MouseClick, Sub(o, e) If e.Button = MouseButtons.Left Then If _trayItem IsNot Nothing Then OpenNews() Else ShowMe()
            AddHandler _tray.BalloonTipClosed, Sub() If Not StaysOn() Then _tray.Visible = False
            Dim m As New ContextMenuStrip()
            m.Items.Add(L("Open", "Άνοιγμα"), Nothing, Sub() ShowMe())
            If Not _set.ServerOnly Then m.Items.Add(L("Server…", "Διακομιστής…"), Nothing, Sub() OpenServer())
            m.Items.Add(L("Open Prowlarr", "Άνοιγμα Prowlarr"), Nothing, Sub() OpenProwlarr())
            m.Items.Add(New ToolStripSeparator())
            m.Items.Add(L("Exit", "Έξοδος"), Nothing, Sub() Quit())
            _tray.ContextMenuStrip = m
        End If
        If StaysOn() Then _tray.Visible = True
    End Sub

    Private Sub Quit()
        If _serverForm IsNot Nothing AndAlso _serverForm.Busy Then Return
        _quit = True
        _serverForm?.Close()
        Close()
        _quit = _closing
    End Sub

    ''' <summary>Somebody opened CineScout again, or pressed the icon next to the clock.</summary>
    Friend Sub ShowMe()
        If _closing Then Return
        If Alone Then _quit = True : Close() : Return ' the copy with a window takes over
        If _set.ServerOnly Then OpenServer() : Return
        StartHidden = False
        If Not Visible Then Show()
        If WindowState = FormWindowState.Minimized Then WindowState = FormWindowState.Normal
        Ui.BringUp(If(Application.OpenForms.Cast(Of Form)().LastOrDefault(Function(f) f.Modal AndAlso f.Visible), Me).Handle)
    End Sub

    ''' <summary>True when closing the window only hides it.</summary>
    Private Function HideInstead(e As FormClosingEventArgs) As Boolean
        If _quit OrElse Alone OrElse Not StaysOn() OrElse e.CloseReason <> CloseReason.UserClosing OrElse Program.Restart OrElse Program.NextExe <> "" Then Return False
        e.Cancel = True
        Hide() : MakeTray() : SaveNow()
        If Not _set.TraySeen Then
            _set.TraySeen = True
            _tray.ShowBalloonTip(9000, "CineScout", L("Goes on next to the clock, so that your phone can use it. Right click there to exit.", "Συνεχίζει δίπλα στο ρολόι, για να το χρησιμοποιεί το κινητό. Δεξί κλικ εκεί για έξοδο."), ToolTipIcon.Info)
        End If
        Return True
    End Function

    ' ---- the server window

    Private Async Sub OpenServer()
        If _serverForm IsNot Nothing Then Ui.BringUp(_serverForm.Handle) : Return
        If _cts IsNot Nothing OrElse Application.OpenForms.Cast(Of Form)().Any(Function(f) f.Modal) Then ShowMe() : Return
        Dim before = _set.ServerOnly
        _serverForm = New ServerForm(_set, _server, Sub(w) ConnectPhone(w), New ServerTools With {
            .Network = AddressOf ServerNetAsync, .NetworkText = AddressOf ServerNetText, .Log = AddressOf SaveLogAsync, .Changed = AddressOf ServerChangedAsync, .Package = AddressOf MakePackage, .Open = AddressOf OpenProwlarr, .Stale = Function() _loginStale,
            .Setup = Function() If(_setup < 0, "", SetupText()), .SetupPercent = Function() Math.Clamp(_setup, 0, 100), .KnownLogin = Sub() _loginStale = False})
        Try
            _serverForm.ShowDialog(If(Visible, Me, Nothing))
        Finally
            _serverForm.Dispose() : _serverForm = Nothing
        End Try
        If _closing Then Return
        SaveNow()
        If _set.ServerOnly <> before Then Program.Restart = True : _quit = True : Close() : Return
        MakeTray()
        If _tray IsNot Nothing AndAlso Not StaysOn() Then _tray.Visible = False
        If _set.ServerOnly AndAlso Not _set.TraySeen Then
            _set.TraySeen = True
            _tray?.ShowBalloonTip(9000, "CineScout Server", L("The server goes on next to the clock.", "Ο διακομιστής συνεχίζει δίπλα στο ρολόι."), ToolTipIcon.Info)
        End If
        Await ServerChangedAsync()
    End Sub

    ''' <summary>After something changed in the server window: network, Prowlarr and the phone connection follow.</summary>
    Private Async Function ServerChangedAsync() As Task
        If _closing Then Return
        SaveNow()
        If NetEngine.Detached <> WantDetached() Then Await StartNetAsync(False)
        If ServerNet.Own AndAlso ServerNet.Running AndAlso ServerNet.Detached <> _set.KeepServer Then Await StartServerNetAsync(True)
        If _closing Then Return
        Await ConnectAsync()
        StartSync()
    End Function

    ' ---- Prowlarr's own network

    ' Two tunnels with one key would push each other out, so the same configuration means the same tunnel.
    Private Function OwnNet() As Boolean
        Return _set.SrvNet >= 0 AndAlso Not (_set.SrvNet = NetMode.WireGuard AndAlso _set.Net = NetMode.WireGuard AndAlso _set.SrvWireGuard.Trim() = _set.WireGuard.Trim())
    End Function

    Private Async Function StartServerNetAsync(quiet As Boolean) As Task
        ServerNet.Own = OwnNet()
        If Not ServerNet.Own Then Await ServerNet.StopAsync() : Return
        ServerNet.Mode = CType(_set.SrvNet, NetMode) : ServerNet.ProxyPort = _set.SrvProxyPort
        If _set.NetToken = "" Then _set.NetToken = NetEngine.NewToken()
        NetEngine.Token = _set.NetToken
        Try
            If _set.SrvLeft <> "" Then Await NetEngine.StopOldAsync(_set.SrvLeft) : _set.SrvLeft = ""
            Await ServerNet.StartAsync(CType(_set.SrvNet, NetMode), _set.SrvCard, _set.SrvWireGuard, Path.Combine(Settings.DataDir, "stream-prowlarr"), _set.KeepServer)
            _set.SrvProxyPort = ServerNet.ProxyPort
            If ServerNet.Detached Then _set.SrvLeft = ServerNet.ControlUrl
            SaveNow()
        Catch ex As NetException
            DebugLog.Write("engine-prowlarr", Ui.Explain(ex))
            If Not quiet Then Throw
        End Try
    End Function

    Private Function ServerNetText() As String
        If _set.SrvNet > 0 AndAlso ServerNet.Own AndAlso Not ServerNet.Running AndAlso _begun Then Return L("Prowlarr's network is down, nothing goes out: ", "Το δίκτυο του Prowlarr είναι εκτός, δεν βγαίνει τίποτα: ") & If(_set.SrvNet = NetMode.WireGuard, "WireGuard", _set.SrvCard)
        If _set.SrvNet < 0 Then
            If _set.Net = NetMode.Direct Then Return L("Prowlarr's network: normal connection", "Δίκτυο του Prowlarr: κανονική σύνδεση")
            Return L("Prowlarr's network: ", "Δίκτυο του Prowlarr: ") & If(_set.Net = NetMode.WireGuard, "WireGuard", _set.NetCard) & L(", like CineScout", ", όπως το CineScout")
        End If
        Return L("Prowlarr's network: ", "Δίκτυο του Prowlarr: ") & If(_set.SrvNet = NetMode.WireGuard, L("only WireGuard", "μόνο WireGuard"), If(_set.SrvNet = NetMode.NetworkCard, L("only ", "μόνο ") & _set.SrvCard, L("normal connection", "κανονική σύνδεση")))
    End Function

    Private Function ServerNetAsync(owner As Form) As Task
        Using d As New NetworkForm(_set, Async Function()
                                             If _set.SrvNet < 0 AndAlso Not NetEngine.Running Then Await StartNetAsync(False)
                                             Dim problem As Exception = Nothing
                                             Try
                                                 Await StartServerNetAsync(False)
                                             Catch ex As NetException
                                                 problem = ex
                                             End Try
                                             ' Also when it failed: Prowlarr must leave the old way at once.
                                             Await ConnectAsync()
                                             If problem IsNot Nothing Then Throw problem
                                         End Function, True)
            d.ShowDialog(owner)
        End Using
        SaveNow()
        Return Task.CompletedTask
    End Function

    ' ---- a server for another computer

    Private Sub MakePackage(target As String, progress As IProgress(Of Double))
        Dim s As New Settings With {
            .ServerOnly = True, .UsePortable = True, .StartServer = True, .LanOn = True, .DebugLog = _set.DebugLog, .SrvUser = _set.SrvUser, .SrvPass = _set.SrvPass, .Language = If(Ui.Greek, "el", "en"), .Outside = If(_set.Outside.Contains("://"), _set.Outside, ""),
            .Net = If(_set.SrvNet >= 0, CType(_set.SrvNet, NetMode), _set.Net), .NetCard = If(_set.SrvNet >= 0, _set.SrvCard, _set.NetCard), .WireGuard = If(_set.SrvNet >= 0, _set.SrvWireGuard, _set.WireGuard)}
        If s.Net <> NetMode.WireGuard Then s.WireGuard = ""
        ServerPackage.Save(target, AppContext.BaseDirectory, _server, s.ToJson(), L(
            "CineScout Server" & vbLf & vbLf & "1. Unpack this folder on the other computer, for example C:\CineScout-Server (not in Program Files)." & vbLf & "2. Open CineScout.exe. Prowlarr starts with your indexers and settings, and the same sign-in as before." & vbLf &
            "3. Say Yes to the question about the Windows firewall." & vbLf & "4. In ""Start with Windows"" choose ""When the computer turns on"", if it is a server that nobody signs in to." & vbLf & "5. On the phone: Settings, Find my computer." & vbLf & vbLf &
            "If a network interface was chosen for Prowlarr, choose it again in Prowlarr's network; until then nothing goes out." & vbLf & "A WireGuard configuration must run on one computer at a time." & vbLf & "This folder holds the keys of your indexers. Don't share it." & vbLf & vbLf & "Use from outside the home: ",
            "CineScout Server" & vbLf & vbLf & "1. Αποσυμπίεσε αυτόν τον φάκελο στον άλλο υπολογιστή, π.χ. C:\CineScout-Server (όχι στο Program Files)." & vbLf & "2. Άνοιξε το CineScout.exe. Το Prowlarr ξεκινά με τους indexers και τις ρυθμίσεις σου, και τον ίδιο κωδικό σύνδεσης." & vbLf &
            "3. Απάντησε Ναι στην ερώτηση για το τείχος προστασίας των Windows." & vbLf & "4. Στο «Εκκίνηση με τα Windows» διάλεξε «Όταν ανάβει ο υπολογιστής», αν είναι server όπου δεν συνδέεται κανείς." & vbLf & "5. Στο κινητό: Ρυθμίσεις, Βρες τον υπολογιστή μου." & vbLf & vbLf &
            "Αν είχε οριστεί κάρτα δικτύου για το Prowlarr, διάλεξέ την ξανά στο «Δίκτυο του Prowlarr». Μέχρι τότε δεν βγαίνει τίποτα." & vbLf & "Μια ρύθμιση WireGuard πρέπει να τρέχει σε έναν υπολογιστή κάθε φορά." & vbLf & "Ο φάκελος περιέχει τα κλειδιά των indexers σου. Μην τον μοιράζεσαι." & vbLf & vbLf & "Χρήση εκτός σπιτιού: ") & OutsideForm.GuideUrl & vbLf, progress)
    End Sub
End Class
