Imports System.ComponentModel
Imports Microsoft.Win32

''' <summary>
''' The Windows firewall in front of this folder's programs. Without a rule, phones and TVs can't reach them.
''' The rule is only for private networks and private addresses: the home, and a VPN such as Tailscale.
''' </summary>
Public Module Firewall
    Private ReadOnly Property Programs As String()
        Get
            Dim b = AppContext.BaseDirectory
            Return {Path.Combine(b, "CineScout.exe"), Path.Combine(b, "tools", "Prowlarr", "Prowlarr.exe")}
        End Get
    End Property

    ' The name holds a mark of the folder, so a copy in another folder asks again.
    Private ReadOnly Property RuleName As String
        Get
            Return "CineScout " & Convert.ToHexString(Security.Cryptography.SHA256.HashData(Text.Encoding.UTF8.GetBytes(AppContext.BaseDirectory.ToLowerInvariant()))).Substring(0, 8)
        End Get
    End Property

    Private Async Function RunAsync(exe As String, args As String) As Task(Of (Code As Integer, Text As String))
        Try
            Using p = Process.Start(New ProcessStartInfo(exe, args) With {.UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardOutput = True}), cts As New CancellationTokenSource(15000)
                Dim t = Await p.StandardOutput.ReadToEndAsync(cts.Token)
                Await p.WaitForExitAsync(cts.Token)
                Return (p.ExitCode, t)
            End Using
        Catch ex As Exception When TypeOf ex Is Win32Exception OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is InvalidOperationException
            Return (-1, "")
        End Try
    End Function

    ''' <summary>True when the rule is there, or when it can't be found out.</summary>
    Public Async Function IsOpenAsync() As Task(Of Boolean)
        Dim r = Await RunAsync("netsh.exe", "advfirewall firewall show rule name=""" & RuleName & """")
        Return r.Code <> 1
    End Function

    Friend Async Function HasRuleAsync() As Task(Of Boolean)
        Return (Await RunAsync("netsh.exe", "advfirewall firewall show rule name=""" & RuleName & """")).Code = 0
    End Function

    Friend ReadOnly Property RemoveCommand As String
        Get
            Return $"netsh advfirewall firewall delete rule name=""{RuleName}"""
        End Get
    End Property

    ''' <summary>The rules that keep other devices out of CineScout or its Prowlarr, although ours lets them in. Needs no administrator rights.</summary>
    Public Function Blocks() As List(Of String)
        Try
            Using k = Registry.LocalMachine.OpenSubKey("SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules")
                If k Is Nothing Then Return New List(Of String)
                Return FirewallRules.Blocking(k.GetValueNames().Select(Function(n) TryCast(k.GetValue(n), String)).Where(Function(x) x IsNot Nothing), Programs)
            End Using
        Catch ex As Exception When TypeOf ex Is Security.SecurityException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Return New List(Of String)
        End Try
    End Function

    ''' <summary>What to tell the person about such rules.</summary>
    Public Function BlockText(rules As List(Of String)) As String
        Dim n = String.Join(", ", rules.Take(3))
        If rules.Any(Function(r) r.StartsWith("VBFW", StringComparison.Ordinal)) Then
            Return L("Simple Firewall keeps your phone and TV out of CineScout. It blocks a program after its file changed, for example with an update. Open Simple Firewall, search for CineScout under Rules, select the blocked ones and press Allow selected.",
                     "Το Simple Firewall κρατά το κινητό και την τηλεόραση έξω από το CineScout. Αποκλείει ένα πρόγραμμα όταν αλλάξει το αρχείο του, για παράδειγμα με ενημέρωση. Άνοιξε το Simple Firewall, ψάξε CineScout στους Κανόνες, επίλεξε όσους αποκλείονται και πάτησε «Να επιτρέπονται».")
        End If
        Return L("A rule of the Windows firewall keeps your phone and TV out: ", "Ένας κανόνας στο τείχος προστασίας των Windows κρατά έξω το κινητό και την τηλεόραση: ") & n
    End Function

    ''' <summary>Windows treats this network as a café: then the rule for the home does not count.</summary>
    Public Async Function IsPublicAsync() As Task(Of Boolean)
        Dim r = Await RunAsync("powershell.exe", "-NoProfile -NonInteractive -Command ""(Get-NetConnectionProfile | Where-Object IPv4Connectivity -eq Internet).NetworkCategory -join ','""")
        Return r.Text.Contains("Public") AndAlso Not r.Text.Contains("Private") AndAlso Not r.Text.Contains("Domain")
    End Function

    ''' <summary>Asks Windows for administrator rights and writes the rule. False when the user said no or it failed.</summary>
    Public Async Function OpenAsync() As Task(Of Boolean)
        Dim cmd As New List(Of String) From {$"netsh advfirewall firewall delete rule name=""{RuleName}""", "netsh advfirewall firewall delete rule name=""CineScout Prowlarr"""}
        For Each p In Programs
            ' Pressing Cancel in an earlier question of Windows leaves a rule that blocks, and that one would win.
            cmd.Add($"netsh advfirewall firewall delete rule name=all dir=in program=""{p}""")
        Next
        For Each p In Programs
            cmd.Add($"netsh advfirewall firewall add rule name=""{RuleName}"" dir=in action=allow program=""{p}"" profile=private,domain remoteip=localsubnet,10.0.0.0/8,172.16.0.0/12,192.168.0.0/16")
            ' Tailscale, whatever Windows calls its network.
            cmd.Add($"netsh advfirewall firewall add rule name=""{RuleName}"" dir=in action=allow program=""{p}"" remoteip=100.64.0.0/10")
        Next
        Return Await ElevateAsync(String.Join(" & ", cmd))
    End Function

    ''' <summary>Runs a command after the administrator question of Windows. False when the person said no or it failed.</summary>
    Public Async Function ElevateAsync(cmd As String) As Task(Of Boolean)
        Try
            Using p = Process.Start(New ProcessStartInfo("cmd.exe", "/s /c """ & cmd & """") With {.UseShellExecute = True, .Verb = "runas", .WindowStyle = ProcessWindowStyle.Hidden}), cts As New CancellationTokenSource(30000)
                Await p.WaitForExitAsync(cts.Token)
                DebugLog.Write("firewall", "done as administrator, answer " & p.ExitCode)
                Return p.ExitCode = 0
            End Using
        Catch ex As Exception When TypeOf ex Is Win32Exception OrElse TypeOf ex Is OperationCanceledException
            DebugLog.Write("firewall", "not done: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>Once, before anything listens: then Windows does not ask its own, less clear question.</summary>
    Public Async Function OfferAsync(owner As Form, s As Settings) As Task
        If s.FirewallAsked OrElse Not s.LanOn OrElse Await IsOpenAsync() Then Return
        If owner.IsDisposed OrElse s.FirewallAsked Then Return
        s.FirewallAsked = True
        If MessageBox.Show(owner, L("CineScout opens Prowlarr to the devices of your home, so that your phone finds it by itself." & vbCrLf & vbCrLf & "For your phone and TV to reach this computer, the Windows firewall must let them in. This is only for your home network, and Windows will ask for your permission." & vbCrLf & vbCrLf & "Do it now?",
                             "Το CineScout ανοίγει το Prowlarr στις συσκευές του σπιτιού, για να το βρίσκει μόνο του το κινητό σου." & vbCrLf & vbCrLf & "Για να φτάνουν το κινητό και η τηλεόραση σε αυτόν τον υπολογιστή, πρέπει να τους αφήνει το τείχος προστασίας των Windows. Ισχύει μόνο για το δίκτυο του σπιτιού, και τα Windows θα ζητήσουν την άδειά σου." & vbCrLf & vbCrLf & "Να γίνει τώρα;"),
                           "CineScout", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes Then Await OpenAsync()
    End Function
End Module
