Imports System.ComponentModel
Imports SkiaSharp

''' <summary>Scrolling wall of posters. Pictures load as they come into view.</summary>
Public Class PosterGrid
    Inherits ScrollableControl

    Public ReadOnly Items As New List(Of CatalogEntry)
    Private Shared ReadOnly _none As New HashSet(Of String) ' nobody has a poster; known until the app closes
    Private ReadOnly _twice As New HashSet(Of String)
    Private ReadOnly _pics As New Dictionary(Of String, Image)
    Private ReadOnly _asked As New HashSet(Of String)
    Private Shared ReadOnly Gate As New SemaphoreSlim(6, 6)
    Private _index As Integer = -1
    Private _hover As Integer = -1
    Public Event Picked(e As CatalogEntry)
    Public Event NeedMore()

    ''' <summary>A title without a poster was taken away.</summary>
    Public Event Dropped()

    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property Offline As Boolean
    ''' <summary>Titles that nobody has a poster for are left out. Never those of the own list.</summary>
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property HideBlank As Boolean

    Public Sub New()
        DoubleBuffered = True : SetStyle(ControlStyles.Selectable Or ControlStyles.ResizeRedraw Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint, True)
        TabStop = True : BackColor = Ui.Back : AutoScroll = True
        AccessibleRole = AccessibleRole.List
        Ui.DarkBars(Me)
    End Sub

    Private Function Px(v As Integer) As Integer
        Return CInt(v * DeviceDpi / 96.0)
    End Function

    Private Function Cols() As Integer
        Return Math.Max(1, (ClientSize.Width - Px(8)) \ Px(132))
    End Function

    Private Function Cell(i As Integer) As Rectangle
        Dim c = Cols(), w = (ClientSize.Width - Px(8)) \ c
        Return New Rectangle(Px(4) + (i Mod c) * w, Px(6) + (i \ c) * Px(236) + AutoScrollPosition.Y, w, Px(236))
    End Function

    Public Sub Reset()
        Items.Clear() : _index = -1 : _hover = -1
        For Each p In _pics.Values
            p.Dispose()
        Next
        _pics.Clear() : _asked.Clear()
        AutoScrollPosition = Point.Empty
        Measure()
    End Sub

    Public Sub Add(more As IEnumerable(Of CatalogEntry))
        Dim have = Items.Select(Function(x) x.Imdb).ToHashSet()
        Items.AddRange(more.Where(Function(x) have.Add(x.Imdb) AndAlso Not (HideBlank AndAlso _none.Contains(x.Key))))
        Measure()
    End Sub

    Private Sub Drop(key As String)
        Dim i = Items.FindIndex(Function(x) x.Key = key)
        If Not HideBlank OrElse i < 0 OrElse i = _index OrElse Items(i).Item IsNot Nothing Then Return
        Items.RemoveAt(i)
        If i < _index Then _index -= 1
        _hover = -1
        Measure() : RaiseEvent Dropped() : Nearly()
    End Sub

    ''' <summary>Another set of titles; the pictures and the place stay.</summary>
    Public Sub SetAll(all As List(Of CatalogEntry), chosen As MediaItem)
        Dim y = -AutoScrollPosition.Y
        Items.Clear() : Items.AddRange(all) : _hover = -1
        _index = If(chosen Is Nothing, -1, all.FindIndex(Function(x) x.Item Is chosen))
        Measure()
        AutoScrollPosition = New Point(0, y)
    End Sub

    Private Sub Measure()
        Dim c = Cols()
        AutoScrollMinSize = New Size(0, If(Items.Count = 0, 0, ((Items.Count + c - 1) \ c) * Px(236) + Px(12)))
        Invalidate()
    End Sub

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e)
        Measure()
    End Sub

    Protected Overrides Sub OnScroll(se As ScrollEventArgs)
        MyBase.OnScroll(se)
        Invalidate() : Nearly()
    End Sub

    Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
        MyBase.OnMouseWheel(e)
        Invalidate() : Nearly()
    End Sub

    Private Sub Nearly()
        If Items.Count > 0 AndAlso -AutoScrollPosition.Y + ClientSize.Height * 2 > AutoScrollMinSize.Height Then RaiseEvent NeedMore()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.Clear(BackColor)
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic
        For i = 0 To Items.Count - 1
            Dim r = Cell(i)
            If r.Bottom < 0 Then Continue For
            If r.Top > ClientSize.Height Then
                ' The next rows are asked already, so that blank ones go away before anybody sees them.
                If r.Top > ClientSize.Height * 2 Then Exit For
                If _asked.Add(Items(i).Key) Then Fetch(Items(i))
                Continue For
            End If
            Dim it = Items(i)
            Dim p As New Rectangle(r.X + (r.Width - Px(120)) \ 2, r.Y + Px(4), Px(120), Px(180))
            Dim img As Image = Nothing
            If _pics.TryGetValue(it.Key, img) Then
                Look.Picture(g, img, p, Px(7))
            Else
                Look.Fill(g, p, Px(7), Ui.Field)
                TextRenderer.DrawText(g, it.Title, Font, Rectangle.Inflate(p, -Px(6), -Px(6)), Ui.Dim2, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix)
                If _none.Contains(it.Key) Then TextRenderer.DrawText(g, L("No poster", "Χωρίς αφίσα"), Font, New Rectangle(p.X, p.Bottom - Px(48), p.Width, Px(20)), Color.FromArgb(104, 118, 134), TextFormatFlags.HorizontalCenter)
                If _asked.Add(it.Key) Then Fetch(it)
            End If
            If i = _index OrElse i = _hover Then
                Look.Outline(g, Rectangle.Inflate(p, Px(2), Px(2)), Px(9), If(i = _index, Ui.Tan, Ui.Teal), Px(3))
            End If
            If it.Rating <> "" Then
                Dim t = "★ " & it.Rating, sz = TextRenderer.MeasureText(t, Font)
                Dim q As New Rectangle(p.Right - sz.Width - Px(5), p.Bottom - sz.Height - Px(5), sz.Width, sz.Height)
                Look.Fill(g, q, Px(5), Color.FromArgb(215, 12, 17, 24))
                TextRenderer.DrawText(g, t, Font, q, Ui.Tan)
            End If
            If it.Badge <> "" Then
                Dim sz = TextRenderer.MeasureText(it.Badge, Font), q As New Rectangle(p.X + Px(5), p.Y + Px(5), Math.Min(sz.Width, p.Width - Px(10)), sz.Height)
                Look.Fill(g, q, Px(5), Color.FromArgb(225, 12, 17, 24))
                TextRenderer.DrawText(g, it.Badge, Font, q, {Ui.Dim2, Ui.Good, Ui.Bad, Ui.Tan}(it.BadgeKind), TextFormatFlags.HorizontalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
            End If
            TextRenderer.DrawText(g, it.Title, Font, New Rectangle(p.X - Px(4), p.Bottom + Px(3), p.Width + Px(8), Px(22)), Ui.Fore, TextFormatFlags.HorizontalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
            Dim below = If(it.Note <> "", it.Note, If(it.Year > 0, it.Year.ToString(), ""))
            TextRenderer.DrawText(g, below, Font, New Rectangle(p.X - Px(4), p.Bottom + Px(22), p.Width + Px(8), Px(20)), Ui.Dim2, TextFormatFlags.HorizontalCenter Or TextFormatFlags.EndEllipsis)
        Next
    End Sub

    Private Async Sub Fetch(it As CatalogEntry)
        If Offline Then Return
        Await Gate.WaitAsync()
        Dim again = False
        Try
            Dim img = Await PictureAsync(it.Imdb, it.Item)
            If img Is Nothing Then _none.Add(it.Key) : Drop(it.Key) : Invalidate() : Return
            If IsDisposed OrElse _pics.ContainsKey(it.Key) OrElse Not Items.Any(Function(x) x.Key = it.Key) Then img.Dispose() : Return
            SetPicture(it.Key, img)
        Catch ex As Exception When TypeOf ex Is Net.Http.HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is Text.Json.JsonException
            again = True
        Finally
            Gate.Release()
        End Try
        ' The connection failed, not the poster: once more a little later.
        If Not again OrElse Not _twice.Add(it.Key) Then Return
        Await Task.Delay(4000)
        If Not IsDisposed Then _asked.Remove(it.Key) : Invalidate()
    End Sub

    ''' <summary>The poster of a title, or Nothing when nobody has one.</summary>
    Public Shared Async Function PictureAsync(imdb As String, item As MediaItem) As Task(Of Image)
        If imdb = "" AndAlso item IsNot Nothing Then imdb = Await Catalog.FindImdbAsync(item, CancellationToken.None)
        If imdb = "" Then Return Nothing
        Dim b = Await Catalog.PosterAsync(imdb, CancellationToken.None)
        Return If(b Is Nothing, Nothing, Await Task.Run(Function() ToImage(b)))
    End Function

    Public Sub SetPicture(id As String, img As Image)
        _pics(id) = img
        Invalidate()
    End Sub

    ''' <summary>The posters are WebP, which Windows Forms can't read by itself.</summary>
    Public Shared Function ToImage(data As Byte()) As Image
        Using b = SKBitmap.Decode(data)
            If b Is Nothing Then Return Nothing
            Using i = SKImage.FromBitmap(b), d = i.Encode(SKEncodedImageFormat.Png, 90), ms As New MemoryStream(d.ToArray()), t = Image.FromStream(ms)
                Return New Bitmap(t)
            End Using
        End Using
    End Function

    ''' <summary>Keeps the chosen poster in view after the wall got another width.</summary>
    Public Sub Reveal()
        If _index < 0 Then Return
        Dim y = Cell(_index).Y - AutoScrollPosition.Y
        AutoScrollPosition = New Point(0, Math.Max(0, y - Math.Max(0, (ClientSize.Height - Px(236)) \ 2))) : Invalidate()
    End Sub

    Private Function HitTest(p As Point) As Integer
        For i = 0 To Items.Count - 1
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

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        Focus()
        Choose(HitTest(e.Location))
    End Sub

    Public Sub Choose(i As Integer)
        If i < 0 Then _index = -1 : Invalidate() : Return
        If i >= Items.Count Then Return
        _index = i
        Dim r = Cell(i)
        If r.Top < 0 Then AutoScrollPosition = New Point(0, -AutoScrollPosition.Y + r.Top)
        If r.Bottom > ClientSize.Height Then AutoScrollPosition = New Point(0, -AutoScrollPosition.Y + r.Bottom - ClientSize.Height)
        Invalidate() : Nearly()
        RaiseEvent Picked(Items(i))
    End Sub

    Protected Overrides Function IsInputKey(k As Keys) As Boolean
        Return k = Keys.Left OrElse k = Keys.Right OrElse k = Keys.Up OrElse k = Keys.Down OrElse MyBase.IsInputKey(k)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        Dim d = If(e.KeyCode = Keys.Left, -1, If(e.KeyCode = Keys.Right, 1, If(e.KeyCode = Keys.Up, -Cols(), If(e.KeyCode = Keys.Down, Cols(), 0))))
        If d <> 0 Then Choose(If(_index < 0, 0, _index + d)) : e.Handled = True
    End Sub
End Class
