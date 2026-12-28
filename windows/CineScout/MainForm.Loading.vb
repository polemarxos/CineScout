Imports System.ComponentModel

''' <summary>The screen at the start: CineScout waits for its Prowlarr, connects, and only then loads the titles.</summary>
Partial Public Class MainForm
    Private _load As LoadingPage
    Private _whole As Control
    Private _shop As Task

    Private Sub ShowLoading(whole As Control)
        _whole = whole
        _load = New LoadingPage(Function() If(_setup >= 0, SetupText(), If(_shop IsNot Nothing, L("Loading titles…", "Φόρτωση τίτλων…"), If(_connecting, L("Starting Prowlarr…", "Ξεκινά το Prowlarr…"), L("Connecting to the network…", "Σύνδεση στο δίκτυο…")))),
                                Function() If(_setup >= 0 AndAlso _setup <= 100, _setup, -1), Sub() SkipLoading())
        Controls.Add(_load) : _load.BringToFront() : _terms?.BringToFront()
        whole.Enabled = False ' nothing behind it takes a key
        DebugLog.Write("app", "loading screen opens")
    End Sub

    ''' <summary>However the start went, the app itself comes out. What did not work is tried again by itself later.</summary>
    Private Sub HideLoading(why As String)
        If _load Is Nothing Then Return
        Dim l1 = _load
        _load = Nothing
        If IsDisposed Then Return
        DebugLog.Write("app", $"loading screen closes: {why}, after {l1.Seconds} s")
        _whole.Enabled = _terms Is Nothing
        Controls.Remove(l1) : l1.Dispose()
        If _page = 0 AndAlso _terms Is Nothing Then grid.Focus()
    End Sub

    Private Sub SkipLoading()
        HideLoading("skipped")
        If _shop Is Nothing AndAlso NetEngine.Running Then _shop = LoadCatalog(True)
    End Sub

    ''' <summary>First Prowlarr, whole and connected, then the titles.</summary>
    Private Async Function StartInOrderAsync() As Task
        Try
            Await StartNetAsync(True)
            If _closing Then Return
            Await StartServerNetAsync(True)
            If _closing Then Return
            If WantsServer() Then
                Await SetUpServerAsync()
                If _closing Then Return
                StartSync()
            End If
            Await ConnectAsync()
            If _closing Then Return
            If Not _set.ServerOnly Then
                If _shop Is Nothing Then _shop = LoadCatalog(True)
                If _load IsNot Nothing Then _load.Tell()
                Await Task.WhenAny(_shop, Task.Delay(8000)) ' a slow catalogue does not hold the app back
            End If
        Finally
            HideLoading(If(_client IsNot Nothing, "connected", "not connected"))
        End Try
        If _closing Then Return
        If _shop IsNot Nothing Then Await _shop
        If Not _closing Then Await LookForUpdate(False)
    End Function

    Friend Sub DemoLoading()
        _setup = 43 : ShowLoading(Controls(0)) : _load.Tell()
    End Sub
End Class

''' <summary>Icon, what happens now, a bar, and after a while a button to go in without waiting.</summary>
Public Class LoadingPage
    Inherits Control
    Private ReadOnly _text As Func(Of String), _percent As Func(Of Integer)
    Private ReadOnly _timer As New System.Windows.Forms.Timer With {.Interval = 60}
    Private ReadOnly _clock As Stopwatch = Stopwatch.StartNew()
    Private ReadOnly _big As New Font("Segoe UI", 22.0F, FontStyle.Bold), _small As New Font("Segoe UI", 11.0F)
    Private ReadOnly bSkip As Button
    Private _now As String = "", _at As Integer = -1, _step As Integer

    Public Sub New(text As Func(Of String), percent As Func(Of Integer), skip As Action)
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        _text = text : _percent = percent
        Dock = DockStyle.Fill : BackColor = Ui.Back : UseWaitCursor = False : AccessibleRole = AccessibleRole.ProgressBar
        bSkip = Ui.Btn(L("Open without waiting", "Άνοιγμα χωρίς αναμονή"), Sub() skip()) : bSkip.Visible = False
        Controls.Add(bSkip)
        AddHandler _timer.Tick, Sub() Tell()
        _timer.Start() : Tell()
    End Sub

    Public ReadOnly Property Seconds As Integer
        Get
            Return CInt(_clock.Elapsed.TotalSeconds)
        End Get
    End Property

    Public Sub Tell()
        If IsDisposed Then Return
        _now = _text() : _at = _percent() : _step += 1
        If AccessibleName <> _now Then AccessibleName = _now
        If Not bSkip.Visible AndAlso _clock.Elapsed.TotalSeconds > 10 Then bSkip.Visible = True : PerformLayout()
        Invalidate()
    End Sub

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        MyBase.OnLayout(e)
        If bSkip IsNot Nothing Then bSkip.Location = New Point((Width - bSkip.Width) \ 2, Height \ 2 + Look.Px(Me, 130))
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics, mid = Height \ 2, s = Look.Px(Me, 120), w = Look.Px(Me, 320), h = Look.Px(Me, 6)
        g.Clear(BackColor)
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic
        g.DrawImage(Ui.Picture(), New Rectangle((Width - s) \ 2, mid - Look.Px(Me, 170), s, s))
        Dim c = TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis
        TextRenderer.DrawText(g, "CineScout", _big, New Rectangle(0, mid - Look.Px(Me, 42), Width, Look.Px(Me, 44)), Ui.Fore, c)
        TextRenderer.DrawText(g, _now, _small, New Rectangle(20, mid + Look.Px(Me, 12), Width - 40, Look.Px(Me, 28)), Ui.Dim2, c)
        Dim r As New Rectangle((Width - w) \ 2, mid + Look.Px(Me, 58), w, h)
        Look.Fill(g, r, h \ 2, Ui.Field)
        If _at >= 0 Then
            If _at > 0 Then Look.Fill(g, New Rectangle(r.X, r.Y, Math.Max(h, w * _at \ 100), h), h \ 2, Ui.Teal)
        Else
            ' moves to and fro while nobody knows how long it takes
            Dim part = w \ 4, x = CInt((w - part) * (0.5 - 0.5 * Math.Cos(_step * 0.07)))
            Look.Fill(g, New Rectangle(r.X + x, r.Y, part, h), h \ 2, Ui.Teal)
        End If
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then _timer.Dispose()
        MyBase.Dispose(disposing)
    End Sub
End Class
