Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Text

''' <summary>One zip with everything that a computer needs to be only the server: programs, Prowlarr with its settings, and the choices made here.</summary>
Public Module ServerPackage
    Public Const Folder As String = "CineScout-Server"

    ''' <summary>What stays out: the player, private data of this computer, and leftovers.</summary>
    Public Function Belongs(relative As String) As Boolean
        Dim p = relative.Replace("\"c, "/"c)
        If {"data/", "libvlc/", "tools/Prowlarr-data/", "tools/Prowlarr.old/", "tools/Prowlarr.new/", "shots/"}.Any(Function(x) p.StartsWith(x, StringComparison.OrdinalIgnoreCase)) Then Return False
        Return Not {".zip", ".part", ".new", ".log", ".pdb"}.Any(Function(x) p.EndsWith(x, StringComparison.OrdinalIgnoreCase))
    End Function

    Public Sub Save(target As String, base As String, server As PortableServer, settings As String, readMe As String, progress As IProgress(Of Double))
        Dim half = target & ".part", backup = Path.Combine(Path.GetTempPath(), "cinescout-" & Guid.NewGuid().ToString("N") & ".zip")
        Try
            server.SaveBackup(backup)
            Dim files = Directory.GetFiles(base, "*", SearchOption.AllDirectories).Select(Function(f) Path.GetRelativePath(base, f)).Where(AddressOf Belongs).ToList(), n = 0
            If Not files.Any(Function(f) f.StartsWith(Path.Combine("tools", "Prowlarr") & Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) Then Throw New IOException("Prowlarr")
            File.Delete(half)
            Using z = ZipFile.Open(half, ZipArchiveMode.Create), b = ZipFile.OpenRead(backup)
                For Each f In files
                    z.CreateEntryFromFile(Path.Combine(base, f), Folder & "/" & f.Replace("\"c, "/"c), CompressionLevel.Fastest)
                    n += 1 : progress?.Report(n / files.Count)
                Next
                For Each e In b.Entries
                    Using src = e.Open(), dst = z.CreateEntry(Folder & "/tools/Prowlarr-data/" & e.Name).Open()
                        src.CopyTo(dst)
                    End Using
                Next
                For Each t In {("data/cinescout.json", settings), ("README.txt", readMe.ReplaceLineEndings(vbCrLf))}
                    Using w As New StreamWriter(z.CreateEntry(Folder & "/" & t.Item1).Open(), New UTF8Encoding(t.Item1 = "README.txt"))
                        w.Write(t.Item2)
                    End Using
                Next
            End Using
            File.Move(half, target, True)
        Finally
            File.Delete(backup)
            If File.Exists(half) Then File.Delete(half)
        End Try
    End Sub
End Module
