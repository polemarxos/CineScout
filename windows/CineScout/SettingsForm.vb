''' <summary>Everything that is chosen once: language, subtitles, notices and the phone.</summary>
Public Class SettingsForm
    Inherits Form

    Private ReadOnly _set As Settings
    Private ReadOnly cLang, cFirst, cSecond, cSize, cColor As ComboBox
    Private ReadOnly cBox, cAlerts, cSync, cLog, cUpdate, cBlank As CheckBox
    Private ReadOnly tTmdb As TextBox = Ui.Txt(330), tSubdl As TextBox = Ui.Txt(330)
    Private ReadOnly lStream As Label = Ui.Lbl("")
    Private ReadOnly lSync As Label = Ui.Lbl("", Ui.Dim2)
    Private ReadOnly sample As New Panel With {.Size = New Size(560, 84), .Margin = New Padding(0, 4, 0, 10)}
    Private ReadOnly _timer As New System.Windows.Forms.Timer With {.Interval = 1500}

    Public Sub New(s As Settings, saveLog As Func(Of Task))
        _set = s
        Ui.Dress(Me)
        Text = L("Settings", "Ρυθμίσεις")
        FormBorderStyle = FormBorderStyle.FixedDialog : MaximizeBox = False : MinimizeBox = False : StartPosition = FormStartPosition.CenterParent
        cLang = Ui.Combo(220, "Ελληνικά", "English") : cLang.SelectedIndex = If(Ui.Greek, 0, 1)
        Dim names = Languages.All.Select(Function(x) x.Name).ToArray()
        cFirst = Ui.Combo(220, names) : cSecond = Ui.Combo(220, {L("None", "Καμία")}.Concat(names).ToArray())
        cFirst.SelectedIndex = Math.Max(0, Array.FindIndex(Languages.All, Function(x) x.Code = s.SubFirst))
        cSecond.SelectedIndex = Array.FindIndex(Languages.All, Function(x) x.Code = s.SubSecond) + 1
        cSize = Ui.Combo(220, L("Small", "Μικρό"), L("Normal", "Κανονικό"), L("Large", "Μεγάλο"), L("Very large", "Πολύ μεγάλο")) : cSize.SelectedIndex = Math.Clamp(s.SubSize, 0, 3)
        cColor = Ui.Combo(220, L("White", "Λευκό"), L("Yellow", "Κίτρινο"), L("Light green", "Ανοιχτό πράσινο"), L("Light blue", "Γαλάζιο")) : cColor.SelectedIndex = Math.Clamp(s.SubColor, 0, 3)
        cBox = Ui.Chk(L("Dark box behind the letters", "Σκούρο πλαίσιο πίσω από τα γράμματα"), s.SubBox)
        cAlerts = Ui.Chk(L("Tell me about new episodes of my series, while CineScout is open", "Να ενημερώνομαι για νέα επεισόδια των σειρών μου, όσο είναι ανοιχτό το CineScout"), s.Alerts)
        cSync = Ui.Chk(L("Keep my list and what I watched the same on my Android devices", "Η λίστα και όσα είδα να είναι ίδια και στις συσκευές Android"), s.SyncOn)
        cBlank = Ui.Chk(L("Remove blank movies", "Αφαίρεση κενών ταινιών"), s.HideBlank)
        Dim lBlank = Ui.Lbl(L("Movies and series without a poster are not shown in Discover. My list always shows everything.", "Ταινίες και σειρές χωρίς αφίσα δεν φαίνονται στην Ανακάλυψη. Η λίστα μου τα δείχνει πάντα όλα."), Ui.Dim2)
        lBlank.MaximumSize = New Size(560, 0)
        cUpdate = Ui.Chk(L("Install new versions by themselves, when CineScout closes", "Οι νέες εκδόσεις να μπαίνουν μόνες τους, όταν κλείνει το CineScout"), s.AutoUpdate)
        cLog = Ui.Chk(L("Keep a debug log, also in Prowlarr", "Να κρατιέται αρχείο σφαλμάτων (debug log), και στο Prowlarr"), s.DebugLog)
        lSync.MaximumSize = New Size(560, 0)
        tTmdb.Text = s.TmdbKey : tTmdb.PlaceholderText = L("TMDB key", "Κλειδί TMDB") : tTmdb.AccessibleName = tTmdb.PlaceholderText
        tSubdl.Text = s.SubdlKey : tSubdl.PlaceholderText = L("SubDL key", "Κλειδί SubDL") : tSubdl.AccessibleName = tSubdl.PlaceholderText
        ' A key is hidden until its box is used, so that it isn't in a screenshot.
        For Each b In {tTmdb, tSubdl}
            Dim x = b
            x.UseSystemPasswordChar = True
            AddHandler x.Enter, Sub() x.UseSystemPasswordChar = False
            AddHandler x.Leave, Sub() x.UseSystemPasswordChar = True
        Next
        Dim lSubdl = Ui.Lbl(L("Optional. Subtitles come from the torrent and OpenSubtitles. With a free key from subdl.com, SubDL is searched too.",
            "Προαιρετικό. Οι υπότιτλοι έρχονται από το torrent και το OpenSubtitles. Με δωρεάν κλειδί από το subdl.com, γίνεται αναζήτηση και στο SubDL."), Ui.Dim2)
        lSubdl.MaximumSize = New Size(560, 0)
        Dim lKey = Ui.Lbl(L("Optional. Make a free account on themoviedb.org, copy its API key and paste it here. CineScout uses the TMDB API but is not endorsed or certified by TMDB.",
            "Προαιρετικό. Φτιάξε δωρεάν λογαριασμό στο themoviedb.org, αντίγραψε το API key και επικόλλησέ το εδώ. Το CineScout χρησιμοποιεί το TMDB API, αλλά δεν έχει έγκριση ή πιστοποίηση από το TMDB."), Ui.Dim2)
        lKey.MaximumSize = New Size(560, 0)
        Dim lWhere = Ui.Lbl(L("The video is written here while you watch, and is deleted when you close the player. Downloads have their own folder.",
            "Εδώ γράφεται το βίντεο όσο βλέπεις, και σβήνεται όταν κλείνεις τον player. Οι λήψεις έχουν δικό τους φάκελο."), Ui.Dim2)
        lWhere.MaximumSize = New Size(560, 0) : lStream.MaximumSize = New Size(560, 0)
        ShowStream()
        AddHandler cSize.SelectedIndexChanged, Sub() sample.Invalidate()
        AddHandler cColor.SelectedIndexChanged, Sub() sample.Invalidate()
        AddHandler cBox.CheckedChanged, Sub() sample.Invalidate()
        AddHandler sample.Paint, AddressOf PaintSample
        Dim t = Ui.Stack(
            Row(L("Language", "Γλώσσα"), cLang),
            Head(L("Subtitles", "Υπότιτλοι")), Row(L("First choice", "Πρώτη επιλογή"), cFirst), Row(L("Second choice", "Δεύτερη επιλογή"), cSecond), Row(L("Size", "Μέγεθος"), cSize), Row(L("Colour", "Χρώμα"), cColor), cBox, sample, lSubdl, Ui.Flow(tSubdl, Ui.Btn(L("Get a free key", "Δωρεάν κλειδί"), Sub() Ui.OpenShell("https://subdl.com/api-doc"))),
            Head(L("Folder for streaming", "Φάκελος για την προβολή")), lStream, lWhere, Ui.Flow(Ui.Btn(L("Choose folder…", "Επιλογή φακέλου…"), AddressOf ChooseStream), Ui.Btn(L("Windows temp folder", "Προσωρινός φάκελος των Windows"), Sub() TakeStream(""))),
            Head(L("Discover", "Ανακάλυψη")), cBlank, lBlank,
            Head(L("Series and Android", "Σειρές και Android")), cAlerts, cSync, lSync, cUpdate, cLog,
            Head(L("Images, reviews and Greek texts", "Εικόνες, κριτικές και ελληνικά κείμενα")), lKey, Ui.Flow(tTmdb, Ui.Btn(L("Get a free key", "Δωρεάν κλειδί"), Sub() Ui.OpenShell("https://www.themoviedb.org/settings/api"))),
            Ui.Flow(Ui.Btn(L("Close", "Κλείσιμο"), Sub() Close(), True),
                Ui.Btn(L("Save debug log…", "Αποθήκευση debug log…"), Async Sub()
                                                                         Take() : Await saveLog()
                                                                     End Sub)))
        t.Padding = New Padding(18, 14, 18, 10)
        Controls.Add(t)
        Ui.Fit(Me, t)
        ShowSync()
        AddHandler _timer.Tick, Sub() ShowSync()
        _timer.Start()
    End Sub

    Private Shared Function Head(text As String) As Label
        Dim l = Ui.Lbl(text, size:=12, bold:=True)
        l.Margin = New Padding(0, 10, 0, 6)
        Return l
    End Function

    Private Shared Function Row(text As String, c As ComboBox) As FlowLayoutPanel
        Dim l = Ui.Lbl(text)
        l.AutoSize = False : l.Size = New Size(150, 26) : l.Margin = New Padding(0, 6, 8, 0) : c.AccessibleName = text
        Dim f = Ui.Flow(l, c)
        f.WrapContents = False
        Return f
    End Function

    Private Sub ShowStream()
        Dim chosen = _set.StreamIn, free = If(chosen <> "" AndAlso Not IO.Directory.Exists(chosen), -1L, StreamFolder.Free(StreamFolder.Inside(chosen)))
        lStream.Text = If(chosen = "", L("Windows temp folder", "Προσωρινός φάκελος των Windows"), chosen) &
            If(free < 0, L(" · not available now, the Windows temp folder is used", " · δεν είναι διαθέσιμος τώρα, χρησιμοποιείται ο προσωρινός των Windows"), If(free = 0, "", $" · {free \ 1073741824} GB " & L("free", "ελεύθερα")))
    End Sub

    Private Sub ChooseStream(o As Object, e As EventArgs)
        Using f As New FolderBrowserDialog With {.Description = L("Folder for streaming", "Φάκελος για την προβολή"), .UseDescriptionForTitle = True, .SelectedPath = If(_set.StreamIn = "", IO.Path.GetTempPath(), _set.StreamIn)}
            If f.ShowDialog(Me) = DialogResult.OK Then TakeStream(f.SelectedPath)
        End Using
    End Sub

    Private Sub TakeStream(folder As String)
        If folder.TrimEnd("\"c).Equals(IO.Path.GetTempPath().TrimEnd("\"c), StringComparison.OrdinalIgnoreCase) Then folder = ""
        Dim bad = If(folder = "", "", StreamFolder.Problem(folder))
        If bad = "" Then _set.StreamIn = folder : ShowStream() : Return
        MessageBox.Show(Me, If(bad = "fat", L("This drive is formatted as FAT, which can't hold files over 4 GB. Choose a folder on another drive.", "Αυτός ο δίσκος έχει μορφή FAT, που δεν δέχεται αρχεία πάνω από 4 GB. Διάλεξε φάκελο σε άλλον δίσκο."),
            L("CineScout can't write in this folder. Choose another one.", "Το CineScout δεν μπορεί να γράψει σε αυτόν τον φάκελο. Διάλεξε άλλον.")), "CineScout", MessageBoxButtons.OK, MessageBoxIcon.Information)
    End Sub

    Private Sub ShowSync()
        lSync.Text = If(_set.LastSync > Date.MinValue, L("Last sync: ", "Τελευταίος συγχρονισμός: ") & _set.LastSync.ToString("g", Globalization.CultureInfo.GetCultureInfo(If(Ui.Greek, "el-GR", "en-GB"))),
            L("Works on the home Wi-Fi while both apps are open. Press Connect Android in the side menu once.", "Λειτουργεί στο Wi-Fi του σπιτιού όσο είναι ανοιχτές και οι δύο εφαρμογές. Πάτησε μία φορά «Σύνδεση Android» στο μενού αριστερά."))
    End Sub

    Private Sub PaintSample(o As Object, e As PaintEventArgs)
        Dim g = e.Graphics, r = sample.ClientRectangle
        Using b As New Drawing2D.LinearGradientBrush(r, Color.FromArgb(70, 96, 118), Color.FromArgb(30, 38, 50), 20)
            g.FillRectangle(b, r)
        End Using
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
        Dim text = L("This is how subtitles look.", "Έτσι φαίνονται οι υπότιτλοι.")
        Using p As New Drawing2D.GraphicsPath(), pen As New Pen(Color.Black, 4) With {.LineJoin = Drawing2D.LineJoin.Round}, c As New SolidBrush(Settings.SubColors(cColor.SelectedIndex)), mid As New StringFormat With {.Alignment = StringAlignment.Center, .LineAlignment = StringAlignment.Center}
            p.AddString(text, Font.FontFamily, CInt(FontStyle.Regular), {18, 23, 29, 36}(cSize.SelectedIndex) * DeviceDpi / 96.0F, r, mid)
            If cBox.Checked Then
                Using b As New SolidBrush(Color.FromArgb(170, 0, 0, 0))
                    g.FillRectangle(b, RectangleF.Inflate(p.GetBounds(), 8, 6))
                End Using
            Else
                g.DrawPath(pen, p)
            End If
            g.FillPath(c, p)
        End Using
    End Sub

    Private Sub Take()
        _set.Language = If(cLang.SelectedIndex = 0, "el", "en")
        _set.SubFirst = Languages.All(cFirst.SelectedIndex).Code
        _set.SubSecond = If(cSecond.SelectedIndex = 0, "", Languages.All(cSecond.SelectedIndex - 1).Code)
        _set.SubSize = cSize.SelectedIndex : _set.SubColor = cColor.SelectedIndex : _set.SubBox = cBox.Checked
        _set.Alerts = cAlerts.Checked : _set.AutoUpdate = cUpdate.Checked : _set.HideBlank = cBlank.Checked : _set.SyncOn = cSync.Checked : _set.DebugLog = cLog.Checked : _set.TmdbKey = tTmdb.Text.Trim() : _set.SubdlKey = tSubdl.Text.Trim()
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        MyBase.OnFormClosed(e)
        _timer.Dispose() : Take()
    End Sub
End Class
