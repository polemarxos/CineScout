Imports System.Net.Http
Imports System.Runtime.InteropServices

''' <summary>Colours, texts in two languages and ready-made dark controls.</summary>
Public Module Ui
    Public Greek As Boolean
    Public ReadOnly Back As Color = Color.FromArgb(18, 24, 32)
    Public ReadOnly Panel As Color = Color.FromArgb(26, 34, 45)
    Public ReadOnly Field As Color = Color.FromArgb(36, 46, 60)
    Public ReadOnly Line As Color = Color.FromArgb(48, 61, 78)
    Public ReadOnly Fore As Color = Color.FromArgb(233, 238, 244)
    Public ReadOnly Dim2 As Color = Color.FromArgb(150, 165, 182)
    Public ReadOnly Teal As Color = Color.FromArgb(20, 134, 146)
    Public ReadOnly Tan As Color = Color.FromArgb(231, 172, 96)
    Public ReadOnly Good As Color = Color.FromArgb(94, 201, 140)
    Public ReadOnly Bad As Color = Color.FromArgb(240, 122, 112)

    Public Function L(en As String, el As String) As String
        Return If(Greek, el, en)
    End Function

    <DllImport("dwmapi.dll")>
    Private Function DwmSetWindowAttribute(h As IntPtr, attr As Integer, ByRef v As Integer, size As Integer) As Integer
    End Function

    <DllImport("uxtheme.dll", CharSet:=CharSet.Unicode)>
    Private Function SetWindowTheme(h As IntPtr, app As String, ids As String) As Integer
    End Function

    <DllImport("kernel32.dll")>
    Private Function SetThreadExecutionState(flags As UInteger) As UInteger
    End Function

    <DllImport("user32.dll")>
    Private Function ShowWindow(h As IntPtr, cmd As Integer) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Function IsIconic(h As IntPtr) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Function SetForegroundWindow(h As IntPtr) As Boolean
    End Function

    ''' <summary>Called again and again while something runs, so that the computer (and the screen, for a video) does not go to sleep.</summary>
    Public Sub StayAwake(screenToo As Boolean)
        SetThreadExecutionState(If(screenToo, 3UI, 1UI))
    End Sub

    Public Sub BringUp(h As IntPtr)
        If h = IntPtr.Zero Then Return
        If IsIconic(h) Then ShowWindow(h, 9)
        SetForegroundWindow(h)
    End Sub

    Public Sub DarkBars(c As Control)
        AddHandler c.HandleCreated, Sub() SetWindowTheme(c.Handle, "DarkMode_Explorer", Nothing)
    End Sub

    Public Sub Dress(f As Form)
        f.BackColor = Back : f.ForeColor = Fore
        f.Font = New Font("Segoe UI", 10.0F)
        f.AutoScaleDimensions = New SizeF(96, 96) : f.AutoScaleMode = AutoScaleMode.Dpi
        Using s = GetType(Ui).Assembly.GetManifestResourceStream("icon.ico")
            f.Icon = New Icon(s)
        End Using
        AddHandler f.HandleCreated, Sub()
                                        Try
                                            Dim one = 1
                                            DwmSetWindowAttribute(f.Handle, 20, one, 4)
                                        Catch ex As Exception When TypeOf ex Is DllNotFoundException OrElse TypeOf ex Is EntryPointNotFoundException
                                        End Try
                                    End Sub
    End Sub

    ''' <summary>A dialog as big as its content, but never bigger than the screen: then it scrolls.</summary>
    Public Sub Fit(f As Form, content As Control)
        f.AutoSize = False : f.AutoScroll = True : content.Dock = DockStyle.None : content.Location = Point.Empty
        Dim busy = False
        Dim size = Sub()
                       If busy OrElse f.IsDisposed Then Return
                       busy = True
                       Dim room = Screen.FromControl(f).WorkingArea, frame = f.Size - f.ClientSize, want = content.PreferredSize
                       Dim tall = want.Height > room.Height - frame.Height
                       f.ClientSize = New Size(Math.Min(want.Width + If(tall, SystemInformation.VerticalScrollBarWidth, 0), room.Width - frame.Width), Math.Min(want.Height, room.Height - frame.Height))
                       If f.IsHandleCreated Then f.Location = New Point(Math.Max(room.Left, Math.Min(f.Left, room.Right - f.Width)), Math.Max(room.Top, Math.Min(f.Top, room.Bottom - f.Height)))
                       busy = False
                   End Sub
        AddHandler content.SizeChanged, Sub() size()
        AddHandler f.Shown, Sub() size()
        size()
    End Sub

    Public Function Picture() As Image
        Using s = GetType(Ui).Assembly.GetManifestResourceStream("icon.png")
            Return New Bitmap(s)
        End Using
    End Function

    Public Function Btn(text As String, click As EventHandler, Optional main As Boolean = False) As Button
        Dim b As New SoftButton With {
            .Text = text, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink,
            .BackColor = If(main, Teal, Field), .ForeColor = If(main, Color.White, Fore), .Padding = New Padding(10, 5, 10, 5),
            .Margin = New Padding(0, 0, 8, 8), .UseVisualStyleBackColor = False, .Cursor = Cursors.Hand}
        AddHandler b.Click, click
        Return b
    End Function

    Public Function Menu() As ContextMenuStrip
        Return New ContextMenuStrip With {.Renderer = New DarkMenu(), .ForeColor = Fore, .Font = New Font("Segoe UI", 10.0F), .ShowImageMargin = False}
    End Function

    Private Class DarkMenu
        Inherits ToolStripProfessionalRenderer

        Protected Overrides Sub OnRenderToolStripBackground(e As ToolStripRenderEventArgs)
            e.Graphics.Clear(Field)
        End Sub

        Protected Overrides Sub OnRenderToolStripBorder(e As ToolStripRenderEventArgs)
            Using p As New Pen(Look.Mix(Field, Color.White, 0.15))
                e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1)
            End Using
        End Sub

        Protected Overrides Sub OnRenderMenuItemBackground(e As ToolStripItemRenderEventArgs)
            If e.Item.Selected AndAlso e.Item.Enabled Then Look.Fill(e.Graphics, New Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2), 5, Look.Mix(Field, Teal, 0.6))
        End Sub
    End Class

    Public Function Lbl(text As String, Optional color As Color? = Nothing, Optional size As Single = 10.0F, Optional bold As Boolean = False) As Label
        Return New Label With {.Text = text, .AutoSize = True, .ForeColor = If(color, Fore), .Margin = New Padding(0, 4, 8, 6),
            .Font = New Font("Segoe UI", size, If(bold, FontStyle.Bold, FontStyle.Regular)), .UseMnemonic = False}
    End Function

    Public Function Txt(width As Integer, Optional text As String = "") As TextBox
        Return New TextBox With {.Width = width, .Text = text, .BackColor = Field, .ForeColor = Fore, .BorderStyle = BorderStyle.FixedSingle, .Margin = New Padding(0, 4, 8, 8)}
    End Function

    Public Function Chk(text As String, value As Boolean) As CheckBox
        Return New CheckBox With {.Text = text, .Checked = value, .AutoSize = True, .Margin = New Padding(0, 4, 12, 6)}
    End Function

    Public Function Combo(width As Integer, ParamArray items As String()) As ComboBox
        Dim c As New DarkCombo With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = width, .FlatStyle = FlatStyle.Flat, .BackColor = Field, .ForeColor = Fore, .Margin = New Padding(0, 4, 8, 8)}
        c.Items.AddRange(items)
        Return c
    End Function

    Public Function Flow(ParamArray c As Control()) As FlowLayoutPanel
        Dim f As New FlowLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Dock = DockStyle.Fill, .WrapContents = True, .Margin = New Padding(0)}
        f.Controls.AddRange(c)
        Return f
    End Function

    Public Function Stack(ParamArray c As Control()) As TableLayoutPanel
        Dim t As New TableLayoutPanel With {.ColumnCount = 1, .Dock = DockStyle.Fill, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Margin = New Padding(0)}
        t.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        For Each x In c
            t.RowStyles.Add(New RowStyle(SizeType.AutoSize))
            t.Controls.Add(x)
        Next
        Return t
    End Function

    Public Function Grid() As DataGridView
        Dim g As New DataGridView With {
            .Dock = DockStyle.Fill, .BackgroundColor = Panel, .GridColor = Line, .BorderStyle = BorderStyle.None, .ReadOnly = True,
            .AllowUserToAddRows = False, .AllowUserToDeleteRows = False, .AllowUserToResizeRows = False, .RowHeadersVisible = False,
            .SelectionMode = DataGridViewSelectionMode.FullRowSelect, .MultiSelect = False, .EnableHeadersVisualStyles = False,
            .CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, .ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
            .ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize, .Margin = New Padding(0, 0, 0, 8)}
        g.DefaultCellStyle = New DataGridViewCellStyle With {.BackColor = Panel, .ForeColor = Fore, .SelectionBackColor = Color.FromArgb(24, 84, 94), .SelectionForeColor = Color.White, .Padding = New Padding(4, 5, 4, 5)}
        g.ColumnHeadersDefaultCellStyle = New DataGridViewCellStyle With {.BackColor = Panel, .ForeColor = Dim2, .SelectionBackColor = Panel, .SelectionForeColor = Dim2, .Padding = New Padding(4, 6, 4, 6)}
        g.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells
        AddHandler g.HandleCreated, Sub()
                                        For Each c As Control In g.Controls
                                            SetWindowTheme(c.Handle, "DarkMode_Explorer", Nothing)
                                        Next
                                    End Sub
        GetType(DataGridView).GetProperty("DoubleBuffered", Reflection.BindingFlags.Instance Or Reflection.BindingFlags.NonPublic).SetValue(g, True)
        Return g
    End Function

    Public Sub Col(g As DataGridView, head As String, fill As Integer, Optional right As Boolean = False)
        Dim c As New DataGridViewTextBoxColumn With {.HeaderText = head, .SortMode = DataGridViewColumnSortMode.NotSortable}
        If fill > 0 Then
            c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill : c.FillWeight = fill
        Else
            c.AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells
        End If
        If right Then c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight : c.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight
        g.Columns.Add(c)
    End Sub

    ''' <summary>Turns an error into something that says what to do next.</summary>
    Public Function Explain(ex As Exception) As String
        Dim p = TryCast(ex, ProwlarrException)
        If p IsNot Nothing Then
            Dim extra = If(String.IsNullOrWhiteSpace(p.Message), "", " (" & p.Message & ")")
            Select Case p.Code
                Case 401, 403 : Return L("Prowlarr refused the API key. Check it in Server.", "Το Prowlarr δεν δέχτηκε το κλειδί API. Έλεγξέ το στο «Διακομιστής».")
                Case 404 : Return L("Not found. If you searched a while ago, search again.", "Δεν βρέθηκε. Αν έψαξες πριν από ώρα, ψάξε ξανά.") & extra
                Case 0 : Return L("This result has no usable link.", "Το αποτέλεσμα δεν έχει σύνδεσμο που να ανοίγει.")
                Case Else : Return L("Prowlarr answered with error ", "Το Prowlarr απάντησε με σφάλμα ") & p.Code & extra
            End Select
        End If
        Dim x = TryCast(ex, NetException)
        If x IsNot Nothing Then
            Select Case x.Code
                Case "missing" : Return L("cinescout-net.exe is missing from the tools folder. An antivirus may have removed it.", "Λείπει το cinescout-net.exe από τον φάκελο tools. Ίσως το αφαίρεσε το antivirus.")
                Case "interface" : Return L("The network interface is not connected.", "Η διεπαφή δικτύου δεν είναι συνδεδεμένη.") & " (" & x.Message & ")"
                Case "wgconfig" : Return L("The WireGuard configuration has a mistake: ", "Η ρύθμιση WireGuard έχει λάθος: ") & x.Message
                Case "wgendpoint" : Return L("The WireGuard server was not found: ", "Δεν βρέθηκε ο διακομιστής WireGuard: ") & x.Message
                Case "novideo" : Return L("This torrent has no video for this title.", "Αυτό το torrent δεν έχει βίντεο για αυτόν τον τίτλο.")
                Case "space" : Return L("Not enough free space on this disk.", "Δεν υπάρχει αρκετός ελεύθερος χώρος στον δίσκο.")
                Case "disk" : Return L("The folder can't be written to, or the disk is full. ", "Δεν γράφει στον φάκελο ή γέμισε ο δίσκος. ") & x.Message
                Case "folder" : Return L("The download folder can't be used. Choose another one. ", "Ο φάκελος λήψεων δεν χρησιμοποιείται. Διάλεξε άλλον. ") & x.Message
                Case "torrent" : Return L("This torrent can't be read.", "Αυτό το torrent δεν διαβάζεται.")
                Case Else : Return L("The network engine did not start. ", "Η μηχανή δικτύου δεν ξεκίνησε. ") & If(x.Message = x.Code, "", x.Message)
            End Select
        End If
        Dim m = TryCast(ex, ImportException)
        If m IsNot Nothing Then
            If m.Code = "noindexers" Then Return L("There are no indexers in this file.", "Αυτό το αρχείο δεν έχει indexers.")
            If m.Code = "notindexers" Then Return L("The indexers could not be read from this file. Choose a file of Save Indexers, or a Prowlarr backup. Nothing was changed.", "Δεν διαβάστηκαν indexers από αυτό το αρχείο. Διάλεξε αρχείο της «Αποθήκευσης Indexers» ή αντίγραφο του Prowlarr. Δεν άλλαξε τίποτα.")
            Return If(m.Code = "notbackup", L("This is not a Prowlarr backup. In the other Prowlarr open System, Backup, press Backup Now and download the zip file.", "Αυτό δεν είναι αντίγραφο του Prowlarr. Στο άλλο Prowlarr άνοιξε System, Backup, πάτησε Backup Now και κατέβασε το αρχείο zip."),
                L("Prowlarr did not start with these settings, so the old ones are back. If the other Prowlarr is newer, press Update Prowlarr first. ", "Το Prowlarr δεν ξεκίνησε με αυτές τις ρυθμίσεις, οπότε γύρισαν οι παλιές. Αν το άλλο Prowlarr είναι νεότερο, πάτησε πρώτα «Ενημέρωση Prowlarr». ") & m.Message)
        End If
        If TypeOf ex Is HttpRequestException Then Return L("Can't reach the server. Is Prowlarr running?", "Δεν υπάρχει σύνδεση με τον διακομιστή. Τρέχει το Prowlarr;")
        If TypeOf ex Is TaskCanceledException Then Return L("The server took too long to answer.", "Ο διακομιστής άργησε πολύ να απαντήσει.")
        Return ex.Message
    End Function

    Public Sub OpenShell(target As String)
        Process.Start(New ProcessStartInfo(target) With {.UseShellExecute = True})?.Dispose()
    End Sub
End Module
