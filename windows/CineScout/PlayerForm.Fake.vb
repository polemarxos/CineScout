''' <summary>The question when a video doesn't look like the movie. It lies over the picture, and playing waits for the answer.</summary>
Partial Public Class PlayerForm
    ''' <summary>The torrent is looked at, whether it can be the movie.</summary>
    Friend LooksAtIt As Boolean
    ''' <summary>How long the movie is in minutes, 0 = not known, -1 = the length doesn't count.</summary>
    Friend Minutes As Integer = -1
    ''' <summary>The person chose to look for another torrent.</summary>
    Friend Refused As Boolean
    Private _ask As TableLayoutPanel
    Private _answer As TaskCompletionSource(Of Boolean)
    Private _shortAsked As Boolean

    Private Function Titles() As String()
        If Not LooksAtIt OrElse Fakes.Trusted.Contains(_rel.Title) Then Return Array.Empty(Of String)()
        Return {_item.Title, _item.AltTitle}.Where(Function(t) t <> "").ToArray()
    End Function

    ''' <summary>True = play anyway.</summary>
    Private Function AskFakeAsync(why As String) As Task(Of Boolean)
        DebugLog.Write("player", "may not be the movie: " & why)
        _answer = New TaskCompletionSource(Of Boolean)(TaskCreationOptions.RunContinuationsAsynchronously)
        Dim head = Ui.Lbl(L("This doesn't look like the movie", "Αυτό δεν μοιάζει με την ταινία"), size:=15, bold:=True) : head.ForeColor = Ui.Tan : head.Margin = New Padding(0, 0, 0, 8)
        Dim body = Ui.Lbl(why & vbCrLf & If(_file = "", "", L("Video: ", "Βίντεο: ") & _file & vbCrLf) & vbCrLf &
            L("Fake torrents often ask you to install something or to open a page. Don't do it.", "Τα ψεύτικα torrent συχνά ζητούν να εγκαταστήσεις κάτι ή να ανοίξεις μια σελίδα. Μην το κάνεις."))
        body.MaximumSize = New Size(Look.Px(Me, 480), 0) : body.Margin = New Padding(0, 0, 0, 14) : body.UseMnemonic = False
        Dim other = Ui.Btn(L("Choose another", "Διάλεξε άλλο"), Sub() Answer(False), True)
        _ask = Ui.Stack(head, body, Ui.Flow(other, Ui.Btn(L("Play anyway", "Παίξε το έτσι κι αλλιώς"), Sub() Answer(True))))
        _ask.Dock = DockStyle.None : _ask.AutoSize = True : _ask.AutoSizeMode = AutoSizeMode.GrowAndShrink
        _ask.BackColor = Ui.Panel : _ask.Padding = New Padding(Look.Px(Me, 22))
        Controls.Add(_ask) : PlaceAsk() : _ask.BringToFront()
        other.Select()
        Return _answer.Task
    End Function

    Private Sub Answer(play As Boolean)
        Dim p = _ask
        If p Is Nothing Then Return
        _ask = Nothing
        DebugLog.Write("player", If(play, "plays it anyway", "looks for another one"))
        If play Then
            Fakes.Trusted.Add(_rel.Title) : Controls.Remove(p) : BeginInvoke(Sub() p.Dispose())
        Else
            Fakes.Seen.Add(_rel.Title) : Refused = True
        End If
        _answer.TrySetResult(play)
        If Not play Then Close()
    End Sub

    Private Sub PlaceAsk()
        If _ask Is Nothing Then Return
        Dim s = _ask.GetPreferredSize(Size.Empty)
        _ask.Location = New Point(Math.Max(0, (ClientSize.Width - s.Width) \ 2), Math.Max(0, (ClientSize.Height - s.Height) \ 2))
    End Sub

    ''' <summary>The length is known only when the video opens.</summary>
    Private Async Sub AskShort()
        If _shortAsked OrElse _player Is Nothing OrElse _len <= 0 Then Return
        _shortAsked = True
        If Titles().Length = 0 Then Return
        _player.SetPause(True)
        Dim last = Math.Max(1, CInt(_len \ 60000))
        If Await AskFakeAsync(If(Minutes > 0, L($"It lasts {last} min, and the movie {Minutes} min.", $"Κρατάει {last} λεπτά, και η ταινία {Minutes} λεπτά."), L($"It lasts only {last} min.", $"Κρατάει μόνο {last} λεπτά."))) AndAlso Not _closing Then _player.SetPause(False)
    End Sub

    Friend Sub DemoFake()
        _file = "readme.mkv" : AskFakeAsync(FakeTexts.Explain("name"))
    End Sub
End Class

Public Module FakeTexts
    Public Function Explain(sign As String) As String
        Select Case sign
            Case "cinema" : Return L("Possibly fake: this film is not out for home viewing yet", "Ίσως ψεύτικο: η ταινία δεν έχει βγει ακόμα για το σπίτι")
            Case "small" : Return L("Possibly fake: too small for this quality", "Ίσως ψεύτικο: πολύ μικρό για αυτή την ποιότητα")
            Case "seen" : Return L("You found that this is not the movie", "Είδες ότι αυτό δεν είναι η ταινία")
            Case "name" : Return L("The name of the video has nothing to do with the title.", "Το όνομα του βίντεο δεν έχει σχέση με τον τίτλο.")
            Case "program" : Return L("This torrent also holds a program, and movies don't need one.", "Αυτό το torrent έχει μέσα και πρόγραμμα, και οι ταινίες δεν χρειάζονται.")
            Case Else : Return ""
        End Select
    End Function
End Module
