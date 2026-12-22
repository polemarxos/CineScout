Imports System.Collections.Generic
Imports System.Linq
Imports System.Text.RegularExpressions

''' <summary>A search result from Prowlarr.</summary>
Public Class Release
    Public Property Guid As String = ""
    Public Property IndexerId As Integer
    Public Property Indexer As String = ""
    Public Property Title As String = ""
    Public Property Size As Long
    Public Property Seeders As Integer
    Public Property Leechers As Integer
    Public Property AgeDays As Integer
    Public Property Protocol As String = "torrent"
    Public Property DownloadUrl As String = ""
    Public Property MagnetUrl As String = ""
    Public Property InfoUrl As String = ""
    ''' <summary>2 = surely the title of the list, 1 = maybe, 0 = something else.</summary>
    Public Property Match As Integer

    Private Shared ReadOnly ReRes As New Regex("\b(2160|1080|720|576|480)[pi]\b|\b(4k|uhd)\b", RegexOptions.IgnoreCase)
    Private Shared ReadOnly ReCam As New Regex("\b(cam|camrip|hdcam|ts|hdts|telesync|telecine|hdtc)\b", RegexOptions.IgnoreCase)

    Public ReadOnly Property Resolution As Integer
        Get
            Dim m = ReRes.Match(Title)
            If Not m.Success Then Return 0
            Return If(m.Groups(1).Success, Integer.Parse(m.Groups(1).Value), 2160)
        End Get
    End Property

    Public ReadOnly Property IsCam As Boolean
        Get
            Return ReCam.IsMatch(Title)
        End Get
    End Property

    Public ReadOnly Property Quality As String
        Get
            If IsCam Then Return "CAM"
            Return If(Resolution = 0, "?", If(Resolution = 2160, "4K", Resolution & "p"))
        End Get
    End Property
End Class

Public Module Matcher
    Private ReadOnly ReYear As New Regex("\b((?:19|20)\d\d)\b")
    Private ReadOnly ReEp As New Regex("\bs(\d{1,2})\s?(?:e(\d{1,3}))?(?:\s?(?:e|s)?(\d{1,3}))?\b")
    Private ReadOnly ReEpX As New Regex("\b(\d{1,2})x(\d{2,3})\b")
    Private ReadOnly ReSeason As New Regex("\bseason (\d{1,2})\b")
    ''' <summary>Words that end the title part of a release name.</summary>
    Private ReadOnly ReStop As New Regex("^(?:(?:19|20)\d\d|s\d{1,2}(?:e\d{1,3})?|\d{1,2}x\d{2,3}|season|complete|\d{3,4}[pi]|4k|uhd|bluray|blu|brrip|bdrip|webrip|web|webdl|hdtv|dvdrip|dvd|remastered|extended|unrated|directors|multi|x26[45]|h26[45]|hevc|proper|repack|imax|remux|cam|hdcam|ts|hdts|xvid)$")

    Public Function Score(item As MediaItem, releaseTitle As String) As Integer
        Dim r = TextTools.Normalize(releaseTitle)
        Dim best = 0
        For Each t In {item.Title, item.AltTitle}
            Dim n = TextTools.Normalize(t)
            If n = "" Then Continue For
            If r = n Then best = Math.Max(best, 1) : Continue For
            If Not r.StartsWith(n & " ", StringComparison.Ordinal) Then Continue For
            Dim rest = r.Substring(n.Length + 1)
            Dim exact = ReStop.IsMatch(rest.Split(" "c)(0))
            If item.Kind = MediaKind.Movie Then
                If ReEp.IsMatch(rest) AndAlso item.Year = 0 Then best = Math.Max(best, If(exact, 1, 0)) : Continue For
                Dim ys = ReYear.Matches(rest).Select(Function(m) Integer.Parse(m.Value)).ToList()
                If item.Year = 0 OrElse ys.Count = 0 Then
                    best = Math.Max(best, If(exact, If(item.Year = 0, 2, 1), 0))
                ElseIf ys.Any(Function(y) Math.Abs(y - item.Year) <= 1) Then
                    best = Math.Max(best, If(exact, 2, 1))
                End If
            Else
                If Not exact Then best = Math.Max(best, If(EpisodeFits(item, rest), 1, 0)) : Continue For
                best = Math.Max(best, If(EpisodeFits(item, rest), 2, 0))
            End If
        Next
        Return best
    End Function

    Private Function EpisodeFits(item As MediaItem, rest As String) As Boolean
        If item.Season <= 0 Then Return True
        Dim m = ReEpX.Match(rest)
        If m.Success Then
            Return Integer.Parse(m.Groups(1).Value) = item.Season AndAlso
                (item.Episode <= 0 OrElse Integer.Parse(m.Groups(2).Value) = item.Episode)
        End If
        m = ReEp.Match(rest)
        If m.Success Then
            If Integer.Parse(m.Groups(1).Value) <> item.Season Then Return False
            Return item.Episode <= 0 OrElse Not m.Groups(2).Success OrElse Integer.Parse(m.Groups(2).Value) = item.Episode
        End If
        m = ReSeason.Match(rest)
        Return m.Success AndAlso Integer.Parse(m.Groups(1).Value) = item.Season
    End Function

    ''' <summary>Orders results: right title first, then the wanted quality, then seeders.</summary>
    Public Function Rank(r As Release, preferred As Integer) As Double
        Dim s = r.Match * 10000.0
        Dim steps = {0, 480, 576, 720, 1080, 2160}
        Dim i = Array.IndexOf(steps, r.Resolution)
        If preferred > 0 Then
            s += 600 - Math.Abs(Array.IndexOf(steps, preferred) - i) * 150
        Else
            s += i * 60
        End If
        If r.IsCam Then s -= 1500
        If r.Protocol = "torrent" Then
            If r.Seeders <= 0 Then s -= 1200 Else s += Math.Min(200, Math.Log2(1 + r.Seeders) * 20)
        End If
        Return s
    End Function
End Module
