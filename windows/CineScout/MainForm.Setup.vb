''' <summary>Prowlarr without any button: downloaded, started, signed in and connected at the first start of CineScout.</summary>
Partial Public Class MainForm
    ''' <summary>-1 = nothing to do, 0 to 100 = downloading, 101 = first start.</summary>
    Private _setup As Integer = -1
    Private _nextSetup As Date
    Private _loginSeen, _loginStale As Boolean
    Private ReadOnly _setupStop As New CancellationTokenSource()

    ' Not for somebody who uses a Prowlarr that runs elsewhere.
    Private Function WantsServer() As Boolean
        Return Not _demo AndAlso Not _closing AndAlso Not _server.IsInstalled AndAlso (_set.UsePortable OrElse _set.ServerOnly OrElse _set.Url = "")
    End Function

    Private Async Function SetUpServerAsync() As Task
        If _connecting OrElse Not WantsServer() OrElse Date.Now < _nextSetup Then Return
        _connecting = True : _setup = 0
        Try
            DebugLog.Write("setup", "Prowlarr is not here yet: downloading it")
            lConn.ForeColor = Ui.Dim2 : lConn.Text = SetupText()
            _server.WantLan = _set.LanOn : _server.WantDebug = _set.DebugLog
            Dim getting = _server.InstallAsync(New Progress(Of Double)(Sub(v)
                                                                          If _closing OrElse _setup < 0 OrElse _setup > 100 Then Return
                                                                          _setup = CInt(Math.Clamp(v * 100, 0, 100)) : lConn.Text = SetupText()
                                                                      End Sub), _setupStop.Token)
            ' The question about the firewall can be answered meanwhile.
            If _set.LanOn AndAlso Not Alone Then Await Firewall.OfferAsync(Me, _set)
            Await getting
            If _closing Then Return
            ' From here on it is there: if the first start breaks off, the normal connecting goes on with it.
            If _set.Url = "" OrElse _set.UsePortable Then _set.UsePortable = True : SaveNow()
            _setup = 101 : lConn.Text = SetupText()
            Dim pass = PortableServer.NewPassword()
            DebugLog.Hide(pass)
            Await _server.FirstStartAsync(pass, _setupStop.Token)
            If _closing Then Return
            _set.SrvUser = PortableServer.User : _set.SrvPass = pass : _loginSeen = True : _loginStale = False
            _set.ProxySet = ServerNet.Wanted
            If _set.UsePortable Then _set.Url = _server.LocalUrl : _set.ApiKey = _server.ApiKey
            SaveNow()
        Catch ex As Exception
            _nextSetup = Date.Now.AddMinutes(5)
            DebugLog.Write("setup", "did not work: " & ex.ToString())
            If Not _closing Then _setupProblem = Ui.Explain(ex)
        Finally
            _setup = -1 : _connecting = False
        End Try
    End Function

    Private _setupProblem As String = ""

    Private Function SetupText() As String
        Return If(_setup > 100, L("Starting Prowlarr for the first time…", "Πρώτη εκκίνηση του Prowlarr…"), L("Downloading Prowlarr, about 100 MB: ", "Λήψη του Prowlarr, περίπου 100 MB: ") & Math.Max(0, _setup) & "%")
    End Function

    ''' <summary>The app knows the sign-in of its own Prowlarr. One from before, which nobody wrote down here, gets a new password.</summary>
    Private Async Function KnowLoginAsync() As Task
        Try
            Await LearnLoginAsync()
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is ProwlarrException
            DebugLog.Write("setup", "the sign-in could not be set: " & ex.Message) ' the searches use the key and work without it
        End Try
    End Function

    Private Async Function LearnLoginAsync() As Task
        If _set.SrvPass = "" Then
            Dim pass = PortableServer.NewPassword()
            DebugLog.Hide(pass)
            Using c As New ProwlarrClient(_server.LocalUrl, _server.ApiKey), cts As New CancellationTokenSource(20000)
                Await c.SetLoginAsync(PortableServer.User, pass, cts.Token)
            End Using
            _set.SrvUser = PortableServer.User : _set.SrvPass = pass : _loginSeen = True : _loginStale = False
            DebugLog.Write("setup", "Prowlarr has a new password that CineScout knows")
            SaveNow()
        ElseIf Not _loginSeen Then
            _loginStale = Not Await SignIn.WorksAsync(_server.LocalUrl, _set.SrvUser, _set.SrvPass)
            _loginSeen = True
            If _loginStale Then DebugLog.Write("setup", "the password was changed inside Prowlarr")
        End If
    End Function

    Private Sub OpenProwlarr()
        If Not _server.IsInstalled Then Return
        Ui.OpenShell(If(_set.SrvPass = "" OrElse _loginStale, _server.LocalUrl, SignIn.Prepare(_server.LocalUrl, _set.SrvUser, _set.SrvPass)))
    End Sub

    Private _noIndexers As Boolean

    ''' <summary>Only while there are no indexers: the line in the side menu opens the guide. Afterwards the count is read again.</summary>
    Private Async Sub GuideClick(o As Object, e As EventArgs)
        If Not _noIndexers Then Return
        Using f As New GuideForm(AddressOf OpenProwlarr)
            f.ShowDialog(Me)
        End Using
        If Not _closing Then Await ConnectAsync(True)
    End Sub
End Class
