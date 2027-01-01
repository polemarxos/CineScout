Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Net.Http
Imports System.Text.Json.Serialization
Imports System.Threading
Imports System.Threading.Tasks

Public Enum DownloadState
    Waiting
    Finding
    Loading
    Paused
    Done
    Failed
End Enum

''' <summary>One video that is kept on the disk, with its subtitles next to it.</summary>
Public Class DownloadItem
    Public Property Id As String = ""
    Public Property Item As New MediaItem
    Public Property Release As String = ""
    Public Property Magnet As String = ""
    Public Property Folder As String = ""
    Public Property Name As String = ""
    Public Property State As DownloadState = DownloadState.Waiting
    Public Property ErrorCode As String = ""
    Public Property ErrorText As String = ""
    Public Property File As String = ""
    Public Property Size As Long
    Public Property Have As Long
    Public Property Subtitles As New List(Of String)
    ''' <summary>0 = not looked for yet; at 6 the app stops trying.</summary>
    Public Property SubtitleTries As Integer
    <JsonIgnore> Public Property Speed As Long
    <JsonIgnore> Public Property Peers As Integer
    ''' <summary>The address under which the other people of this torrent see this computer, how many of them said so, and any other address that several said.</summary>
    <JsonIgnore> Public Property Seen As String = ""
    <JsonIgnore> Public Property SeenBy As Integer
    <JsonIgnore> Public Property SeenElse As String = ""
    <JsonIgnore> Public Property NextTry As Date
    ''' <summary>Why the video may not be the movie: name, program or empty.</summary>
    Public Property Odd As String = ""

    <JsonIgnore> Public ReadOnly Property Active As Boolean
        Get
            Return State <= DownloadState.Loading
        End Get
    End Property

    <JsonIgnore> Public ReadOnly Property Percent As Integer
        Get
            Return If(State = DownloadState.Done, 100, If(Size > 0, CInt(Math.Min(99, Have * 100 \ Size)), 0))
        End Get
    End Property
End Class

''' <summary>
''' Keeps the list of downloads and the engine in step. The engine may end or change network at any time;
''' whatever is not finished is simply given to it again and goes on from the parts on the disk.
''' </summary>
Public Class DownloadManager
    Public Const AtOnce As Integer = 2
    Private ReadOnly _torrents As String
    Private _busy As Boolean
    Private _stopped As Boolean
    Public ReadOnly Items As List(Of DownloadItem)
    ''' <summary>Something worth saving changed.</summary>
    Public Event Changed()
    Public Event Finished(d As DownloadItem)

    Public Sub New(items As List(Of DownloadItem), torrents As String)
        Me.Items = items : _torrents = torrents
    End Sub

    Public ReadOnly Property ActiveCount As Integer
        Get
            Return Items.Where(Function(d) d.Active).Count()
        End Get
    End Property

    Public Shared Function CleanName(s As String) As String
        Dim bad = Path.GetInvalidFileNameChars().Concat("<>:""/\|?*").ToHashSet()
        Dim n = String.Join(" ", String.Concat(s.Select(Function(c) If(bad.Contains(c) OrElse Char.IsControl(c), " "c, c))).Split(" "c, StringSplitOptions.RemoveEmptyEntries))
        If n.Length > 120 Then n = n.Substring(0, 120)
        n = n.Trim(" "c, "."c)
        If n = "" OrElse Text.RegularExpressions.Regex.IsMatch(n, "^(con|prn|aux|nul|com\d|lpt\d)$", Text.RegularExpressions.RegexOptions.IgnoreCase) Then n = "Video " & n
        Return n.Trim()
    End Function

    ''' <summary>Films go straight in the folder, episodes in a folder of their series.</summary>
    Public Function Add(it As MediaItem, release As String, target As DownloadTarget, root As String) As DownloadItem
        Dim d As New DownloadItem With {
            .Id = Convert.ToHexString(Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant(),
            .Item = New MediaItem With {.Title = it.Title, .AltTitle = it.AltTitle, .Year = it.Year, .Kind = it.Kind, .ImdbId = it.ImdbId, .Season = it.Season, .Episode = it.Episode},
            .Release = release, .Magnet = target.Magnet, .Folder = root,
            .Name = CleanName(If(it.Kind = MediaKind.Series, (it.Title & " " & it.EpisodeCode()).Trim(), it.Display()))}
        If it.Kind = MediaKind.Series Then d.Folder = Path.Combine(root, CleanName(it.Title))
        If target.Magnet = "" Then
            Directory.CreateDirectory(_torrents)
            File.WriteAllBytes(TorrentFile(d), target.Data)
        End If
        Items.Insert(0, d)
        RaiseEvent Changed()
        Return d
    End Function

    Private Function TorrentFile(d As DownloadItem) As String
        Return Path.Combine(_torrents, d.Id & ".torrent")
    End Function

    Public Function Find(it As MediaItem) As DownloadItem
        Dim k = it.Key()
        Return Items.FirstOrDefault(Function(d) d.Item.Key() = k AndAlso (d.Active OrElse d.State = DownloadState.Paused OrElse (d.State = DownloadState.Done AndAlso File.Exists(d.File))))
    End Function

    Public Async Function PauseAsync(d As DownloadItem) As Task
        If Not d.Active Then Return
        d.State = DownloadState.Paused : d.Speed = 0 : d.Peers = 0 : d.Seen = "" : d.SeenElse = ""
        RaiseEvent Changed()
        Await NetEngine.DropAsync(d.Id, "").ConfigureAwait(False)
    End Function

    Public Sub [Resume](d As DownloadItem)
        If d.State <> DownloadState.Paused AndAlso d.State <> DownloadState.Failed Then Return
        d.State = DownloadState.Waiting : d.ErrorCode = "" : d.ErrorText = ""
        RaiseEvent Changed()
    End Sub

    ''' <summary>Parts are deleted. A finished video stays unless asked otherwise.</summary>
    Public Async Function RemoveAsync(d As DownloadItem, files As Boolean) As Task
        Items.Remove(d)
        Await NetEngine.DropAsync(d.Id, If(d.State = DownloadState.Done, "", d.Folder))
        Try
            If d.State <> DownloadState.Done AndAlso Directory.Exists(Parts(d)) Then Directory.Delete(Parts(d), True)
            If files AndAlso d.State = DownloadState.Done Then
                For Each f In d.Subtitles.Append(d.File)
                    If f <> "" AndAlso File.Exists(f) Then File.Delete(f)
                Next
            End If
            If File.Exists(TorrentFile(d)) Then File.Delete(TorrentFile(d))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
        RaiseEvent Changed()
    End Function

    Public Shared Function Parts(d As DownloadItem) As String
        Return Path.Combine(d.Folder, ".cinescout-" & d.Id)
    End Function

    ''' <summary>For an engine that goes on after the app closes: the downloads wait for the next time.</summary>
    Public Async Function StopAsync() As Task
        _stopped = True
        For Each d In Items.Where(Function(x) x.Active).ToArray()
            Await NetEngine.DropAsync(d.Id, "").ConfigureAwait(False)
        Next
    End Function

    ''' <summary>Called once a second.</summary>
    Public Async Function TickAsync() As Task
        If _busy OrElse _stopped Then Return
        _busy = True
        Try
            Await SubtitlesAsync()
            If ActiveCount = 0 Then Return
            If Not NetEngine.Running Then
                For Each d In Items
                    d.Speed = 0 : d.Peers = 0 : d.Seen = "" : d.SeenElse = ""
                Next
                Return
            End If
            Dim jobs = Await NetEngine.JobsAsync()
            Dim room = AtOnce
            ' The oldest first; new ones are put on top of the list.
            For Each d In Items.Where(Function(x) x.Active).Reverse().ToArray()
                If room = 0 Then d.State = DownloadState.Waiting : Continue For
                Dim j As EngineJob = Nothing
                If jobs.TryGetValue(d.Id, j) Then
                    d.Size = If(j.Size > 0, j.Size, d.Size) : d.Have = Math.Max(j.Have, If(j.State = "finding", d.Have, 0)) : d.Speed = j.Speed : d.Peers = j.Peers
                    d.Seen = j.Seen : d.SeenBy = j.SeenBy : d.SeenElse = j.SeenElse : d.Odd = j.Odd
                    Select Case j.State
                        Case "done"
                            d.State = DownloadState.Done : d.File = j.File
                            TakeSubs(d, j.Subs)
                            Await NetEngine.DropAsync(d.Id, "")
                            If File.Exists(TorrentFile(d)) Then File.Delete(TorrentFile(d))
                            RaiseEvent Changed()
                            RaiseEvent Finished(d)
                        Case "error"
                            d.State = DownloadState.Failed : d.ErrorCode = j.ErrorCode : d.ErrorText = j.Detail
                            Await NetEngine.DropAsync(d.Id, "")
                            RaiseEvent Changed()
                        Case Else
                            Dim now = If(j.State = "loading", DownloadState.Loading, DownloadState.Finding)
                            If d.State <> now Then d.State = now : RaiseEvent Changed()
                            room -= 1
                    End Select
                Else
                    Dim t As New DownloadTarget With {.Magnet = d.Magnet}
                    If d.Magnet = "" Then t.Data = Await File.ReadAllBytesAsync(TorrentFile(d))
                    If Not d.Active Then Continue For ' paused or removed meanwhile
                    Await NetEngine.AddAsync(d, t, Free(d))
                    d.State = DownloadState.Finding
                    HideParts(d)
                    room -= 1
                End If
            Next
        Catch ex As Exception When TypeOf ex Is NetException OrElse TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException
            ' The engine is starting again; the next tick tries once more.
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Dim d = Items.LastOrDefault(Function(x) x.Active)
            If d IsNot Nothing Then d.State = DownloadState.Failed : d.ErrorCode = "disk" : d.ErrorText = ex.Message : RaiseEvent Changed()
        Finally
            _busy = False
        End Try
    End Function

    ''' <summary>Subtitles that came with the torrent. They are written again so that every player reads the letters.</summary>
    Private Shared Sub TakeSubs(d As DownloadItem, files As List(Of String))
        For Each f In files.Where(Function(x) Not d.Subtitles.Contains(x))
            Try
                File.WriteAllText(f, SubSources.Open(File.ReadAllBytes(f), Path.GetExtension(f), 0, 0).Text, New Text.UTF8Encoding(True))
                d.Subtitles.Add(f)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            End Try
        Next
    End Sub

    Private Shared Sub HideParts(d As DownloadItem)
        Try
            If OperatingSystem.IsWindows() Then Directory.CreateDirectory(Parts(d)).Attributes = FileAttributes.Directory Or FileAttributes.Hidden
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    Private Shared Function Free(d As DownloadItem) As Long
        Try
            Dim root = Path.GetPathRoot(Path.GetFullPath(d.Folder))
            If Directory.Exists(Parts(d)) OrElse root.StartsWith("\\", StringComparison.Ordinal) Then Return 0
            Return New DriveInfo(root).AvailableFreeSpace
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is UnauthorizedAccessException
            Return 0
        End Try
    End Function

    ''' <summary>In the wanted languages, named like the video, so that every player and TV finds them.</summary>
    Private Async Function SubtitlesAsync() As Task
        Dim d = Items.FirstOrDefault(Function(x) x.State = DownloadState.Done AndAlso x.SubtitleTries < 6 AndAlso x.NextTry < Date.Now)
        If d Is Nothing Then Return
        Try
            If Not File.Exists(d.File) Then d.SubtitleTries = 6 : Return
            Using cts As New CancellationTokenSource(45000)
                Dim name = Function(lang As String) Path.Combine(Path.GetDirectoryName(d.File), Path.GetFileNameWithoutExtension(d.File) & "." & Languages.Ext(lang))
                Dim failed As Exception = Nothing
                Dim missing = Catalog.SubtitleLanguages.Where(Function(l) Not d.Subtitles.Any(Function(f) f.StartsWith(name(l) & ".", StringComparison.OrdinalIgnoreCase))).ToList()
                Dim all = If(missing.Count = 0, New List(Of SubtitleTrack), Await Catalog.SubtitlesAsync(d.Item, d.Release, cts.Token))
                For Each lang In missing
                    If File.Exists(name(lang) & ".srt") Then d.Subtitles.Add(name(lang) & ".srt") : Continue For
                    ' A broken file of one site is no reason to go without: the next best is tried.
                    Dim problem As Exception = Nothing
                    For Each s In all.Where(Function(x) x.Language = lang).Take(3)
                        Try
                            d.Subtitles.Add(Await Catalog.SaveSubtitleAsync(s, name(lang), cts.Token))
                            problem = Nothing
                            Exit For
                        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is HttpRequestException
                            problem = ex
                        End Try
                    Next
                    If problem IsNot Nothing Then failed = problem
                Next
                ' They exist but did not come: asked for again later.
                If failed IsNot Nothing Then Throw New IOException(failed.Message, failed)
                d.SubtitleTries = 6
            End Using
        Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is Text.Json.JsonException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            d.SubtitleTries += 1 : d.NextTry = Date.Now.AddSeconds(20 * d.SubtitleTries)
        End Try
        RaiseEvent Changed()
    End Function
End Class
