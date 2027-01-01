Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Text.Json.Nodes
Imports System.Text.RegularExpressions

''' <summary>
''' Signs in the list that a torrent may not be the movie. They are hints and not proof, so nothing is hidden or blocked. What the torrent
''' itself shows (the name of the video, programs, the length) is looked at by the engine. The phone app has the same rules.
''' </summary>
Public Module Fakes
    ''' <summary>Torrents that the person looked at and found to be something else, by their title, until CineScout closes.</summary>
    Public ReadOnly Seen As New HashSet(Of String)()
    ''' <summary>Torrents that the person wants to play all the same.</summary>
    Public ReadOnly Trusted As New HashSet(Of String)()

    ''' <summary>"cinema" = a copy that can't exist yet, "small" = too few bytes for the quality in its name, "" = no sign.</summary>
    Public Function Sign(r As Release, series As Boolean, minutes As Integer, onlyCinema As Boolean) As String
        If series Then Return ""
        If onlyCinema AndAlso Not r.IsCam Then Return "cinema"
        ' Megabytes for each minute that even the smallest real copies have.
        Dim least = If(r.Resolution = 2160, 12, If(r.Resolution = 1080, 5, If(r.Resolution = 720, 2.5, 0)))
        If r.Size > 0 AndAlso r.Size / 1048576.0 < least * If(minutes > 0, minutes, 80) Then Return "small"
        Return ""
    End Function

    ''' <summary>"153 min", "2h 33min" and "2h" in minutes, 0 = not known.</summary>
    Public Function Minutes(runtime As String) As Integer
        Dim m = Regex.Match(If(runtime, ""), "^\s*(?:(\d{1,2})\s*h\D*)?(?:(\d{1,3})\s*(?:m|$))?", RegexOptions.IgnoreCase)
        Dim n = Function(g As Group) If(g.Success, Integer.Parse(g.Value), 0)
        Return n(m.Groups(1)) * 60 + n(m.Groups(2))
    End Function

    ''' <summary>From TMDB: the film is in cinemas or not even there yet, and nobody can have it at home.</summary>
    Public Function OnlyInCinemas(movie As JsonNode, today As Date) As Boolean
        Dim list = Function(n As JsonNode) If(TryCast(n, JsonArray), New JsonArray()).Where(Function(x) x IsNot Nothing)
        Dim cinema = Date.MaxValue
        For Each country In list(movie?("release_dates")?("results"))
            For Each x In list(country("release_dates"))
                Dim d As Date, t = x("type")?.ToString(), s = If(x("release_date")?.ToString(), "")
                If s.Length < 10 OrElse Not Date.TryParseExact(s.Substring(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, d) Then Continue For
                If (t = "4" OrElse t = "5" OrElse t = "6") AndAlso d <= today.AddDays(1) Then Return False
                If (t = "2" OrElse t = "3") AndAlso d < cinema Then cinema = d
            Next
        Next
        Dim services = TryCast(movie?("watch/providers")?("results"), JsonObject)
        If services IsNot Nothing AndAlso services.Any(Function(c) TypeOf c.Value Is JsonObject AndAlso c.Value.AsObject().Any(Function(k) TypeOf k.Value Is JsonArray AndAlso k.Value.AsArray().Count > 0)) Then Return False
        ' After some months a missing date says more about the list than about the film.
        Return cinema <> Date.MaxValue AndAlso cinema > today.AddDays(-120)
    End Function
End Module
