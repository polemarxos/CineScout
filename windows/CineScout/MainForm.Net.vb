''' <summary>Keeps the network engine running and shows its state.</summary>
Partial Public Class MainForm
    Private ReadOnly lNet As Label = Ui.Lbl("", Ui.Dim2)
    Private WithEvents NetTimer As New System.Windows.Forms.Timer With {.Interval = 5000}

    ' Prowlarr that stays on after closing needs the engine to stay on too, otherwise its searches would be blocked.
    Private Function WantDetached() As Boolean
        Return _set.KeepsServer AndAlso _set.UsePortable AndAlso _set.Net <> NetMode.Direct AndAlso Not OwnNet()
    End Function

    Private Async Function StartNetAsync(quiet As Boolean) As Task
        If quiet AndAlso NetEngine.Running Then NetTimer.Start() : Await ShowNet() : Return
        NetTimer.Stop() ' it must not start a second engine meanwhile
        NetEngine.Mode = _set.Net
        lNet.ForeColor = Ui.Dim2 : lNet.Text = L("Network: connecting…", "Δίκτυο: σύνδεση…")
        If _set.NetToken = "" Then _set.NetToken = NetEngine.NewToken()
        NetEngine.Token = _set.NetToken : NetEngine.ProxyPort = _set.NetProxyPort
        Try
            If _set.NetLeft <> "" Then Await NetEngine.StopOldAsync(_set.NetLeft) : _set.NetLeft = ""
            StreamCleanUp()
            Await NetEngine.StartAsync(_set.Net, _set.NetCard, _set.WireGuard, StreamFolder.Inside(""), WantDetached())
            _set.NetProxyPort = NetEngine.ProxyPort
            If NetEngine.Detached Then _set.NetLeft = NetEngine.ControlUrl
            SaveNow()
        Catch ex As NetException
            lNet.ForeColor = Ui.Bad : lNet.Text = Ui.Explain(ex)
            NetTimer.Start()
            If quiet Then Return
            Throw
        End Try
        NetTimer.Start()
        Await ShowNet()
    End Function

    Private Sub StreamCleanUp()
        Dim chosen = _set.StreamIn
        StreamFolder.Clean(StreamFolder.Inside(""))
        StreamFolder.Clean(Path.Combine(Settings.DataDir, "stream")) ' the place before 1.14.3
        If chosen <> "" Then Task.Run(Sub() StreamFolder.Clean(StreamFolder.Inside(chosen))).Wait(3000) ' a drive that is gone must not hold the start up
    End Sub

    Private Async Function ShowNet() As Task
        If _set.Net = NetMode.Direct Then lNet.Text = If(NetEngine.Running, "", lNet.Text) : Return
        If Not NetEngine.Running Then Return
        Dim s = Await NetEngine.StatusAsync()
        If _closing Then Return
        If s.Up <> _wasUp Then _wasUp = s.Up : DebugLog.Write("engine", "chosen network up: " & s.Up & " " & s.Detail)
        lNet.ForeColor = If(s.Up, Ui.Good, Ui.Bad)
        lNet.Text = If(_set.Net = NetMode.WireGuard, "WireGuard", _set.NetCard) & If(s.Up, L(": on, everything goes through it", ": ενεργό, όλα περνούν από εδώ"), L(": down, nothing is sent", ": εκτός, δεν στέλνεται τίποτα"))
    End Function

    Private Async Sub NetTimer_Tick(o As Object, e As EventArgs) Handles NetTimer.Tick
        If _closing OrElse _demo Then Return
        ' The card came back, or the engine ended: try again by itself.
        If Not NetEngine.Running Then
            NetTimer.Stop()
            Await StartNetAsync(True)
            If NetEngine.Running AndAlso Not _closing Then
                If grid.Items.Count = 0 AndAlso Not _set.ServerOnly Then Dim t = LoadCatalog(True)
                If _client Is Nothing Then Await ConnectAsync()
            End If
        Else
            Await ShowNet()
        End If
        If Not _closing AndAlso ServerNet.Own AndAlso ServerNet.Mode <> NetMode.Direct AndAlso Not ServerNet.Running AndAlso Not _again Then
            _again = True
            Await StartServerNetAsync(True)
            If ServerNet.Running AndAlso Not _closing Then Await ConnectAsync(True)
            _again = False
        End If
        If _set.ServerOnly Then Ui.StayAwake(False)
        _ticks += 1
        If Not _closing AndAlso Date.Now >= _updateLook Then Await LookForUpdate(False)
        If _ticks Mod 6 = 0 Then ShowAddress() : UpdateUnseen()
        If _ticks Mod 2 = 0 Then Await NoteBlocksAsync()
        If Not _closing AndAlso NetEngine.Running AndAlso Not _set.ServerOnly Then Await LookForEpisodesAsync()
        If _ticks Mod 6 = 0 AndAlso Not _closing Then Await HealAsync()
        If _ticks >= 120 AndAlso _ticks Mod 6 = 0 AndAlso Not _closing Then Dim t = UpdateServerAsync(_setupStop.Token)
    End Sub

    Private _ticks, _misses As Integer
    Private _wasUp, _again As Boolean

    ''' <summary>Every half minute: a catalogue that did not load and a Prowlarr that went away are tried again.</summary>
    Private Async Function HealAsync() As Task
        If _cts IsNot Nothing OrElse _connecting OrElse Application.OpenForms.Cast(Of Form)().Any(Function(f) f.Modal AndAlso (f IsNot _serverForm OrElse Not _set.ServerOnly OrElse _serverForm.Busy)) Then Return ' busy, or another window is open
        If _catalogFailed AndAlso _discover AndAlso Not _set.ServerOnly Then Dim t = LoadCatalog(True)
        If WantsServer() Then
            If Date.Now < _nextSetup OrElse Not NetEngine.Running Then Return
            Await SetUpServerAsync()
            If Not _closing Then Await ConnectAsync() : StartSync()
            Return
        End If
        If (_set.Url = "" AndAlso Not _set.UsePortable) OrElse (_set.UsePortable AndAlso _server.UserStopped) Then Return
        If _client Is Nothing Then Await ConnectAsync(True) : StartSync() : Return
        If _set.UsePortable AndAlso _set.SrvPass = "" AndAlso _server.IsInstalled Then Await KnowLoginAsync()
        Dim c = _client, alive = False
        Try
            Using cts As New CancellationTokenSource(10000)
                Await c.VersionAsync(cts.Token)
                alive = True
            End Using
        Catch ex As Exception
        End Try
        _misses = If(alive, 0, _misses + 1)
        If _misses < 2 OrElse _closing OrElse c IsNot _client OrElse _cts IsNot Nothing Then Return
        _misses = 0
        Await ConnectAsync(True)
    End Function

    ''' <summary>The portable Prowlarr goes the same way as the app.</summary>
    Private Async Function ApplyProxyAsync() As Task
        Dim want = ServerNet.Wanted
        If Not want AndAlso Not _set.ProxySet Then Return
        If Not Await _server.IsRunningAsync() Then Return
        Using c As New ProwlarrClient(_server.LocalUrl, _server.ApiKey), cts As New CancellationTokenSource(15000)
            Await c.SetProxyAsync(want, ServerNet.Port, NetEngine.Token, cts.Token)
        End Using
        _set.ProxySet = want
        SaveNow()
    End Function

    Private Async Sub NetClick(o As Object, e As EventArgs)
        Dim before = (_set.Net, _set.NetCard, _set.WireGuard)
        Using d As New NetworkForm(_set, Async Function()
                                             Dim problem As Exception = Nothing
                                             Try
                                                 Await StartNetAsync(False)
                                             Catch ex As NetException
                                                 problem = ex ' Prowlarr still has to leave the old way at once
                                             End Try
                                             Await StartServerNetAsync(True)
                                             If _set.UsePortable AndAlso _server.IsInstalled Then Await ApplyProxyAsync()
                                             If problem IsNot Nothing Then Throw problem
                                         End Function)
            d.ShowDialog(Me)
        End Using
        SaveNow()
        If before.Equals((_set.Net, _set.NetCard, _set.WireGuard)) OrElse _closing Then Return
        Dim t = LoadCatalog(True)
        Await ConnectAsync()
    End Sub

    Friend Sub DemoNet()
        lNet.ForeColor = Ui.Good : lNet.Text = "WireGuard" & L(": on, everything goes through it", ": ενεργό, όλα περνούν από εδώ")
    End Sub
End Class
