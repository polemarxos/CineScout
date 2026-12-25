Imports System.ComponentModel

''' <summary>Running without a window: next to the clock, before anyone signs in, or as nothing but a server.</summary>
Partial Public Class MainForm
    ''' <summary>Set before the first show: the window stays away until somebody asks for it.</summary>
    <DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Friend Property StartHidden As Boolean
    ''' <summary>Started by Windows only to start Prowlarr: no window, and it leaves as soon as Prowlarr runs.</summary>
    <DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Friend Property OnlyServer As Boolean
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

    ''' <summary>
    ''' The network that was chosen for Prowlarr, then Prowlarr, and away. The engine and Prowlarr go on by themselves.
    ''' Until a chosen network is there (a VPN that connects later), it waits without a window. If somebody opens CineScout meanwhile, it becomes the app.
    ''' </summary>
    Private Async Function ServerAloneAsync() As Task
        Dim done = False
        If _set.ServerAlone AndAlso _set.UsePortable AndAlso _server.IsInstalled Then
            For i = 0 To Integer.MaxValue
                If i > 0 Then Await Task.Delay(If(i < 30, 5000, 20000))
                If _closing OrElse Not OnlyServer Then Exit For
                Await StartNetAsync(True) : NetTimer.Stop()
                If _closing Then Return
                If ServerNet.Mode = NetMode.Direct OrElse Not ServerNet.Running Then Await StartServerNetAsync(True)
                If _closing Then Return
                Await ConnectAsync()
                If _closing Then Return
                Dim net = If(ServerNet.Own, ServerNet.Mode = NetMode.Direct OrElse ServerNet.Running, _set.Net = NetMode.Direct OrElse NetEngine.Running)
                done = net AndAlso Await _server.IsRunningAsync()
                If done Then Exit For
                If i = 0 Then DebugLog.Write("start", "Prowlarr alone: waiting, network " & net)
            Next
        Else
            done = True
        End If
        If _closing Then Return
        If OnlyServer AndAlso _set.UsePortable Then
            _aloneStop = CancellationTokenSource.CreateLinkedTokenSource(_setupStop.Token)
            Await UpdateServerAsync(_aloneStop.Token)
            If _closing Then Return
        End If
        If OnlyServer Then
            DebugLog.Write("start", "Prowlarr alone: ready, CineScout leaves")
            _quit = True : Close()
            Return
        End If
        _begun = False
        Await BeginAsync()
    End Function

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
        StartHidden = False : OnlyServer = False : _aloneStop?.Cancel()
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
            .Network = AddressOf ServerNetAsync, .NetworkText = AddressOf ServerNetText, .Log = AddressOf SaveLogAsync, .Changed = AddressOf ServerChangedAsync, .Open = AddressOf OpenProwlarr, .Stale = Function() _loginStale,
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
        If ServerNet.Own AndAlso ServerNet.Running AndAlso ServerNet.Detached <> _set.KeepsServer Then Await StartServerNetAsync(True)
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
            Await ServerNet.StartAsync(CType(_set.SrvNet, NetMode), _set.SrvCard, _set.SrvWireGuard, Path.Combine(Settings.DataDir, "stream-prowlarr"), _set.KeepsServer)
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
End Class
