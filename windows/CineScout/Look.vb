Imports System.ComponentModel
Imports System.Drawing.Drawing2D
Imports System.Drawing.Text
Imports SkiaSharp

''' <summary>Shapes and controls that give all windows the same look.</summary>
Public Module Look
    ''' <summary>The symbol font of Windows, "" where it is missing; then only the words show.</summary>
    Public ReadOnly Symbols As String = Find()

    Private Function Find() As String
        Using f As New InstalledFontCollection()
            Dim have = f.Families.Select(Function(x) x.Name).ToHashSet()
            Return If({"Segoe Fluent Icons", "Segoe MDL2 Assets"}.FirstOrDefault(AddressOf have.Contains), "")
        End Using
    End Function

    Public Function Px(c As Control, v As Integer) As Integer
        Return CInt(v * c.DeviceDpi / 96.0)
    End Function

    Public Function Round(r As Rectangle, radius As Integer) As GraphicsPath
        Dim p As New GraphicsPath(), d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)))
        p.AddArc(r.X, r.Y, d, d, 180, 90) : p.AddArc(r.Right - d, r.Y, d, d, 270, 90)
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90) : p.AddArc(r.X, r.Bottom - d, d, d, 90, 90)
        p.CloseFigure()
        Return p
    End Function

    Public Sub Fill(g As Graphics, r As Rectangle, radius As Integer, c As Color)
        If r.Width <= 0 OrElse r.Height <= 0 Then Return
        Dim old = g.SmoothingMode
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using p = Round(r, radius), b As New SolidBrush(c)
            g.FillPath(b, p)
        End Using
        g.SmoothingMode = old
    End Sub

    Public Sub Outline(g As Graphics, r As Rectangle, radius As Integer, c As Color, Optional width As Single = 1)
        Dim old = g.SmoothingMode
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using p = Round(r, radius), pen As New Pen(c, width)
            g.DrawPath(pen, p)
        End Using
        g.SmoothingMode = old
    End Sub

    ''' <summary>A picture inside rounded corners. Fill = cut to the shape, otherwise whole inside it.</summary>
    Public Sub Picture(g As Graphics, img As Image, r As Rectangle, radius As Integer, Optional cut As Boolean = True)
        Dim k = If(cut, Math.Max(r.Width / img.Width, r.Height / img.Height), Math.Min(r.Width / img.Width, r.Height / img.Height))
        Dim w = CInt(img.Width * k), h = CInt(img.Height * k), old = g.Save()
        g.SmoothingMode = SmoothingMode.AntiAlias : g.InterpolationMode = InterpolationMode.HighQualityBicubic : g.PixelOffsetMode = PixelOffsetMode.HighQuality
        Using p = Round(r, radius)
            g.SetClip(p, CombineMode.Intersect)
            g.DrawImage(img, New Rectangle(r.X + (r.Width - w) \ 2, r.Y + (r.Height - h) \ 2, w, h))
        End Using
        g.Restore(old)
    End Sub

    Public Function Mix(a As Color, b As Color, part As Double) As Color
        Return Color.FromArgb(CInt(a.R + (CInt(b.R) - a.R) * part), CInt(a.G + (CInt(b.G) - a.G) * part), CInt(a.B + (CInt(b.B) - a.B) * part))
    End Function
End Module

''' <summary>A button with round corners: filled for the main action, quiet for the rest.</summary>
Public Class SoftButton
    Inherits Button
    Private _over, _down As Boolean

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        FlatStyle = FlatStyle.Flat : FlatAppearance.BorderSize = 0
    End Sub

    Protected Overrides Sub OnMouseEnter(e As EventArgs)
        _over = True : MyBase.OnMouseEnter(e) : Invalidate()
    End Sub
    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        _over = False : _down = False : MyBase.OnMouseLeave(e) : Invalidate()
    End Sub
    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        _down = True : MyBase.OnMouseDown(e) : Invalidate()
    End Sub
    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        _down = False : MyBase.OnMouseUp(e) : Invalidate()
    End Sub

    Protected ReadOnly Property Shade As Double
        Get
            Return If(Not Enabled, 0, If(_down, 0.22, If(_over, 0.12, 0)))
        End Get
    End Property

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics, r As New Rectangle(0, 0, Width - 1, Height - 1), round = Px(Me, 7)
        g.Clear(If(Parent Is Nothing, Ui.Back, Ground(Me)))
        Dim c = If(Enabled, Look.Mix(BackColor, Color.White, Shade), Look.Mix(BackColor, Ui.Back, 0.6))
        Look.Fill(g, r, round, c)
        If Focused AndAlso ShowFocusCues Then Look.Outline(g, Rectangle.Inflate(r, -2, -2), round, Ui.Fore)
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, If(Enabled, ForeColor, Color.FromArgb(104, 118, 134)), TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix)
    End Sub

    Friend Shared Function Ground(c As Control) As Color
        Dim p = c.Parent
        While p IsNot Nothing AndAlso p.BackColor.A < 255
            p = p.Parent
        End While
        Return If(p Is Nothing, Ui.Back, p.BackColor)
    End Function
End Class

''' <summary>One line of the side menu, or one tab over the page of a title.</summary>
Public Class NavButton
    Inherits SoftButton
    Private ReadOnly _symbol As String, _tab As Boolean
    Private _on As Boolean

    Public Sub New(text As String, symbol As String, click As EventHandler, Optional tab As Boolean = False)
        Me.Text = text : _symbol = symbol : _tab = tab
        ForeColor = Ui.Fore : Cursor = Cursors.Hand : Margin = New Padding(0, 0, If(tab, 4, 0), If(tab, 0, 2))
        AddHandler Me.Click, click
        If tab Then AutoSize = True : AutoSizeMode = AutoSizeMode.GrowAndShrink : Padding = New Padding(10, 8, 10, 8) Else Dock = DockStyle.Fill : Height = 40
    End Sub

    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property Chosen As Boolean
        Get
            Return _on
        End Get
        Set(v As Boolean)
            _on = v : Invalidate()
        End Set
    End Property

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics, back = Ground(Me), r As New Rectangle(0, 0, Width - 1, Height - 1)
        g.Clear(back)
        Dim c = If(_on, Ui.Fore, If(Enabled, Ui.Dim2, Color.FromArgb(104, 118, 134)))
        If _tab Then
            If Shade > 0 Then Look.Fill(g, New Rectangle(0, 0, Width - 1, Height - Px(Me, 5)), Px(Me, 7), Ui.Field)
            TextRenderer.DrawText(g, Text, Font, New Rectangle(0, 0, Width, Height - Px(Me, 4)), c, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix)
            If _on Then Look.Fill(g, New Rectangle(Px(Me, 8), Height - Px(Me, 4), Width - Px(Me, 16), Px(Me, 3)), 2, Ui.Teal)
        Else
            If _on Then Look.Fill(g, r, Px(Me, 7), Look.Mix(back, Ui.Teal, 0.38)) Else If Shade > 0 Then Look.Fill(g, r, Px(Me, 7), Ui.Field)
            Dim x = Px(Me, 12)
            If Look.Symbols <> "" Then
                Using f As New Font(Look.Symbols, 12.0F)
                    TextRenderer.DrawText(g, _symbol, f, New Rectangle(x, 0, Px(Me, 26), Height), If(_on, Ui.Tan, c), TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.NoPrefix)
                End Using
                x += Px(Me, 30)
            End If
            TextRenderer.DrawText(g, Text, Font, New Rectangle(x, 0, Width - x - 4, Height), If(_on, Ui.Fore, Look.Mix(c, Ui.Fore, 0.35)), TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
        End If
        If Focused AndAlso ShowFocusCues Then Look.Outline(g, Rectangle.Inflate(r, -1, -1), Px(Me, 7), Ui.Fore)
    End Sub
End Class

''' <summary>A drop-down without the white frame that Windows draws.</summary>
Public Class DarkCombo
    Inherits ComboBox

    Public Sub New()
        DrawMode = DrawMode.OwnerDrawFixed : ItemHeight = 25
    End Sub

    Protected Overrides Sub ScaleControl(factor As SizeF, specified As BoundsSpecified)
        MyBase.ScaleControl(factor, specified)
        ItemHeight = CInt(ItemHeight * factor.Height)
    End Sub

    Protected Overrides Sub OnDrawItem(e As DrawItemEventArgs)
        If e.Index < 0 Then Return
        Using b As New SolidBrush(If((e.State And DrawItemState.Selected) <> 0, Look.Mix(Ui.Field, Ui.Teal, 0.6), Ui.Field))
            e.Graphics.FillRectangle(b, e.Bounds)
        End Using
        TextRenderer.DrawText(e.Graphics, GetItemText(Items(e.Index)), Font, New Rectangle(e.Bounds.X + Px(Me, 6), e.Bounds.Y, e.Bounds.Width - Px(Me, 8), e.Bounds.Height), Ui.Fore, TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
    End Sub

    Protected Overrides Sub WndProc(ByRef m As Message)
        MyBase.WndProc(m)
        If m.Msg <> &HF OrElse IsDisposed Then Return
        Using g = Graphics.FromHwnd(Handle)
            Dim r As New Rectangle(0, 0, Width - 1, Height - 1), c = If(Enabled, Ui.Fore, Color.FromArgb(104, 118, 134))
            g.Clear(SoftButton.Ground(Me))
            Look.Fill(g, r, Px(Me, 6), Ui.Field)
            If Focused Then Look.Outline(g, r, Px(Me, 6), Ui.Teal)
            TextRenderer.DrawText(g, Text, Font, New Rectangle(Px(Me, 8), 0, Width - Px(Me, 32), Height), c, TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
            Dim x = Width - Px(Me, 18), y = Height \ 2 - Px(Me, 2), d = Px(Me, 4)
            g.SmoothingMode = SmoothingMode.AntiAlias
            Using p As New Pen(Ui.Dim2, Math.Max(1.5F, Px(Me, 2) * 0.8F))
                g.DrawLines(p, {New Point(x - d, y), New Point(x, y + d), New Point(x + d, y)})
            End Using
        End Using
    End Sub

    Protected Overrides Sub OnGotFocus(e As EventArgs)
        MyBase.OnGotFocus(e) : Invalidate()
    End Sub
    Protected Overrides Sub OnLostFocus(e As EventArgs)
        MyBase.OnLostFocus(e) : Invalidate()
    End Sub
End Class

''' <summary>A text box inside a rounded frame, with room around the letters.</summary>
Public Class RoundBox
    Inherits Panel
    Private ReadOnly _t As TextBox

    Public Sub New(t As TextBox)
        _t = t
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        BackColor = Color.Transparent : Cursor = Cursors.IBeam
        t.BorderStyle = BorderStyle.None : t.Dock = DockStyle.None : t.Margin = New Padding(0)
        Height = 36 : Controls.Add(t)
        AddHandler Click, Sub() t.Focus()
        AddHandler t.GotFocus, Sub() Invalidate()
        AddHandler t.LostFocus, Sub() Invalidate()
    End Sub

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        MyBase.OnLayout(e)
        Dim left = Px(Me, If(Look.Symbols = "", 12, 34))
        _t.SetBounds(left, (Height - _t.Height) \ 2, Math.Max(10, Width - left - Px(Me, 12)), _t.Height)
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        e.Graphics.Clear(SoftButton.Ground(Me))
        Dim r As New Rectangle(0, 0, Width - 1, Height - 1)
        Look.Fill(e.Graphics, r, Px(Me, 8), Ui.Field)
        If _t.Focused Then Look.Outline(e.Graphics, r, Px(Me, 8), Ui.Teal)
        If Look.Symbols = "" Then Return
        Using f As New Font(Look.Symbols, 10.5F)
            TextRenderer.DrawText(e.Graphics, ChrW(&HE721), f, New Rectangle(Px(Me, 10), 0, Px(Me, 24), Height), Ui.Dim2, TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.NoPrefix)
        End Using
    End Sub
End Class

''' <summary>The head of a title's page: wide picture, poster, name and the first lines about it.</summary>
Public Class HeroPanel
    Inherits Panel
    Private _title, _meta, _text As String
    Private _back, _poster As Image
    Public ReadOnly Actions As FlowLayoutPanel = Ui.Flow()

    Public Sub New(close As Button)
        _title = "" : _meta = "" : _text = ""
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        BackColor = Ui.Panel : Height = 236 : Dock = DockStyle.Fill : Margin = New Padding(0, 0, 0, 6)
        Actions.Dock = DockStyle.None : Actions.WrapContents = False : Actions.BackColor = Ui.Panel
        Controls.Add(Actions) : Controls.Add(close)
        AddHandler Actions.SizeChanged, Sub() If IsHandleCreated Then BeginInvoke(Sub() PerformLayout())
        AddHandler Layout, Sub()
                               Actions.Location = New Point(TextLeft(), Height - Actions.PreferredSize.Height - Px(Me, 6))
                               close.Location = New Point(Width - close.Width - Px(Me, 8), Px(Me, 8))
                           End Sub
    End Sub

    Private Function TextLeft() As Integer
        Return Px(Me, 28) + (Height - Px(Me, 28)) * 2 \ 3
    End Function

    Public Sub SetText(title As String, meta As String, text As String)
        If title = _title AndAlso meta = _meta AndAlso text = _text Then Return
        _title = title : _meta = meta : _text = text
        AccessibleName = title : AccessibleDescription = meta & " " & text
        Invalidate()
    End Sub

    Public Sub SetPictures(wide As Image, poster As Image)
        If wide IsNot _back Then _back?.Dispose()
        If poster IsNot _poster Then _poster?.Dispose()
        _back = wide : _poster = poster
        Invalidate()
    End Sub

    Public ReadOnly Property Wide As Image
        Get
            Return _back
        End Get
    End Property
    Public ReadOnly Property Poster As Image
        Get
            Return _poster
        End Get
    End Property

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics, r As New Rectangle(0, 0, Width - 1, Height - 1), round = Px(Me, 10)
        g.Clear(SoftButton.Ground(Me))
        Look.Fill(g, r, round, Ui.Panel)
        If _back IsNot Nothing Then
            Dim right As New Rectangle(Width \ 3, 0, Width - Width \ 3 - 1, Height - 1)
            Look.Picture(g, _back, right, round)
            Using b As New LinearGradientBrush(New Rectangle(right.X - 1, 0, right.Width + 2, Height), Ui.Panel, Color.FromArgb(120, Ui.Panel), LinearGradientMode.Horizontal),
                  d As New LinearGradientBrush(New Rectangle(0, Height \ 3, Width, Height - Height \ 3 + 1), Color.FromArgb(0, Ui.Panel), Ui.Panel, LinearGradientMode.Vertical)
                g.FillRectangle(b, right) : g.FillRectangle(d, New Rectangle(right.X, Height \ 3 + 1, right.Width, Height - Height \ 3 - 1))
            End Using
        End If
        Dim p As New Rectangle(Px(Me, 14), Px(Me, 14), (Height - Px(Me, 28)) * 2 \ 3, Height - Px(Me, 28))
        If _poster IsNot Nothing Then Look.Picture(g, _poster, p, Px(Me, 7)) Else Look.Fill(g, p, Px(Me, 7), Ui.Field)
        Dim x = TextLeft(), w = Width - x - Px(Me, 48), y = Px(Me, 14)
        Using f As New Font(Font.FontFamily, 16.0F, FontStyle.Bold)
            Dim h = Math.Min(TextRenderer.MeasureText(_title, f, New Size(w, 0), TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix).Height, f.Height * 2)
            TextRenderer.DrawText(g, _title, f, New Rectangle(x, y, w, h), Ui.Fore, TextFormatFlags.WordBreak Or TextFormatFlags.EndEllipsis Or TextFormatFlags.TextBoxControl Or TextFormatFlags.NoPrefix)
            y += h + Px(Me, 3)
        End Using
        If _meta <> "" Then TextRenderer.DrawText(g, _meta, Font, New Rectangle(x, y, w, Font.Height + 4), Ui.Tan, TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix) : y += Font.Height + Px(Me, 7)
        Dim room = Actions.Top - y - Px(Me, 4), lines = Math.Max(0, room \ Font.Height)
        If lines > 0 Then TextRenderer.DrawText(g, _text, Font, New Rectangle(x, y, w, lines * Font.Height), Color.FromArgb(205, 214, 224), TextFormatFlags.WordBreak Or TextFormatFlags.EndEllipsis Or TextFormatFlags.TextBoxControl Or TextFormatFlags.NoPrefix)
    End Sub
End Class

''' <summary>A scrolling page of text blocks that follow its width.</summary>
Public Class TextPage
    Inherits Panel
    Private ReadOnly _rows As New TableLayoutPanel With {.ColumnCount = 1, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Location = New Point(0, 0), .Padding = New Padding(16, 12, 16, 16)}

    Public Sub New()
        AutoScroll = True : BackColor = Ui.Panel : Dock = DockStyle.Fill : Margin = New Padding(0, 0, 0, 8)
        Ui.DarkBars(Me)
        Controls.Add(_rows)
        AddHandler Resize, Sub() Fit()
    End Sub

    Public Sub Fill(rows As IEnumerable(Of Control))
        _rows.SuspendLayout()
        For Each c In _rows.Controls.Cast(Of Control)().ToList()
            c.Dispose()
        Next
        _rows.Controls.Clear() : _rows.RowStyles.Clear()
        For Each c In rows
            _rows.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : _rows.Controls.Add(c)
        Next
        Fit()
        _rows.ResumeLayout()
        AutoScrollPosition = Point.Empty
    End Sub

    Private Sub Fit()
        Dim w = Math.Max(80, ClientSize.Width - _rows.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth)
        For Each c As Control In _rows.Controls
            c.MaximumSize = New Size(w, 0)
            If TypeOf c Is FlowLayoutPanel Then c.MinimumSize = New Size(w, 0)
        Next
    End Sub
End Class

Public Class Thumb
    Public Property Small As String = ""
    Public Property Large As String = ""
    Public Property Name As String = ""
    Public Property Play As Boolean
End Class

''' <summary>A wall of wide pictures: trailers with a play sign, and scenes.</summary>
Public Class ThumbWall
    Inherits ScrollableControl
    Private _items As New List(Of Thumb)
    Private ReadOnly _pics As New Dictionary(Of String, Image), _asked As New HashSet(Of String)
    Private Shared ReadOnly Gate As New SemaphoreSlim(5, 5)
    Private _hover As Integer = -1
    Private _run As Integer
    Public Event Picked(index As Integer)

    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property Note As String = ""

    Public Sub New()
        SetStyle(ControlStyles.Selectable Or ControlStyles.ResizeRedraw Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.OptimizedDoubleBuffer, True)
        BackColor = Ui.Panel : AutoScroll = True : Dock = DockStyle.Fill : Margin = New Padding(0, 0, 0, 8)
        Ui.DarkBars(Me)
    End Sub

    Public ReadOnly Property Items As List(Of Thumb)
        Get
            Return _items
        End Get
    End Property

    Public Sub Fill(l As List(Of Thumb))
        _run += 1
        For Each p In _pics.Values
            p.Dispose()
        Next
        _pics.Clear() : _asked.Clear()
        _items = l : _hover = -1 : AutoScrollPosition = Point.Empty : Measure()
    End Sub

    Public Sub SetPicture(url As String, img As Image)
        _asked.Add(url) : _pics(url) = img : Invalidate()
    End Sub

    Private Function Cols() As Integer
        Return Math.Max(1, (ClientSize.Width - Px(Me, 12)) \ Px(Me, 210))
    End Function

    Private Function Cell(i As Integer) As Rectangle
        Dim c = Cols(), w = (ClientSize.Width - Px(Me, 12)) \ c, h = CInt((w - Px(Me, 10)) * 9 / 16) + Px(Me, 10)
        Return New Rectangle(Px(Me, 11) + (i Mod c) * w, Px(Me, 12) + (i \ c) * h + AutoScrollPosition.Y, w - Px(Me, 10), h - Px(Me, 10))
    End Function

    Private Sub Measure()
        AutoScrollMinSize = New Size(0, If(_items.Count = 0, 0, Cell(_items.Count - 1).Bottom - AutoScrollPosition.Y + Px(Me, 12)))
        Invalidate()
    End Sub

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e) : Measure()
    End Sub
    Protected Overrides Sub OnScroll(e As ScrollEventArgs)
        MyBase.OnScroll(e) : Invalidate()
    End Sub
    Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
        MyBase.OnMouseWheel(e) : Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        If _items.Count = 0 Then TextRenderer.DrawText(g, Note, Font, Rectangle.Inflate(ClientRectangle, -30, -20), Ui.Dim2, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.WordBreak)
        For i = 0 To _items.Count - 1
            Dim r = Cell(i), t = _items(i), img As Image = Nothing
            If r.Bottom < 0 Then Continue For
            If r.Top > ClientSize.Height Then Exit For
            Look.Fill(g, r, Px(Me, 7), Ui.Field)
            If _pics.TryGetValue(t.Small, img) Then
                Look.Picture(g, img, r, Px(Me, 7), img.Width > img.Height)
            ElseIf _asked.Add(t.Small) Then
                Fetch(t.Small)
            End If
            If t.Play Then
                Dim d = Px(Me, 44), c As New Rectangle(r.X + (r.Width - d) \ 2, r.Y + (r.Height - d) \ 2, d, d)
                Look.Fill(g, c, d, Color.FromArgb(215, Ui.Teal))
                g.SmoothingMode = SmoothingMode.AntiAlias
                Using b As New SolidBrush(Color.White)
                    g.FillPolygon(b, {New Point(c.X + d * 38 \ 100, c.Y + d * 28 \ 100), New Point(c.X + d * 38 \ 100, c.Y + d * 72 \ 100), New Point(c.X + d * 74 \ 100, c.Y + d \ 2)})
                End Using
                If t.Name <> "" Then
                    Dim q As New Rectangle(r.X, r.Bottom - Font.Height - 8, r.Width, Font.Height + 8)
                    Using b As New SolidBrush(Color.FromArgb(185, 12, 17, 24))
                        g.FillRectangle(b, q)
                    End Using
                    TextRenderer.DrawText(g, t.Name, Font, Rectangle.Inflate(q, -6, 0), Ui.Fore, TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
                End If
            End If
            If i = _hover Then Look.Outline(g, r, Px(Me, 7), Ui.Teal, Px(Me, 3))
        Next
    End Sub

    Private Async Sub Fetch(url As String)
        Dim run = _run
        Await Gate.WaitAsync()
        Try
            If run <> _run OrElse IsDisposed Then Return
            Dim data = Await TitleInfos.PictureAsync(url, CancellationToken.None)
            Dim img = Await Task.Run(Function() PosterGrid.ToImage(data))
            If run <> _run OrElse IsDisposed Then img?.Dispose() : Return
            If img IsNot Nothing Then SetPicture(url, img)
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException
        Finally
            Gate.Release()
        End Try
    End Sub

    Private Function At(p As Point) As Integer
        For i = 0 To _items.Count - 1
            If Cell(i).Contains(p) Then Return i
        Next
        Return -1
    End Function

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim i = At(e.Location)
        If i <> _hover Then _hover = i : Cursor = If(i >= 0, Cursors.Hand, Cursors.Default) : Invalidate()
    End Sub
    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e) : _hover = -1 : Invalidate()
    End Sub
    Protected Overrides Sub OnMouseClick(e As MouseEventArgs)
        MyBase.OnMouseClick(e)
        Dim i = At(e.Location)
        If i >= 0 AndAlso e.Button = MouseButtons.Left Then RaiseEvent Picked(i)
    End Sub
End Class

''' <summary>One picture as large as the window. Arrows go to the next one, Esc closes.</summary>
Public Class PictureForm
    Inherits Form
    Private ReadOnly _items As List(Of Thumb)
    Private _at As Integer
    Private _img As Image

    Public Sub New(items As List(Of Thumb), at As Integer, title As String)
        _items = items : _at = at
        Ui.Dress(Me)
        Text = title : BackColor = Color.Black : KeyPreview = True : DoubleBuffered = True : ResizeRedraw = True
        StartPosition = FormStartPosition.CenterParent : ClientSize = New Size(1120, 660) : MinimizeBox = False : ShowInTaskbar = False
        AddHandler KeyDown, Sub(o, e)
                                If e.KeyCode = Keys.Escape Then Close()
                                If e.KeyCode = Keys.Right OrElse e.KeyCode = Keys.Space Then Go(1)
                                If e.KeyCode = Keys.Left Then Go(-1)
                            End Sub
        AddHandler MouseClick, Sub(o, e) Go(If(e.X < ClientSize.Width \ 3, -1, 1))
        Go(0)
    End Sub

    Private Async Sub Go(d As Integer)
        _at = (_at + d + _items.Count) Mod _items.Count
        Dim want = _at
        _img?.Dispose() : _img = Nothing : Invalidate()
        Try
            Dim data = Await TitleInfos.PictureAsync(_items(want).Large, CancellationToken.None)
            Dim img = Await Task.Run(Function() PosterGrid.ToImage(data))
            If IsDisposed OrElse want <> _at Then img?.Dispose() : Return
            _img = img : Invalidate()
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException
        End Try
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        If _img IsNot Nothing Then Look.Picture(e.Graphics, _img, ClientRectangle, 1, False)
        TextRenderer.DrawText(e.Graphics, If(_img Is Nothing, L("Loading…", "Φόρτωση…") & "  ", "") & $"{_at + 1} / {_items.Count}", Font, New Rectangle(0, ClientSize.Height - 34, ClientSize.Width, 26), Ui.Dim2, TextFormatFlags.HorizontalCenter)
        Using f As New Font(Font.FontFamily, 26)
            TextRenderer.DrawText(e.Graphics, "‹", f, New Rectangle(6, 0, 50, ClientSize.Height), Ui.Dim2, TextFormatFlags.VerticalCenter)
            TextRenderer.DrawText(e.Graphics, "›", f, New Rectangle(ClientSize.Width - 46, 0, 46, ClientSize.Height), Ui.Dim2, TextFormatFlags.VerticalCenter)
        End Using
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        MyBase.OnFormClosed(e) : _img?.Dispose()
    End Sub
End Class
