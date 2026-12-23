Imports System.Drawing.Drawing2D
Imports System.Linq

''' <summary>How to add indexers in Prowlarr, step by step. The same text is in docs/indexers.md.</summary>
Public Class GuideForm
    Inherits Form

    Public Sub New(open As Action)
        Ui.Dress(Me)
        Text = L("How to add indexers", "Πώς προσθέτω indexers")
        FormBorderStyle = FormBorderStyle.FixedDialog : MaximizeBox = False : MinimizeBox = False : StartPosition = FormStartPosition.CenterParent
        Dim intro = Wide(L("Indexers are the sites that CineScout searches. You choose them once, in Prowlarr. It takes about two minutes.", "Indexers είναι οι σελίδες στις οποίες ψάχνει το CineScout. Τους διαλέγεις μία φορά, μέσα στο Prowlarr. Θέλει περίπου δύο λεπτά."), Ui.Dim2, 640)
        Dim t = Ui.Stack(intro,
            Stage(1, L("Open Prowlarr", "Άνοιξε το Prowlarr"), L("Press the button below. The page opens in your browser and signs you in by itself.", "Πάτησε το κουμπί από κάτω. Η σελίδα ανοίγει στον browser σου και συνδέεται μόνη της."), Ui.Btn(L("Open Prowlarr", "Άνοιγμα Prowlarr"), Sub() open.Invoke(), True)),
            Stage(2, L("Press Add Indexer", "Πάτησε Add Indexer"), L("It is at the top of the page, with a plus sign. A long list of sites opens.", "Είναι πάνω στη σελίδα, με ένα συν. Ανοίγει μια μεγάλη λίστα με σελίδες."), Chips("+  Add Indexer")),
            Stage(3, L("Make the list shorter", "Μίκρυνε τη λίστα"), L("Set these filters above the list. Public means that no account is needed.", "Βάλε αυτά τα φίλτρα πάνω από τη λίστα. Public σημαίνει ότι δεν χρειάζεται λογαριασμός."), Chips("Protocol: torrent", "Privacy: Public", "Categories: Movies, TV")),
            Stage(4, L("Click a site, then Test", "Κάνε κλικ σε μια σελίδα και μετά Test"), L("A small window opens. Change nothing, and press Test at its bottom.", "Ανοίγει ένα μικρό παράθυρο. Μην αλλάξεις τίποτα και πάτησε Test στο κάτω μέρος."), Chips("Test")),
            Stage(5, L("Look at the answer", "Δες την απάντηση"), "", Answers()),
            Stage(6, L("Add two or three more", "Πρόσθεσε άλλες δύο ή τρεις"), L("Do steps 4 and 5 again. With more sites you find more, and it does not matter if one is down. Then come back to CineScout: it searches them by itself.", "Επανάλαβε τα βήματα 4 και 5. Με περισσότερες σελίδες βρίσκεις περισσότερα, και δεν πειράζει αν κάποια πέσει. Μετά γύρνα στο CineScout: ψάχνει μόνο του σε όλες."), Nothing),
            Wide(L("Server… → Save Indexers keeps them in a file for another computer. Choose sites and videos that you have the right to use.", "Διακομιστής… → Αποθήκευση Indexers τους κρατά σε αρχείο για άλλον υπολογιστή. Διάλεξε σελίδες και βίντεο που έχεις δικαίωμα να χρησιμοποιείς."), Ui.Dim2, 640),
            Ui.Flow(Ui.Btn(L("Close", "Κλείσιμο"), Sub() Close())))
        t.Padding = New Padding(18, 14, 18, 10)
        Controls.Add(t)
        Ui.Fit(Me, t)
    End Sub

    Private Shared Function Wide(text As String, color As Color, width As Integer) As Label
        Dim x = Ui.Lbl(text, color)
        x.MaximumSize = New Size(width, 0) : x.Margin = New Padding(3, 3, 3, 8)
        Return x
    End Function

    ''' <summary>One step: its number, what to do, and a picture or a button.</summary>
    Private Shared Function Stage(number As Integer, title As String, text As String, more As Control) As Control
        Dim row As New TableLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .ColumnCount = 2, .RowCount = 1, .Dock = DockStyle.Fill, .BackColor = Ui.Panel, .Padding = New Padding(10, 6, 10, 6), .Margin = New Padding(0, 0, 0, 8)}
        Dim n = Ui.Lbl(number.ToString(), Ui.Tan, 17, True)
        n.AutoSize = False : n.Size = New Size(38, 34) : n.TextAlign = ContentAlignment.TopCenter : n.Margin = New Padding(0, 2, 6, 0)
        Dim body = Ui.Stack(Ui.Lbl(title, size:=11.5F, bold:=True))
        If text <> "" Then body.Controls.Add(Wide(text, Ui.Dim2, 570))
        If more IsNot Nothing Then body.Controls.Add(more)
        row.Controls.Add(n, 0, 0) : row.Controls.Add(body, 1, 0)
        Return row
    End Function

    ''' <summary>What the buttons and filters in Prowlarr say. They are pictures and can't be pressed here.</summary>
    Private Shared Function Chips(ParamArray texts As String()) As Control
        Dim f = Ui.Flow()
        For Each t In texts
            Dim x = Ui.Lbl(t, Ui.Fore, bold:=True)
            x.BackColor = Ui.Field : x.Padding = New Padding(10, 5, 10, 5) : x.Margin = New Padding(3, 0, 8, 4)
            f.Controls.Add(x)
        Next
        Return f
    End Function

    Private Shared Function Answers() As Control
        Dim t As New TableLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .ColumnCount = 2, .RowCount = 2, .Margin = New Padding(0)}
        t.Controls.Add(Mark(True), 0, 0)
        t.Controls.Add(Wide(L("Green tick: it works. Press Save.", "Πράσινο σημάδι: δουλεύει. Πάτησε Save."), Ui.Fore, 520), 1, 0)
        t.Controls.Add(Mark(False), 0, 1)
        t.Controls.Add(Wide(L("Red !: this site does not answer now. Press Cancel and choose another one.", "Κόκκινο !: αυτή η σελίδα δεν απαντά τώρα. Πάτησε Cancel και διάλεξε άλλη."), Ui.Fore, 520), 1, 1)
        Return t
    End Function

    Private Shared Function Mark(good As Boolean) As Control
        Dim p As New Panel With {.Size = New Size(26, 24), .Margin = New Padding(3, 0, 4, 0)}
        AddHandler p.Paint, Sub(o, e)
                                Dim g = e.Graphics, u = Math.Min(p.Width, p.Height) / 24.0F
                                g.SmoothingMode = SmoothingMode.AntiAlias
                                If good Then
                                    Using pen As New Pen(Ui.Good, 3 * u) With {.StartCap = LineCap.Round, .EndCap = LineCap.Round, .LineJoin = LineJoin.Round}
                                        g.DrawLines(pen, {New PointF(4 * u, 12 * u), New PointF(9 * u, 17 * u), New PointF(20 * u, 6 * u)})
                                    End Using
                                Else
                                    Using b As New SolidBrush(Ui.Bad), w As New SolidBrush(Ui.Panel)
                                        g.FillEllipse(b, 2 * u, 2 * u, 20 * u, 20 * u)
                                        g.FillRectangle(w, 10.8F * u, 6 * u, 2.4F * u, 7.5F * u) : g.FillEllipse(w, 10.6F * u, 15 * u, 2.8F * u, 2.8F * u)
                                    End Using
                                End If
                            End Sub
        Return p
    End Function
End Class
