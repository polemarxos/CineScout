Imports System.Text.Json
Imports System.Text.Json.Serialization

''' <summary>Everything the app remembers. It lives in "data" next to the exe, so the whole folder is portable.</summary>
Public Class Settings
    Public Property Url As String = ""
    Public Property ApiKey As String = ""
    Public Property UsePortable As Boolean = False
    Public Property StartServer As Boolean = True
    Public Property KeepServer As Boolean = False
    Public Property Language As String = ""
    Public Property Quality As Integer = 1080
    Public Property AutoSubtitles As Boolean = True
    Public Property StreamNoticeSeen As Boolean = False
    Public Property TermsSeen As Boolean
    Public Property Discover As Boolean = True
    Public Property Watched As New HashSet(Of String)
    Public Property Positions As New Dictionary(Of String, Integer)
    Public Property Net As NetMode = NetMode.Direct
    Public Property NetCard As String = ""
    Public Property WireGuard As String = ""
    Public Property NetToken As String = ""
    Public Property NetProxyPort As Integer
    Public Property NetLeft As String = ""
    Public Property ProxySet As Boolean
    ''' <summary>The sign-in of the portable Prowlarr. It opens no more than the API key above.</summary>
    Public Property SrvUser As String = ""
    Public Property SrvPass As String = ""
    ''' <summary>Prowlarr's own network: -1 = the same as the app, otherwise a NetMode.</summary>
    Public Property SrvNet As Integer = -1
    Public Property SrvCard As String = ""
    Public Property SrvWireGuard As String = ""
    Public Property SrvProxyPort As Integer
    Public Property SrvLeft As String = ""
    ''' <summary>When a new Prowlarr was last looked for, and the version that did not start here.</summary>
    Public Property SrvLook As Date
    Public Property SrvBad As String = ""
    ''' <summary>0 = no, 1 = after signing in to Windows, 2 = when the computer turns on.</summary>
    Public Property WithWindows As Integer
    ''' <summary>Prowlarr starts after signing in to Windows and goes on without CineScout.</summary>
    Public Property ServerAlone As Boolean
    <Text.Json.Serialization.JsonIgnore>
    Public ReadOnly Property KeepsServer As Boolean
        Get
            Return KeepServer OrElse ServerAlone
        End Get
    End Property
    ''' <summary>No main window, only Prowlarr and what the phone needs.</summary>
    Public Property ServerOnly As Boolean
    Public Property TraySeen As Boolean
    ''' <summary>The address of this computer from outside the home, as typed. Empty = Tailscale, when it is there.</summary>
    Public Property Outside As String = ""
    ''' <summary>The person's own free key of themoviedb.org: more pictures, reviews, Greek texts.</summary>
    Public Property TmdbKey As String = ""
    ''' <summary>The person's own free key of subdl.com: a second place for subtitles.</summary>
    Public Property SubdlKey As String = ""
    Public Property DownloadFolder As String = ""
    ' <summary>Where the video is written while one watches. Empty = the temp folder of Windows.</summary>
    Public Property StreamIn As String = ""
    Public Property Downloads As New List(Of DownloadItem)
    Public Property Continues As New List(Of ContinueEntry)
    Public Property SubFirst As String = "ell"
    Public Property SubSecond As String = "eng"
    Public Property SubSize As Integer = 1
    Public Property SubColor As Integer = 0
    Public Property SubBox As Boolean = False
    Public Property Alerts As Boolean = True
    ' <summary>"Remove blank movies": titles that nobody has a poster for are left out of Discover.</summary>
    Public Property HideBlank As Boolean = True
    ' <summary>New versions come and are installed by themselves.</summary>
    Public Property AutoUpdate As Boolean = True
    Public Property Told As New Dictionary(Of String, String)
    Public Property SyncOn As Boolean = False
    Public Property SyncKey As String = ""
    Public Property SyncPort As Integer
    Public Property LastSync As Date
    Public Property LanOn As Boolean = True
    Public Property FirewallAsked As Boolean = False
    Public Property DebugLog As Boolean = True
    Public Property Items As New List(Of MediaItem)

    Public Shared ReadOnly SubColors As Color() = {Color.White, Color.FromArgb(255, 225, 60), Color.FromArgb(170, 240, 170), Color.FromArgb(160, 215, 255)}

    Public Function Languages() As String()
        Return {SubFirst, SubSecond}.Where(Function(x) x <> "").Distinct().ToArray()
    End Function

    Private Shared ReadOnly Opt As New JsonSerializerOptions With {.WriteIndented = True}

    Public Shared ReadOnly Property DataDir As String
        Get
            Return Path.Combine(AppContext.BaseDirectory, "data")
        End Get
    End Property

    Private Shared ReadOnly Property FilePath As String
        Get
            Return Path.Combine(DataDir, "cinescout.json")
        End Get
    End Property

    Public Shared Function Load() As Settings
        For Each f In {FilePath, FilePath & ".bak"}
            Try
                If File.Exists(f) Then Return If(JsonSerializer.Deserialize(Of Settings)(File.ReadAllText(f), Opt), New Settings())
            Catch ex As Exception When TypeOf ex Is JsonException OrElse TypeOf ex Is IOException
            End Try
        Next
        Return New Settings()
    End Function

    Public Function ToJson() As String
        Return JsonSerializer.Serialize(Me, Opt)
    End Function

    Public Sub Save()
        Directory.CreateDirectory(DataDir)
        Dim tmp = FilePath & ".tmp"
        File.WriteAllText(tmp, ToJson())
        If File.Exists(FilePath) Then File.Replace(tmp, FilePath, FilePath & ".bak") Else File.Move(tmp, FilePath)
    End Sub
End Class
