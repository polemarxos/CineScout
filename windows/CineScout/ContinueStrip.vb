''' <summary>"Continue watching": a row of cards over the posters. As many as fit, the newest first.</summary>
Public Class ContinueStrip
    Inherits Control

    Public Class Card
        Public Entry As ContinueEntry
        Public Title As String = ""
        Public Note As String = ""
        Public Part As Double
    End Class

    Private _cards As New List(Of Card)
    Private ReadOnly _pics As New Dictionary(Of String, Image)
    Private ReadOnly _asked As New HashSet(Of String)
    Private _hover As Integer = -1, _index As Integer
    Public Event Picked(e As ContinueEntry)
    Public Event Removed(e As ContinueEntry)

    Public Sub New()
        SetStyle(ControlStyles.Selectable Or ControlStyles.ResizeRedraw Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.OptimizedDoubleBuffer, True)
        TabStop = True : BackColor = Ui.Back : Dock = DockStyle.Fill : Margin = New Padding(0, 0, 0, 6)
        AccessibleRole = AccessibleRole.List : AccessibleName = L("Continue watching", "Συνέχισε να βλέπεις")
    End Sub

    Private Function Px(v As Integer) As Integer
        Return CInt(v * DeviceDpi / 96.0)
    End Function

    Public Sub Fill(cards As List(Of Card))
        _cards = cards : _index = 0
        Height = Px(112) : Visible = cards.Count > 0
        Invalidate()
    End Sub

    Private Function Shown() As Integer
        Return Math.Min(_cards.Count, Math.Max(1, ClientSize.Width \ Px(185)))
    End Function

    Private Function Cell(i As Integer) As Rectangle
        Dim n = Math.Max(1, ClientSize.Width \ Px(185)), w = ClientSize.Width \ n
        Return New Rectangle(i * w, Px(24), w - Px(8), Px(84))
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic
        TextRenderer.DrawText(g, AccessibleName, Font, New Point(-Px(2), 0), Ui.Dim2)
        For i = 0 To Shown() - 1
            Dim r = Cell(i), c = _cards(i), p As New Rectangle(r.X + Px(6), r.Y + Px(6), Px(48), Px(72))
            Using b As New SolidBrush(If(i = _hover, Ui.Field, Ui.Panel)), f As New SolidBrush(Ui.Field)
                g.FillRectangle(b, r) : g.FillRectangle(f, p)
            End Using
            Dim img As Image = Nothing, id = c.Entry.Item.ImdbId
            If id <> "" AndAlso _pics.TryGetValue(id, img) AndAlso img IsNot Nothing Then g.DrawImage(img, p) Else If id <> "" AndAlso _asked.Add(id) Then Fetch(id)
            Dim x = p.Right + Px(8), w = r.Right - x - Px(6)
            TextRenderer.DrawText(g, c.Title, Font, New Rectangle(x, r.Y + Px(8), w, Px(38)), Ui.Fore, TextFormatFlags.WordBreak Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix Or TextFormatFlags.TextBoxControl)
            TextRenderer.DrawText(g, c.Note, Font, New Rectangle(x, r.Y + Px(47), w, Px(20)), Ui.Tan, TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
            If c.Part > 0 Then
                Using b As New SolidBrush(Ui.Line), f As New SolidBrush(Ui.Teal)
                    g.FillRectangle(b, x + Px(2), r.Y + Px(72), w - Px(4), Px(4)) : g.FillRectangle(f, x + Px(2), r.Y + Px(72), CInt((w - Px(4)) * Math.Min(1, c.Part)), Px(4))
                End Using
            End If
            If Focused AndAlso i = _index Then ControlPaint.DrawFocusRectangle(g, r, Ui.Fore, Ui.Panel)
        Next
    End Sub

    Private Async Sub Fetch(id As String)
        If Offline Then Return
        Try
            Using cts As New CancellationTokenSource(20000)
                Dim data = Await Catalog.PosterAsync(Catalog.PosterUrl(id), cts.Token)
                Dim img = Await Task.Run(Function() PosterGrid.ToImage(data))
                If IsDisposed Then img?.Dispose() : Return
                _pics(id) = img : Invalidate()
            End Using
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException
            _asked.Remove(id)
        End Try
    End Sub

    <System.ComponentModel.Browsable(False), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)>
    Public Property Offline As Boolean

    Private Function HitTest(p As Point) As Integer
        For i = 0 To Shown() - 1
            If Cell(i).Contains(p) Then Return i
        Next
        Return -1
    End Function

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim h = HitTest(e.Location)
        If h <> _hover Then _hover = h : Cursor = If(h >= 0, Cursors.Hand, Cursors.Default) : Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        _hover = -1 : Invalidate()
    End Sub

    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        MyBase.OnMouseUp(e)
        Dim i = HitTest(e.Location)
        If i < 0 Then Return
        Dim c = _cards(i).Entry
        If e.Button = MouseButtons.Left Then RaiseEvent Picked(c)
        If e.Button <> MouseButtons.Right Then Return
        Dim m As New ContextMenuStrip()
        m.Items.Add(L("Remove from this row", "Αφαίρεση από αυτή τη σειρά"), Nothing, Sub() RaiseEvent Removed(c))
        m.Show(Me, e.Location)
    End Sub

    Protected Overrides Function IsInputKey(k As Keys) As Boolean
        Return k = Keys.Left OrElse k = Keys.Right OrElse MyBase.IsInputKey(k)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If _cards.Count = 0 Then Return
        If e.KeyCode = Keys.Left Then _index = Math.Max(0, _index - 1) : Invalidate()
        If e.KeyCode = Keys.Right Then _index = Math.Min(Shown() - 1, _index + 1) : Invalidate()
        If e.KeyCode = Keys.Enter OrElse e.KeyCode = Keys.Space Then RaiseEvent Picked(_cards(_index).Entry)
        If e.KeyCode = Keys.Delete Then RaiseEvent Removed(_cards(_index).Entry)
    End Sub

    Protected Overrides Sub OnGotFocus(e As EventArgs)
        MyBase.OnGotFocus(e) : Invalidate()
    End Sub

    Protected Overrides Sub OnLostFocus(e As EventArgs)
        MyBase.OnLostFocus(e) : Invalidate()
    End Sub
End Class
