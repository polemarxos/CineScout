Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Text.Json.Serialization

''' <summary>A title that was started and not finished, or the next episode of a series.</summary>
Public Class ContinueEntry
    Public Property Item As New MediaItem
    Public Property At As Integer
    Public Property Length As Integer
    Public Property [When] As Date
    ''' <summary>The release that was playing, to go on with one press. Known only on this computer.</summary>
    Public Property Release As String = ""
    Public Property Magnet As String = ""
    Public Property Torrent As String = ""

    <JsonIgnore> Public ReadOnly Property HasTarget As Boolean
        Get
            Return Magnet <> "" OrElse Torrent <> ""
        End Get
    End Property
End Class

''' <summary>What was watched and where it stopped.</summary>
Public Class Library
    Private Const Most As Integer = 80
    Public ReadOnly Watched As HashSet(Of String)
    Public ReadOnly Positions As Dictionary(Of String, Integer)
    Public ReadOnly Entries As List(Of ContinueEntry)
    Private ReadOnly _torrents As String

    Public Sub New(watched As HashSet(Of String), positions As Dictionary(Of String, Integer), entries As List(Of ContinueEntry), torrents As String)
        Me.Watched = watched : Me.Positions = positions : Me.Entries = entries : _torrents = torrents
    End Sub

    Public Shared Function SeriesKey(it As MediaItem) As String
        Return If(it.ImdbId <> "", it.ImdbId, TextTools.Normalize(it.Title) & "|" & it.Year.ToString(CultureInfo.InvariantCulture)) & "|" & CInt(it.Kind)
    End Function

    Public Shared Function Copy(it As MediaItem, Optional season As Integer = -1, Optional episode As Integer = -1) As MediaItem
        Return New MediaItem With {.Title = it.Title, .AltTitle = it.AltTitle, .Year = it.Year, .Kind = it.Kind, .ImdbId = it.ImdbId,
            .Season = If(season < 0, it.Season, season), .Episode = If(episode < 0, it.Episode, episode)}
    End Function

    ''' <summary>Called when the player closes. Times in seconds. following is the next episode, if there is one.</summary>
    Public Sub Played(it As MediaItem, at As Integer, length As Integer, release As String, target As DownloadTarget, following As MediaItem, now As Date)
        If length <= 0 OrElse at <= 0 Then Return
        Dim k = it.Key(), old = Entries.FirstOrDefault(Function(e) e.Item.Key() = k)
        If at > length * 0.94 Then
            Watched.Add(k) : Positions.Remove(k) : Drop(old)
            If following IsNot Nothing AndAlso Not Watched.Contains(following.Key()) Then
                Drop(Entries.FirstOrDefault(Function(e) e.Item.Key() = following.Key()))
                Dim p = 0
                Positions.TryGetValue(following.Key(), p)
                Entries.Insert(0, New ContinueEntry With {.Item = Copy(following), .At = p, .[When] = now})
            End If
        ElseIf at < 60 Then
            Positions.Remove(k)
            If old IsNot Nothing Then old.At = 0
        Else
            Positions(k) = at
            Drop(old)
            Dim e As New ContinueEntry With {.Item = Copy(it), .At = at, .Length = length, .[When] = now, .Release = release}
            If target IsNot Nothing Then
                e.Magnet = target.Magnet
                If target.Magnet = "" AndAlso target.Data IsNot Nothing Then
                    Directory.CreateDirectory(_torrents)
                    e.Torrent = "c-" & Convert.ToHexString(Security.Cryptography.SHA256.HashData(target.Data)).Substring(0, 16).ToLowerInvariant() & "-" & it.Season & "-" & it.Episode & ".torrent"
                    File.WriteAllBytes(Path.Combine(_torrents, e.Torrent), target.Data)
                End If
            End If
            Entries.Insert(0, e)
        End If
        For Each x In Entries.OrderByDescending(Function(e) e.[When]).Skip(Most).ToArray()
            Drop(x)
        Next
    End Sub

    Private Sub Drop(e As ContinueEntry)
        If e Is Nothing Then Return
        Entries.Remove(e)
        If e.Torrent = "" Then Return
        Try
            File.Delete(Path.Combine(_torrents, e.Torrent))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    Public Function Target(e As ContinueEntry) As DownloadTarget
        If e.Magnet <> "" Then Return New DownloadTarget With {.Magnet = e.Magnet}
        Dim f = Path.Combine(_torrents, e.Torrent)
        Return If(e.Torrent <> "" AndAlso File.Exists(f), New DownloadTarget With {.Data = File.ReadAllBytes(f)}, Nothing)
    End Function

    ''' <summary>One line per film or series, the newest first.</summary>
    Public Function Latest() As List(Of ContinueEntry)
        Return Entries.OrderByDescending(Function(e) e.[When]).DistinctBy(Function(e) SeriesKey(e.Item)).ToList()
    End Function

    ''' <summary>Takes a title off "Continue watching". Minutes of a series' other episodes are forgotten too.</summary>
    Public Sub Forget(it As MediaItem)
        Dim s = SeriesKey(it)
        For Each e In Entries.Where(Function(x) SeriesKey(x.Item) = s).ToArray()
            Positions.Remove(e.Item.Key()) : Drop(e)
        Next
    End Sub

    ' ---- for the sync with the phone

    ''' <summary>Everything that both devices share, as short texts under fixed names. The phone app writes exactly the same.</summary>
    Public Function Snapshot(items As IEnumerable(Of MediaItem)) As Dictionary(Of String, String)
        Dim r As New Dictionary(Of String, String)
        For Each it In items
            r("L:" & it.Key()) = Pack(it)
        Next
        For Each k In Watched
            r("W:" & k) = "1"
        Next
        For Each e In Entries
            r("C:" & e.Item.Key()) = Pack(e.Item) & Sep & e.At.ToString(CultureInfo.InvariantCulture) & Sep & e.Length.ToString(CultureInfo.InvariantCulture)
        Next
        Return r
    End Function

    ''' <summary>Makes this device look like the table. items is changed in place, so that open titles stay open.</summary>
    Public Sub Apply(table As SyncTable, items As List(Of MediaItem))
        Dim have = items.Select(Function(i) i.Key()).ToHashSet()
        items.RemoveAll(Function(i) table.IsGone("L:" & i.Key()))
        Watched.RemoveWhere(Function(k) table.IsGone("W:" & k))
        For Each p In table.Entries.OrderBy(Function(x) x.Value.Time)
            If p.Value.Text = "" Then Continue For
            Dim k = p.Key.Substring(2)
            Select Case p.Key(0)
                Case "L"c
                    Dim it = Unpack(p.Value.Text)
                    If it IsNot Nothing AndAlso have.Add(k) Then items.Add(it)
                Case "W"c
                    Watched.Add(k)
            End Select
        Next
        For Each e In Entries.Where(Function(x) table.IsGone("C:" & x.Item.Key())).ToArray()
            Positions.Remove(e.Item.Key()) : Drop(e)
        Next
        For Each p In table.Entries.Where(Function(x) x.Key.StartsWith("C:", StringComparison.Ordinal) AndAlso x.Value.Text <> "")
            Dim it = Unpack(p.Value.Text), f = p.Value.Text.Split(Sep)
            Dim at, len As Integer
            If it Is Nothing OrElse f.Length < 9 OrElse Not Integer.TryParse(f(7), at) OrElse Not Integer.TryParse(f(8), len) Then Continue For
            Dim e = Entries.FirstOrDefault(Function(x) x.Item.Key() = it.Key())
            If e Is Nothing Then e = New ContinueEntry With {.Item = it} : Entries.Add(e)
            e.At = at : e.Length = len : e.[When] = DateTimeOffset.FromUnixTimeMilliseconds(p.Value.Time).UtcDateTime
            If at >= 60 Then Positions(it.Key()) = at Else Positions.Remove(it.Key())
        Next
    End Sub

    Private Shared ReadOnly Sep As Char = ChrW(&H1F)

    Public Shared Function Pack(it As MediaItem) As String
        Dim c = Function(s As String) String.Concat(s.Where(Function(x) Not Char.IsControl(x)))
        Return String.Join(Sep, c(it.Title), c(it.AltTitle), it.Year.ToString(CultureInfo.InvariantCulture), CInt(it.Kind).ToString(CultureInfo.InvariantCulture), c(it.ImdbId), it.Season.ToString(CultureInfo.InvariantCulture), it.Episode.ToString(CultureInfo.InvariantCulture))
    End Function

    Public Shared Function Unpack(s As String) As MediaItem
        Dim f = s.Split(Sep)
        Dim year, kind, season, episode As Integer
        If f.Length < 7 OrElse f(0) = "" OrElse Not Integer.TryParse(f(2), year) OrElse Not Integer.TryParse(f(3), kind) OrElse Not Integer.TryParse(f(5), season) OrElse Not Integer.TryParse(f(6), episode) Then Return Nothing
        Return New MediaItem With {.Title = f(0), .AltTitle = f(1), .Year = year, .Kind = If(kind = 1, MediaKind.Series, MediaKind.Movie), .ImdbId = f(4), .Season = season, .Episode = episode}
    End Function
End Class

''' <summary>Which release to take when the app chooses by itself.</summary>
Public Module Chooser
    Private ReadOnly ReOne As New Text.RegularExpressions.Regex("\bs\d{1,2}\s?e\d{1,3}\b|\b\d{1,2}x\d{2,3}\b")

    ''' <summary>A release of a whole season names no episode.</summary>
    Public Function IsPack(title As String) As Boolean
        Return Not ReOne.IsMatch(TextTools.Normalize(title))
    End Function

    ''' <summary>The first good one of a ranked list: surely the right title, with people who share it, not filmed in a cinema.</summary>
    Public Function Best(list As IEnumerable(Of Release), pack As Boolean) As Release
        Return list.FirstOrDefault(Function(r) r.Match = 2 AndAlso r.Protocol = "torrent" AndAlso r.Seeders > 0 AndAlso Not r.IsCam AndAlso IsPack(r.Title) = pack)
    End Function
End Module

''' <summary>New episodes of the series that the user follows.</summary>
Public Module EpisodeAlerts
    Public Function Code(e As EpisodeInfo) As String
        Return e.Season.ToString(CultureInfo.InvariantCulture) & "|" & e.Number.ToString(CultureInfo.InvariantCulture)
    End Function

    ''' <summary>The newest episode on the air, Nothing when none is known.</summary>
    Public Function Newest(all As IEnumerable(Of EpisodeInfo), now As Date) As EpisodeInfo
        Return all.Where(Function(e) e.Season > 0 AndAlso e.Aired.HasValue AndAlso e.Aired.Value <= now).OrderBy(Function(e) e.Season).ThenBy(Function(e) e.Number).LastOrDefault()
    End Function

    ''' <summary>True when the newest one is later than the last one told. The first time nothing is told.</summary>
    Public Function IsNews(newest As EpisodeInfo, told As String) As Boolean
        If newest Is Nothing OrElse told = "" Then Return False
        Dim p = told.Split("|"c), s, n As Integer
        If p.Length <> 2 OrElse Not Integer.TryParse(p(0), s) OrElse Not Integer.TryParse(p(1), n) Then Return False
        Return newest.Season > s OrElse (newest.Season = s AndAlso newest.Number > n)
    End Function
End Module
