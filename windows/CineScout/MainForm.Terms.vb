''' <summary>Shown once, before the app is used: what CineScout is for, and who answers for its use. The start goes on behind it.</summary>
Partial Public Class MainForm
    Private _terms As TermsPage
    Private ReadOnly _agreed As New TaskCompletionSource()

    Private Sub ShowTerms()
        If _set.TermsSeen OrElse _terms IsNot Nothing Then Return
        If _whole Is Nothing Then _whole = Controls(0) ' before anything lies over it
        _terms = New TermsPage(Sub()
                                   Dim t = _terms
                                   _terms = Nothing : _set.TermsSeen = True : SaveNow()
                                   DebugLog.Write("app", "terms of use: agreed")
                                   _whole.Enabled = _load Is Nothing
                                   Controls.Remove(t) : BeginInvoke(Sub() t.Dispose())
                                   If _load Is Nothing AndAlso _page = 0 Then grid.Focus()
                                   _agreed.TrySetResult()
                               End Sub, Sub() Quit())
        Controls.Add(_terms) : _terms.BringToFront()
        _whole.Enabled = False ' nothing behind it takes a key
        _terms.Start()
    End Sub

    ''' <summary>One question at a time: the firewall comes after the terms.</summary>
    Private Async Function OfferFirewallAsync() As Task
        If _terms IsNot Nothing AndAlso Not _set.FirewallAsked Then Await _agreed.Task
        If Not _closing Then Await Firewall.OfferAsync(Me, _set)
    End Function

    Friend Sub DemoMarks(i As TitleInfo)
        _infos(SeriesKey(Current)) = i : FillResults() : NoteFakes()
    End Sub

    Friend Sub DemoTerms()
        ShowTerms()
    End Sub
End Class

Public Class TermsPage
    Inherits Panel
    Private ReadOnly _all As TableLayoutPanel, _text As Label, bYes As Button

    Public Shared Function Text1() As String
        Return L("CineScout is meant for lawful use only. It does not host, provide or check any content. The user chooses the sources, and is alone responsible for what he or she searches for, watches or downloads, and for obeying the laws of his or her country. The program comes as it is, without any warranty.",
                 "Το CineScout προορίζεται μόνο για νόμιμη χρήση. Δεν φιλοξενεί, δεν παρέχει και δεν ελέγχει περιεχόμενο. Ο χρήστης επιλέγει τις πηγές του και είναι ο μόνος υπεύθυνος για ό,τι αναζητά, βλέπει ή κατεβάζει, και για την τήρηση των νόμων της χώρας του. Το πρόγραμμα δίνεται όπως είναι, χωρίς καμία εγγύηση.")
    End Function

    Public Sub New(yes As Action, no As Action)
        Dock = DockStyle.Fill : BackColor = Ui.Back : AutoScroll = True
        Dim head = Ui.Lbl(L("Lawful use and responsibility", "Νόμιμη χρήση και ευθύνη"), size:=17, bold:=True) : head.Margin = New Padding(0, 0, 0, 12)
        _text = Ui.Lbl(Text1(), size:=11.5F) : _text.Margin = New Padding(0, 0, 0, 20)
        bYes = Ui.Btn(L("I agree", "Συμφωνώ"), Sub() yes(), True)
        _all = Ui.Stack(head, _text, Ui.Flow(bYes, Ui.Btn(L("Close CineScout", "Κλείσιμο του CineScout"), Sub() no())))
        _all.Dock = DockStyle.None
        Controls.Add(_all)
    End Sub

    Public Sub Start()
        bYes.Select()
    End Sub

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        If _all IsNot Nothing Then
            Dim w = Math.Max(Look.Px(Me, 240), Math.Min(Look.Px(Me, 620), ClientSize.Width - Look.Px(Me, 60)))
            _text.MaximumSize = New Size(w, 0)
            Dim s = _all.GetPreferredSize(New Size(w, 0))
            _all.Bounds = New Rectangle(Math.Max(0, (ClientSize.Width - w) \ 2) + AutoScrollPosition.X, Math.Max(Look.Px(Me, 16), (ClientSize.Height - s.Height) \ 2) + AutoScrollPosition.Y, w, s.Height)
        End If
        MyBase.OnLayout(e)
    End Sub
End Class
