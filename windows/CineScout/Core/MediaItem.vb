Imports System.Collections.Generic
Imports System.Globalization
Imports System.Text

Public Enum MediaKind
    Movie
    Series
End Enum

Public Enum ItemStatus
    Waiting
    Found
    NotFound
    Sent
    Failed
    Ready
End Enum

''' <summary>One line of the user's list.</summary>
Public Class MediaItem
    Public Property Title As String = ""
    Public Property AltTitle As String = ""
    Public Property Year As Integer
    Public Property Kind As MediaKind = MediaKind.Movie
    Public Property ImdbId As String = ""
    Public Property Season As Integer
    Public Property Episode As Integer
    Public Property Status As ItemStatus = ItemStatus.Waiting

    Public Function Key() As String
        Dim id = If(ImdbId <> "", ImdbId, TextTools.Normalize(Title) & "|" & Year.ToString(CultureInfo.InvariantCulture))
        Return $"{id}|{CInt(Kind)}|{Season}|{Episode}"
    End Function

    Public Function EpisodeCode() As String
        If Season <= 0 Then Return ""
        Return "S" & Season.ToString("00", CultureInfo.InvariantCulture) &
            If(Episode > 0, "E" & Episode.ToString("00", CultureInfo.InvariantCulture), "")
    End Function

    Public Function Display() As String
        Dim s = Title
        If Year > 0 Then s &= $" ({Year})"
        If Season > 0 Then s &= " " & EpisodeCode()
        Return s
    End Function
End Class

Public Module TextTools
    ''' <summary>Lower case, no accents, no punctuation. Apostrophes vanish, everything else becomes a space.</summary>
    Public Function Normalize(s As String) As String
        Dim sb As New StringBuilder()
        For Each c In If(s, "").Replace("&", " and ").Normalize(NormalizationForm.FormD)
            If CharUnicodeInfo.GetUnicodeCategory(c) = UnicodeCategory.NonSpacingMark Then Continue For
            If c = "'"c OrElse c = ChrW(&H2019) OrElse c = "`"c Then Continue For
            If Char.IsLetterOrDigit(c) Then
                Dim l = Char.ToLowerInvariant(c)
                sb.Append(If(l = "ς"c, "σ"c, l))
            Else
                sb.Append(" "c)
            End If
        Next
        Return String.Join(" ", sb.ToString().Split(New Char() {" "c}, StringSplitOptions.RemoveEmptyEntries))
    End Function

    Public Function FormatSize(bytes As Long) As String
        If bytes <= 0 Then Return "–"
        Dim v = CDbl(bytes)
        Dim units = {"B", "KB", "MB", "GB", "TB"}
        Dim i = 0
        While v >= 1024 AndAlso i < units.Length - 1
            v /= 1024 : i += 1
        End While
        Return v.ToString(If(i >= 3, "0.0", "0"), CultureInfo.InvariantCulture) & " " & units(i)
    End Function
End Module
