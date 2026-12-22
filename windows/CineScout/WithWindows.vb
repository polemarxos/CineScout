Imports System.Security.Principal
Imports Microsoft.Win32

''' <summary>Starting together with Windows: after signing in, or as soon as the computer turns on.</summary>
Public Module WithWindows
    Private Const RunKey As String = "Software\Microsoft\Windows\CurrentVersion\Run"

    Private ReadOnly Property Name As String
        Get
            Return "CineScout " & Program.Mark.Substring(0, 8)
        End Get
    End Property

    Private Function Exe() As String
        Return Path.Combine(AppContext.BaseDirectory, "CineScout.exe")
    End Function

    ''' <summary>Makes Windows agree with the choice. False when the person refused the administrator question.</summary>
    Public Async Function ApplyAsync(choice As Integer, before As Integer) As Task(Of Boolean)
        If choice = 2 OrElse before = 2 Then
            Dim cmd = $"schtasks /Delete /F /TN ""{Name}"""
            If choice = 2 Then
                Dim xml = Path.Combine(Settings.DataDir, "start-task.xml")
                Directory.CreateDirectory(Settings.DataDir)
                File.WriteAllText(xml, TaskXml(WindowsIdentity.GetCurrent().User.Value, Exe()), System.Text.Encoding.Unicode)
                cmd = $"schtasks /Create /F /TN ""{Name}"" /XML ""{xml}"""
            End If
            If Not Await Firewall.ElevateAsync(cmd) Then Return False
            If choice = 2 Then File.Delete(Path.Combine(Settings.DataDir, "start-task.xml"))
        End If
        Using k = Registry.CurrentUser.CreateSubKey(RunKey)
            If choice = 1 Then k.SetValue(Name, $"""{Exe()}"" --background") Else k.DeleteValue(Name, False)
        End Using
        DebugLog.Write("start", "with Windows: " & choice)
        Return True
    End Function

    ''' <summary>
    ''' Runs as this user, without a password and without administrator rights, also when nobody is signed in.
    ''' Every five minutes Windows looks whether it still runs; a second copy ends by itself at once.
    ''' </summary>
    Public Function TaskXml(user As String, program As String) As String
        Dim ns As XNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task"
        Return "<?xml version=""1.0"" encoding=""UTF-16""?>" & vbCrLf & New XElement(ns + "Task", New XAttribute("version", "1.2"),
            New XElement(ns + "RegistrationInfo", New XElement(ns + "Description", "CineScout and its Prowlarr, from the moment the computer turns on")),
            New XElement(ns + "Triggers",
                New XElement(ns + "BootTrigger", New XElement(ns + "Enabled", "true"), New XElement(ns + "Delay", "PT20S")),
                New XElement(ns + "TimeTrigger", New XElement(ns + "Repetition", New XElement(ns + "Interval", "PT5M"), New XElement(ns + "StopAtDurationEnd", "false")),
                    New XElement(ns + "StartBoundary", "2020-01-01T00:00:00"), New XElement(ns + "Enabled", "true"))),
            New XElement(ns + "Principals", New XElement(ns + "Principal", New XAttribute("id", "Author"), New XElement(ns + "UserId", user), New XElement(ns + "LogonType", "S4U"), New XElement(ns + "RunLevel", "LeastPrivilege"))),
            New XElement(ns + "Settings", New XElement(ns + "MultipleInstancesPolicy", "IgnoreNew"), New XElement(ns + "DisallowStartIfOnBatteries", "false"), New XElement(ns + "StopIfGoingOnBatteries", "false"),
                New XElement(ns + "StartWhenAvailable", "true"), New XElement(ns + "ExecutionTimeLimit", "PT0S"), New XElement(ns + "Priority", "6")),
            New XElement(ns + "Actions", New XAttribute("Context", "Author"), New XElement(ns + "Exec", New XElement(ns + "Command", program), New XElement(ns + "Arguments", "--boot")))).ToString()
    End Function

    ''' <summary>Before the Setup removes the program: no more starting with Windows, and no firewall rule. Asks for administrator rights only when it has to.</summary>
    Public Async Function RemoveAsync(silent As Boolean) As Task
        Using k = Registry.CurrentUser.CreateSubKey(RunKey)
            k.DeleteValue(Name, False) : k.DeleteValue(ServerName, False)
        End Using
        If silent Then Return
        Dim cmd As New List(Of String)
        Using p = Process.Start(New ProcessStartInfo("schtasks.exe", $"/Query /TN ""{Name}""") With {.UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardOutput = True, .RedirectStandardError = True})
            Await p.WaitForExitAsync()
            If p.ExitCode = 0 Then cmd.Add($"schtasks /Delete /F /TN ""{Name}""")
        End Using
        If Await Firewall.HasRuleAsync() Then cmd.Add(Firewall.RemoveCommand)
        If cmd.Count > 0 Then Await Firewall.ElevateAsync(String.Join(" & ", cmd))
    End Function

    ''' <summary>After an update of its own, the list of installed programs shows the new version. Only when this folder came from the Setup for this user.</summary>
    Public Sub NoteVersion(folder As String, version As String)
        Try
            Using k = Registry.CurrentUser.OpenSubKey("Software\Microsoft\Windows\CurrentVersion\Uninstall\{6E0B7C52-3F0B-4B1E-9A55-C1E5C0077A11}_is1", True)
                If k Is Nothing OrElse Not String.Equals(CStr(k.GetValue("InstallLocation", "")).TrimEnd("\"c), folder.TrimEnd("\"c), StringComparison.OrdinalIgnoreCase) Then Return
                k.SetValue("DisplayVersion", version) : k.SetValue("DisplayName", "CineScout " & version)
            End Using
        Catch ex As Exception When TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is Security.SecurityException
        End Try
    End Sub

    Private ReadOnly Property ServerName As String
        Get
            Return "CineScout Prowlarr " & Program.Mark.Substring(0, 8)
        End Get
    End Property

    ''' <summary>Prowlarr alone, after signing in. CineScout only sets its network up, starts it and leaves.</summary>
    Public Sub ServerAlone(onSwitch As Boolean)
        Using k = Registry.CurrentUser.CreateSubKey(RunKey)
            If onSwitch Then k.SetValue(ServerName, $"""{Exe()}"" --prowlarr") Else k.DeleteValue(ServerName, False)
        End Using
        DebugLog.Write("start", "Prowlarr alone with Windows: " & onSwitch)
    End Sub

    ''' <summary>After the folder was moved: the entry for signing in is written again.</summary>
    Public Sub Repair(choice As Integer, server As Boolean)
        Try
            If server Then ServerAlone(True)
        Catch ex As Exception When TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is IOException
        End Try
        If choice <> 1 Then Return
        Try
            Using k = Registry.CurrentUser.CreateSubKey(RunKey)
                k.SetValue(Name, $"""{Exe()}"" --background")
            End Using
        Catch ex As Exception When TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is IOException
        End Try
    End Sub
End Module
