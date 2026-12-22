''' <summary>Choose the way out: normal connection, one network card, or WireGuard inside the app.</summary>
Public Class NetworkForm
    Inherits Form

    Private ReadOnly _set As Settings
    Private ReadOnly _apply As Func(Of Task)
    Private _wg As String
    Private _busy As Boolean
    Private _cards As List(Of (Name As String, Text As String))
    Private ReadOnly rDirect, rCard, rWg As RadioButton
    Private ReadOnly cCards As ComboBox = Ui.Combo(470)
    Private ReadOnly lWg As Label = Ui.Lbl("", Ui.Dim2), lMsg As Label = Ui.Lbl("", Ui.Dim2)
    Private ReadOnly bLoad, bPaste, bApply, bRefresh As Button

    Public Sub New(s As Settings, apply As Func(Of Task))
        _set = s : _apply = apply : _wg = s.WireGuard
        Ui.Dress(Me)
        Text = L("Network", "Δίκτυο")
        FormBorderStyle = FormBorderStyle.FixedDialog : MaximizeBox = False : MinimizeBox = False : StartPosition = FormStartPosition.CenterParent
        AutoSize = True : AutoSizeMode = AutoSizeMode.GrowAndShrink : AllowDrop = True
        rDirect = Radio(L("Normal connection", "Κανονική σύνδεση"), s.Net = NetMode.Direct)
        rCard = Radio(L("Only through this network interface", "Μόνο από αυτή τη διεπαφή δικτύου"), s.Net = NetMode.NetworkCard)
        rWg = Radio(L("Only through WireGuard, inside CineScout", "Μόνο μέσω WireGuard, μέσα στο CineScout"), s.Net = NetMode.WireGuard)
        bRefresh = Ui.Btn(L("Refresh", "Ανανέωση"), Sub() FillCards())
        bLoad = Ui.Btn(L("Load .conf file…", "Φόρτωση αρχείου .conf…"), AddressOf LoadClick)
        bPaste = Ui.Btn(L("Paste", "Επικόλληση"), Sub() TakeWg(Clipboard.GetText()))
        bApply = Ui.Btn(L("Apply and test", "Εφαρμογή και δοκιμή"), AddressOf ApplyClick, True)
        cCards.AccessibleName = rCard.Text
        Dim info = Ui.Lbl(L("Covers watching, the catalogue, subtitles and the searches of the portable Prowlarr, together with their name lookups (DNS). If the chosen way is down, nothing goes out." & vbCrLf & "It does not cover your download client (e.g. qBittorrent), your browser, or a Prowlarr on another computer.",
                            "Καλύπτει την προβολή, τον κατάλογο, τους υπότιτλους και τις αναζητήσεις του portable Prowlarr, μαζί με τα ερωτήματα DNS. Αν η επιλογή σου είναι εκτός, δεν βγαίνει τίποτα." & vbCrLf & "Δεν καλύπτει το πρόγραμμα λήψης σου (π.χ. qBittorrent), τον browser, ούτε Prowlarr σε άλλον υπολογιστή."), Ui.Dim2)
        For Each x In {info, lWg, lMsg}
            x.MaximumSize = New Size(600, 0)
        Next
        Dim pCard = Ui.Flow(cCards, bRefresh), pWg = Ui.Flow(bLoad, bPaste)
        pCard.Padding = New Padding(22, 0, 0, 0) : pWg.Padding = New Padding(22, 0, 0, 0) : lWg.Margin = New Padding(24, 0, 0, 6)
        Dim t = Ui.Stack(info, rDirect, rCard, pCard, rWg, pWg, lWg, Ui.Flow(bApply, Ui.Btn(L("Close", "Κλείσιμο"), Sub() Close())), lMsg)
        t.Padding = New Padding(18, 14, 18, 12)
        Controls.Add(t)
        AddHandler cCards.DropDown, Sub() rCard.Checked = True
        AddHandler DragEnter, Sub(o, e) If e.Data.GetDataPresent(DataFormats.FileDrop) Then e.Effect = DragDropEffects.Copy
        AddHandler DragDrop, Sub(o, e) ReadFile(CType(e.Data.GetData(DataFormats.FileDrop), String())(0))
        FillCards() : ShowWg()
    End Sub

    Private Shared Function Radio(text As String, on_ As Boolean) As RadioButton
        Return New RadioButton With {.Text = text, .Checked = on_, .AutoSize = True, .Margin = New Padding(0, 8, 0, 4)}
    End Function

    Private Sub FillCards()
        _cards = NetEngine.Cards()
        ' A VPN that is off now must stay chosen, not jump silently to another card.
        If _set.NetCard <> "" AndAlso Not _cards.Any(Function(c) c.Name = _set.NetCard) Then _cards.Insert(0, (_set.NetCard, _set.NetCard & L(" · not connected", " · εκτός σύνδεσης")))
        cCards.Items.Clear()
        cCards.Items.AddRange(_cards.Select(Function(c) CObj(c.Text)).ToArray())
        cCards.SelectedIndex = If(_cards.Count = 0, -1, Math.Max(0, _cards.FindIndex(Function(c) c.Name = _set.NetCard)))
    End Sub

    Private Sub ShowWg()
        Dim m = System.Text.RegularExpressions.Regex.Match(_wg, "^\s*Endpoint\s*=\s*(\S+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase Or System.Text.RegularExpressions.RegexOptions.Multiline)
        lWg.Text = If(_wg = "", L("No configuration yet.", "Δεν έχει φορτωθεί ρύθμιση."), L("Loaded. Server: ", "Φορτώθηκε. Διακομιστής: ") & If(m.Success, m.Groups(1).Value, "?"))
        lWg.ForeColor = If(_wg = "", Ui.Dim2, Ui.Good)
    End Sub

    Private Sub LoadClick(o As Object, e As EventArgs)
        Using d As New OpenFileDialog With {.Filter = "WireGuard|*.conf|*.*|*.*"}
            If d.ShowDialog(Me) = DialogResult.OK Then ReadFile(d.FileName)
        End Using
    End Sub

    Private Sub ReadFile(f As String)
        Try
            If New FileInfo(f).Length < 100000 Then TakeWg(File.ReadAllText(f)) Else Say(L("This is not a WireGuard configuration.", "Αυτό δεν είναι ρύθμιση WireGuard."), Ui.Bad)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Say(ex.Message, Ui.Bad)
        End Try
    End Sub

    Private Sub TakeWg(t As String)
        If t.Contains("[Interface]", StringComparison.OrdinalIgnoreCase) AndAlso t.Contains("[Peer]", StringComparison.OrdinalIgnoreCase) Then
            _wg = t.Trim() : rWg.Checked = True : ShowWg() : Say("", Ui.Dim2)
        Else
            Say(L("This is not a WireGuard configuration.", "Αυτό δεν είναι ρύθμιση WireGuard."), Ui.Bad)
        End If
    End Sub

    Private Sub Say(t As String, c As Color)
        lMsg.Text = t : lMsg.ForeColor = c
    End Sub

    Private Async Sub ApplyClick(o As Object, e As EventArgs)
        If _busy Then Return
        If rWg.Checked AndAlso _wg = "" Then Say(L("Load a WireGuard configuration first.", "Φόρτωσε πρώτα μια ρύθμιση WireGuard."), Ui.Bad) : Return
        If rCard.Checked AndAlso cCards.SelectedIndex < 0 Then Say(L("Choose an interface first.", "Διάλεξε πρώτα διεπαφή."), Ui.Bad) : Return
        _busy = True : bApply.Enabled = False
        Say(L("Connecting…", "Σύνδεση…"), Ui.Dim2)
        _set.Net = If(rWg.Checked, NetMode.WireGuard, If(rCard.Checked, NetMode.NetworkCard, NetMode.Direct))
        If cCards.SelectedIndex >= 0 Then _set.NetCard = _cards(cCards.SelectedIndex).Name
        _set.WireGuard = _wg
        Try
            Await _apply()
            Say(L("Works. The world sees: ", "Δουλεύει. Ο κόσμος βλέπει: ") & Await NetEngine.CheckAsync(), Ui.Good)
        Catch ex As Exception
            Say(If(TypeOf ex Is NetException AndAlso CType(ex, NetException).Code <> "start" AndAlso CType(ex, NetException).Code.Length < 12, Ui.Explain(ex), L("No answer from the internet this way: ", "Καμία απάντηση από το internet από εδώ: ") & ex.Message) &
                If(_set.Net = NetMode.Direct, "", vbCrLf & L("The choice stays on, so nothing goes out until it works.", "Η επιλογή μένει ενεργή, οπότε δεν βγαίνει τίποτα μέχρι να δουλέψει.")), Ui.Bad)
        End Try
        _busy = False : bApply.Enabled = True
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If _busy Then e.Cancel = True
        MyBase.OnFormClosing(e)
    End Sub

    Friend Sub Demo()
        cCards.Items.Clear()
        cCards.Items.AddRange(New Object() {"Wi-Fi · 192.168.1.10 · Intel Wi-Fi 6E", "MyVPN · 10.8.0.2 · WireGuard Tunnel"}) : cCards.SelectedIndex = 1
        rWg.Checked = True
        lWg.Text = L("Loaded. Server: ", "Φορτώθηκε. Διακομιστής: ") & "vpn.example.com:51820" : lWg.ForeColor = Ui.Good
        Say(L("Works. The world sees: ", "Δουλεύει. Ο κόσμος βλέπει: ") & "203.0.113.7 (NL)", Ui.Good)
    End Sub
End Class
