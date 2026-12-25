Imports System.IO
Imports System.Linq

''' <summary>
''' Where the video is written while one watches: the temp folder of Windows, or a folder that the person chose.
''' Everything stays in a folder of our own inside it, and only that is ever cleaned, so the person's files are safe.
''' </summary>
Public Module StreamFolder
    ''' <summary>The name of our own folder. Every copy of the app has another one.</summary>
    Public Property Name As String = "CineScout-stream"

    ''' <summary>Our folder inside the chosen one. Empty = the temp folder of Windows.</summary>
    Public Function Inside(chosen As String) As String
        Return Path.Combine(If(chosen = "", Path.GetTempPath(), chosen), Name)
    End Function

    ''' <summary>"" when a video can be written there, "fat" when the drive holds no large files, otherwise "write".</summary>
    Public Function Problem(chosen As String) As String
        Dim d = Inside(chosen)
        Try
            Dim root = Path.GetPathRoot(Path.GetFullPath(d))
            If root.Length >= 2 AndAlso root(1) = ":"c AndAlso New DriveInfo(root).DriveFormat.StartsWith("FAT", StringComparison.OrdinalIgnoreCase) Then Return "fat"
            ' A folder that is gone is not made again: its drive may be another one now.
            If chosen <> "" AndAlso Not Directory.Exists(chosen) Then Return "write"
            Directory.CreateDirectory(d)
            Dim f = Path.Combine(d, "test.tmp")
            File.WriteAllText(f, "x")
            File.Delete(f)
            Return ""
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
            Return "write"
        End Try
    End Function

    ''' <summary>The folder for the next video. When the chosen one can't be used, the temp folder takes its place.</summary>
    Public Function Ready(chosen As String) As (Folder As String, Instead As Boolean)
        If chosen <> "" AndAlso Problem(chosen) <> "" Then Return (Inside(""), True)
        Return (Inside(chosen), False)
    End Function

    ''' <summary>Free bytes on its drive, 0 = unknown.</summary>
    Public Function Free(folder As String) As Long
        Try
            Dim root = Path.GetPathRoot(Path.GetFullPath(folder))
            Return If(root.Length >= 2 AndAlso root(1) = ":"c, New DriveInfo(root).AvailableFreeSpace, 0L)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException
            Return 0
        End Try
    End Function

    ''' <summary>Removes what a crash left behind: only the names that the app gives, and the folder itself when nothing else is in it.</summary>
    Public Sub Clean(folder As String)
        Try
            If Not Directory.Exists(folder) Then Return
            For Each d In Directory.GetDirectories(folder)
                Dim n = Path.GetFileName(d)
                If n = "subs" OrElse (n.Length > 10 AndAlso n(0) = "w"c AndAlso n.Skip(1).All(AddressOf Char.IsAsciiDigit)) Then Directory.Delete(d, True)
            Next
            If Not Directory.EnumerateFileSystemEntries(folder).Any() Then Directory.Delete(folder)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub
End Module
