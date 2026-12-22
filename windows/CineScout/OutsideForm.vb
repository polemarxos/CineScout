''' <summary>Using Prowlarr when the phone is not at home: what the address is, and how to get one.</summary>
Public Class OutsideForm
    Inherits Form

    Private ReadOnly _set As Settings
    Private ReadOnly tOut As TextBox = Ui.Txt(420), lMsg As Label = Ui.Lbl("", Ui.Dim2), lNow As Label = Ui.Lbl("", Ui.Dim2)
    Private ReadOnly bTest As Button

    Public Shared ReadOnly Property GuideUrl As String
        Get
            Return "https://github.com/" & Updater.Repo & "/blob/main/docs/" & If(Ui.Greek, "remote-el.md", "remote.md")
        End Get
    End Property

    Public Sub New(s As Settings, srv As PortableServer, phone As Action(Of Form))
        _set = s
        Ui.Dress(Me)
        Text = L("Use from outside the home", "Χρήση εκτός σπιτιού")
        FormBorderStyle = FormBorderStyle.FixedDialog : MaximizeBox = False : MinimizeBox = False : StartPosition = FormStartPosition.CenterParent
        tOut.Text = s.Outside : tOut.PlaceholderText = L("100.101.102.103  or  https://name.example.com", "100.101.102.103  ή  https://onoma.example.com")
        tOut.AccessibleName = L("Address from outside", "Διεύθυνση από έξω")
        bTest = Ui.Btn(L("Save and test", "Αποθήκευση και δοκιμή"), Async Sub()
                                                                          _set.Outside = tOut.Text.Trim()
                                                                          bTest.Enabled = False
                                                                          lMsg.ForeColor = Ui.Dim2 : lMsg.Text = L("Testing…", "Δοκιμή…")
                                                                          Dim r = Await TestAsync(srv)
                                                                          If IsDisposed Then Return
                                                                          bTest.Enabled = True : lMsg.ForeColor = r.Color : lMsg.Text = r.Text
                                                                      End Sub, True)
        Dim easy = Ui.Lbl(L("Easiest, and nothing is open to the internet: Tailscale. Install it on this computer and on the phone, with the same account. CineScout then sees the address by itself and this box can stay empty.",
                            "Το πιο εύκολο, και τίποτα δεν μένει ανοιχτό στο internet: Tailscale. Το εγκαθιστάς σε αυτόν τον υπολογιστή και στο κινητό, με τον ίδιο λογαριασμό. Το CineScout βλέπει μόνο του τη διεύθυνση και το πεδίο μπορεί να μείνει κενό.")),
            own = Ui.Lbl(L("With your own address on the internet: a name that follows your home's IP, two open ports on the router and HTTPS. The guide has every step.",
                           "Με δική σου διεύθυνση στο internet: ένα όνομα που ακολουθεί την IP του σπιτιού, δύο ανοιχτές θύρες στο ρούτερ και HTTPS. Ο οδηγός έχει κάθε βήμα.")),
            after = Ui.Lbl(L("Then connect the phone once more, so that it learns the address. At home it keeps using the home address, and outside it changes over by itself.",
                             "Μετά σύνδεσε ξανά το κινητό μία φορά, για να μάθει τη διεύθυνση. Στο σπίτι χρησιμοποιεί τη διεύθυνση του σπιτιού και έξω αλλάζει μόνο του."))
        For Each x In {easy, own, after, lMsg, lNow}
            x.MaximumSize = New Size(600, 0)
        Next
        Dim t = Ui.Stack(easy, own, Ui.Flow(Ui.Btn(L("Open the step by step guide", "Άνοιγμα αναλυτικού οδηγού"), Sub() Ui.OpenShell(GuideUrl))), lNow,
            Ui.Lbl(L("Address from outside", "Διεύθυνση από έξω"), size:=12, bold:=True), tOut, after,
            Ui.Flow(bTest, Ui.Btn(L("Connect Android…", "Σύνδεση Android…"), Sub()
                                                                                _set.Outside = tOut.Text.Trim()
                                                                                phone(Me)
                                                                            End Sub), Ui.Btn(L("Close", "Κλείσιμο"), Sub() Close())), lMsg)
        t.Padding = New Padding(18, 14, 18, 10)
        Controls.Add(t)
        Ui.Fit(Me, t)
        ShowNow(Home.Address(), Home.Tailscale(), "")
    End Sub

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        If _demo Then Return
        ' With a VPN chosen for the app this would be the address of the VPN, which is no use here.
        Dim ip = ""
        If NetEngine.Mode = NetMode.Direct Then
            Try
                ip = (Await NetEngine.CheckAsync()).Split(" "c)(0)
            Catch ex As Exception When TypeOf ex Is NetException OrElse TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException
            End Try
        End If
        If Not IsDisposed Then ShowNow(Home.Address(), Home.Tailscale(), ip)
    End Sub

    Private Sub ShowNow(local As String, tail As String, world As String)
        lNow.Text = L("Home: ", "Σπίτι: ") & If(local = "", "–", local) & "    Tailscale: " & If(tail = "", L("not found", "δεν βρέθηκε"), tail) & If(world = "", "", "    Internet: " & world)
        lNow.ForeColor = If(tail <> "" OrElse _set.Outside <> "", Ui.Good, Ui.Tan)
    End Sub

    ''' <summary>The address that counts: the typed one, or that of Tailscale.</summary>
    Public Shared Function Current(s As Settings, srv As PortableServer, sync As Integer) As (Server As String, Sync As String, Safe As Boolean)
        Return Home.Outside(If(s.Outside.Trim() <> "", s.Outside, Home.Tailscale()), srv.Port, New Uri(srv.LocalUrl).AbsolutePath.TrimEnd("/"c), sync)
    End Function

    Private Async Function TestAsync(srv As PortableServer) As Task(Of (Text As String, Color As Color))
        Dim o = Current(_set, srv, _set.SyncPort)
        If o.Server = "" Then Return If(_set.Outside.Trim() = "", (L("There is no address yet.", "Δεν υπάρχει διεύθυνση ακόμα."), Ui.Tan), (L("This is not an address.", "Αυτό δεν είναι διεύθυνση."), Ui.Bad))
        ' "The world sees" in Network shows the address of the VPN, and that is easily taken for the one of the home.
        Dim ip As Net.IPAddress = Nothing
        If Net.IPAddress.TryParse(New Uri(o.Server).Host.Trim("["c, "]"c), ip) AndAlso Not NetEngine.IsHome(ip.ToString()) Then
            Return (If(NetEngine.Mode = NetMode.Direct, "", L("If this is the address that Network shows, it belongs to your VPN and does not lead to this computer. ", "Αν αυτή είναι η διεύθυνση που δείχνει το «Δίκτυο», ανήκει στο VPN σου και δεν οδηγεί σε αυτόν τον υπολογιστή. ")) &
                L("A plain internet address also can't have HTTPS here. Use Tailscale and leave the box empty, or a name such as https://name.duckdns.org.", "Επίσης, μια σκέτη διεύθυνση internet δεν μπορεί να έχει HTTPS εδώ. Χρησιμοποίησε Tailscale και άφησε το πεδίο κενό, ή ένα όνομα όπως https://onoma.duckdns.org."), Ui.Bad)
        End If
        If Not o.Safe Then Return (L("Saved, but this address has no HTTPS: whoever stands in between can read the key of your Prowlarr. Use https:// or Tailscale.", "Αποθηκεύτηκε, αλλά η διεύθυνση δεν έχει HTTPS: όποιος βρίσκεται ενδιάμεσα μπορεί να διαβάσει το κλειδί του Prowlarr. Χρησιμοποίησε https:// ή Tailscale."), Ui.Bad)
        Try
            Using c As New ProwlarrClient(o.Server, srv.ApiKey), cts As New CancellationTokenSource(15000)
                Return (L("Works: ", "Δουλεύει: ") & o.Server & " · Prowlarr " & Await c.VersionAsync(cts.Token), Ui.Good)
            End Using
        Catch ex As Exception
            Return (L("Saved, but there was no answer from here. Some routers don't let a computer at home reach its own outside address, so try from the phone with Wi-Fi off. ", "Αποθηκεύτηκε, αλλά δεν απάντησε από εδώ. Μερικά ρούτερ δεν αφήνουν έναν υπολογιστή του σπιτιού να φτάσει στη δική του εξωτερική διεύθυνση, οπότε δοκίμασε από το κινητό με κλειστό Wi-Fi. ") & Ui.Explain(ex), Ui.Tan)
        End Try
    End Function

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        MyBase.OnFormClosed(e)
        _set.Outside = tOut.Text.Trim()
    End Sub

    Private _demo As Boolean
    Friend Sub Demo()
        _demo = True
        ShowNow("192.168.1.10", "100.101.102.103", "203.0.113.7")
        lMsg.ForeColor = Ui.Good : lMsg.Text = L("Works: ", "Δουλεύει: ") & "http://100.101.102.103:9696 · Prowlarr 2.3.0"
    End Sub
End Class
