''' <summary>This computer for the other devices of the home: found by itself, connected with one press, and the debug log.</summary>
Partial Public Class MainForm
    Private _beacon As HomeBeacon
    Private _address As String = ""

    ' Prowlarr of this folder, open to the home.
    Private Function ServesHome() As Boolean
        Return _set.LanOn AndAlso _set.UsePortable AndAlso _server.IsInstalled
    End Function

    Private Sub HideSecrets()
        For Each s In {_set.ApiKey, _set.SyncKey, _set.SrvPass, _set.TmdbKey, _set.SubdlKey, _set.NetToken, If(_server.IsInstalled, _server.ApiKey, "")}
            DebugLog.Hide(s)
        Next
        For Each m As System.Text.RegularExpressions.Match In System.Text.RegularExpressions.Regex.Matches(_set.WireGuard & vbLf & _set.SrvWireGuard, "(?im)^\s*(?:PrivateKey|PresharedKey|PublicKey)\s*=\s*(\S+)")
            DebugLog.Hide(m.Groups(1).Value)
        Next
    End Sub

    ''' <summary>Starts or ends what the phone talks to.</summary>
    Private Sub StartSync()
        If _demo OrElse _closing Then Return
        HideSecrets()
        If Not _set.SyncOn AndAlso Not ServesHome() Then
            _sync?.Dispose() : _sync = Nothing : _beacon?.Dispose() : _beacon = Nothing
            Return
        End If
        If _set.SyncKey = "" Then _set.SyncKey = SyncCrypt.NewKey() : DebugLog.Hide(_set.SyncKey) : SaveNow()
        If _sync Is Nothing Then
            Try
                LoadTable()
                _sync = New SyncServer(_set.SyncKey, If(_set.SyncPort > 0, _set.SyncPort, 9797), AddressOf MergeAsync) With {.Find = AddressOf Here, .Pair = AddressOf AskPhoneAsync, .CodeText = AddressOf PairText}
                If _set.SyncPort <> _sync.Port Then _set.SyncPort = _sync.Port : SaveNow()
                DebugLog.Write("home", "answers phones on port " & _sync.Port)
            Catch ex As IOException
                DebugLog.Write("home", "no port for phones: " & ex.Message)
                Say(L("The connection for phones did not start: ", "Η σύνδεση για κινητά δεν ξεκίνησε: ") & ex.Message, True)
            End Try
        End If
        If _beacon Is Nothing Then
            Try
                _beacon = New HomeBeacon(AddressOf Here)
            Catch ex As Net.Sockets.SocketException
                DebugLog.Write("home", "the search port is taken: " & ex.Message)
            End Try
        End If
        ShowAddress()
    End Sub

    ' Called on other threads.
    Private Function Here(nonce As String) As String
        Return Home.Answer(nonce, _set.SyncKey, Environment.MachineName, If(ServesHome(), _server.Port, 0), If(_sync Is Nothing, 0, _sync.Port))
    End Function

    ''' <summary>Notes a new address from the router. Phones find it by themselves.</summary>
    Private _blocks As String = ""
    Private _blocksLook As Date

    ''' <summary>Once a minute: does a rule of the firewall keep the devices of the home out? It is said once, when it begins.</summary>
    Private Async Function NoteBlocksAsync() As Task
        If _demo OrElse _sync Is Nothing OrElse Date.Now < _blocksLook Then Return
        _blocksLook = Date.Now.AddMinutes(1)
        Dim l1 = Await Task.Run(AddressOf Firewall.Blocks), t = String.Join(", ", l1)
        If _closing OrElse t = _blocks Then Return
        _blocks = t
        DebugLog.Write("firewall", If(t = "", "nothing blocks the devices of the home any more", "the devices of the home are blocked by: " & t))
        If t <> "" Then Say(Firewall.BlockText(l1), True)
    End Function

    Private Sub ShowAddress()
        Dim a = Home.Address()
        If a = _address Then Return
        DebugLog.Write("home", "address of this computer: " & If(a = "", "none", a))
        _address = a
    End Sub

    ''' <summary>What the phone needs, for the QR code or for a phone that was allowed on the screen.</summary>
    Private Function PairText(ip As String) As String
        Dim url = "", key = ""
        If ServesHome() Then
            url = _server.LanUrl(ip) : key = _server.ApiKey
        ElseIf Not _set.UsePortable AndAlso _set.Url <> "" AndAlso Not New Uri(_set.Url).IsLoopback Then
            url = _set.Url : key = _set.ApiKey
        End If
        Dim port = If(_sync Is Nothing, 0, _sync.Port), o = If(ServesHome(), OutsideForm.Current(_set, _server, port), ("", "", True))
        Return Pairing.Create(url, key, If(port = 0, "", ip & ":" & port), _set.SyncKey, o.Item1, o.Item2, _set.TmdbKey.Trim(), _set.SubdlKey.Trim())
    End Function

    ''' <summary>A phone found this computer and wants to connect. Nothing is given to it before "Allow".</summary>
    Private Function AskPhoneAsync(phone As String, code As String, ip As String) As Task(Of String)
        Dim done As New TaskCompletionSource(Of String)(TaskCreationOptions.RunContinuationsAsynchronously)
        If Alone Then DebugLog.Write("home", "a phone asks to connect, but nobody is signed in; open CineScout on this computer first")
        If _closing OrElse Alone OrElse Not IsHandleCreated Then Return Task.FromResult("")
        DebugLog.Write("home", "a phone asks to connect, at " & ip)
        BeginInvoke(Sub()
                        Try
                            If Visible AndAlso WindowState = FormWindowState.Minimized Then WindowState = FormWindowState.Normal
                            If Visible Then Ui.BringUp(Handle)
                            Dim yes As New TaskDialogButton(L("Allow", "Επιτρέπεται")), no As New TaskDialogButton(L("No", "Όχι"))
                            Dim page As New TaskDialogPage With {.Caption = "CineScout", .Heading = code.Insert(3, " "), .DefaultButton = no,
                                .Text = L($"The phone ""{phone}"" wants to connect. Allow it only if it shows the same number." & vbCrLf & vbCrLf & "It will be able to search with your Prowlarr and to share your list and what you watched.",
                                          $"Το κινητό «{phone}» θέλει να συνδεθεί. Επίτρεψέ το μόνο αν δείχνει τον ίδιο αριθμό." & vbCrLf & vbCrLf & "Θα μπορεί να ψάχνει με το Prowlarr σου και να μοιράζεται τη λίστα και όσα είδες.")}
                            page.Buttons.Add(yes) : page.Buttons.Add(no)
                            Dim late As New System.Windows.Forms.Timer With {.Interval = 90000}
                            AddHandler late.Tick, Sub() page.BoundDialog?.Close()
                            late.Start()
                            Dim owner = If(ActiveForm, Application.OpenForms.Cast(Of Form)().LastOrDefault(Function(f) f.Visible))
                            Dim ok = If(owner IsNot Nothing, TaskDialog.ShowDialog(owner, page), TaskDialog.ShowDialog(page)) Is yes
                            late.Dispose()
                            DebugLog.Write("home", "phone allowed: " & ok)
                            If ok Then
                                _set.SyncOn = True : SaveNow()
                                Say(L("Connected: ", "Συνδέθηκε: ") & phone)
                            End If
                            done.TrySetResult(If(ok, PairText(ip), ""))
                        Catch ex As Exception
                            done.TrySetException(ex)
                        End Try
                    End Sub)
        Return done.Task
    End Function

    ' ---- debug log

    Private ReadOnly _noted As New Dictionary(Of String, String)

    Private ReadOnly _seenNoted As New HashSet(Of String)

    Private Sub NoteDownloads()
        For Each d In _down.Items
            If d.Seen <> "" AndAlso _seenNoted.Add(d.Id & d.Seen & d.SeenElse) Then DebugLog.Write("download", $"{d.Id}: {d.SeenBy} others see this computer as {d.Seen}{If(d.SeenElse = "", "", ", some as " & d.SeenElse)}")
            Dim t = d.State.ToString() & If(d.State = DownloadState.Failed, " " & d.ErrorCode & " " & d.ErrorText, If(d.State = DownloadState.Done, $" with {d.Subtitles.Count} subtitles, tries {d.SubtitleTries}", "")), old = ""
            If _noted.TryGetValue(d.Id, old) AndAlso old = t Then Continue For
            _noted(d.Id) = t
            DebugLog.Write("download", $"{d.Id} {d.Name}: {t}, {TextTools.FormatSize(d.Have)} of {TextTools.FormatSize(d.Size)}")
        Next
    End Sub

    Private Async Function AboutAsync() As Task(Of String)
        Dim t As New System.Text.StringBuilder()
        t.AppendLine($"CineScout {Program.Current} · {Date.Now:yyyy-MM-dd HH:mm zzz}")
        t.AppendLine($"{System.Runtime.InteropServices.RuntimeInformation.OSDescription} · {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} · scale {DeviceDpi * 100 \ 96}% · screen {Screen.FromControl(Me).Bounds.Size}")
        t.AppendLine($"language {If(Ui.Greek, "el", "en")} · folder {AppContext.BaseDirectory}")
        t.AppendLine($"network {_set.Net} {_set.NetCard} · engine runs {NetEngine.Running} · {lNet.Text}")
        t.AppendLine($"prowlarr network {_set.SrvNet} {_set.SrvCard} · own {ServerNet.Own} runs {ServerNet.Running} · {ServerNetText()}")
        t.AppendLine($"server only {_set.ServerOnly} · with Windows {_set.WithWindows} · window {Visible} · from outside {If(_server.IsInstalled, OutsideForm.Current(_set, _server, _set.SyncPort).Server, "")}")
        t.AppendLine($"home address {Home.Address()} · open to the home {_set.LanOn} · sync {_set.SyncOn} port {_set.SyncPort} last {_set.LastSync} · search answer {_beacon IsNot Nothing}")
        t.AppendLine($"firewall rule {Await Firewall.IsOpenAsync()} · network is public {Await Firewall.IsPublicAsync()} · blocked by {String.Join(", ", Firewall.Blocks())}")
        t.AppendLine($"prowlarr portable {_set.UsePortable} installed {_server.IsInstalled} port {If(_server.IsInstalled, _server.Port, 0)} · {lConn.Text}")
        t.AppendLine($"list {_set.Items.Count} · watched {_set.Watched.Count} · continue {_set.Continues.Count} · downloads {_set.Downloads.Count}")
        t.AppendLine("cards:")
        For Each c In NetEngine.Cards()
            t.AppendLine("  " & c.Text)
        Next
        Return t.ToString()
    End Function

    ''' <summary>One zip with everything that helps to find a fault, without keys and passwords.</summary>
    Private Async Function SaveLogAsync(owner As Form) As Task
        Dim name As String
        Using d As New SaveFileDialog With {.Filter = "Zip|*.zip", .FileName = "CineScout-log-" & Date.Now.ToString("yyyy-MM-dd-HHmm") & ".zip", .InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), .Title = L("Save debug log", "Αποθήκευση αρχείου σφαλμάτων")}
            If d.ShowDialog(owner) <> DialogResult.OK Then Return
            name = d.FileName
        End Using
        Try
            HideSecrets()
            Dim about = Await AboutAsync(), more = _server.LogFiles().Append(Path.Combine(Settings.DataDir, "error.log")).ToArray()
            Await Task.Run(Sub() DebugLog.Save(name, about, more))
            MessageBox.Show(owner, L("Saved. Keys and passwords are blanked, but titles, searches and home addresses are in it, so send it only to someone you trust.", "Αποθηκεύτηκε. Κλειδιά και κωδικοί έχουν σβηστεί, αλλά περιέχει τίτλους, αναζητήσεις και διευθύνσεις του σπιτιού, οπότε στείλ' το μόνο σε όποιον εμπιστεύεσαι.") & vbCrLf & vbCrLf & name, "CineScout", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            MessageBox.Show(owner, ex.Message, "CineScout", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End Try
    End Function
End Class
