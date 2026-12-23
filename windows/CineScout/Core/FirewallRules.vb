Imports System.Collections.Generic
Imports System.Linq

''' <summary>Reads the rules of the Windows firewall as Windows keeps them: "v2.33|Action=Block|Active=TRUE|Dir=In|App=C:\...|Name=...|".</summary>
Public Module FirewallRules
    ''' <summary>
    ''' The names of the rules that keep the home network out of these programs. In Windows a rule that blocks always wins over one that
    ''' allows, so a single one is enough. They come from "Cancel" in Windows' own question, or from a firewall program that blocks a file after it changed.
    ''' </summary>
    Public Function Blocking(rules As IEnumerable(Of String), programs As IEnumerable(Of String)) As List(Of String)
        Dim found As New List(Of String)
        For Each r In rules
            Dim v = r.Split("|"c).Select(Function(x) x.Split("="c, 2)).Where(Function(x) x.Length = 2).ToLookup(Function(x) x(0), Function(x) x(1), StringComparer.OrdinalIgnoreCase)
            If Not Has(v("Action"), "Block") OrElse Not Has(v("Active"), "TRUE") OrElse Not Has(v("Dir"), "In") Then Continue For
            ' Only for some ports, addresses or public networks: not what keeps a phone of the home out.
            If v.Any(Function(g) g.Key.StartsWith("RA4", StringComparison.OrdinalIgnoreCase) OrElse g.Key.StartsWith("RA6", StringComparison.OrdinalIgnoreCase) OrElse g.Key.StartsWith("LPort", StringComparison.OrdinalIgnoreCase)) Then Continue For
            If v.Contains("Profile") AndAlso Not Has(v("Profile"), "Private") AndAlso Not Has(v("Profile"), "Domain") Then Continue For
            Dim app = Environment.ExpandEnvironmentVariables(If(v("App").FirstOrDefault(), ""))
            If Not programs.Contains(app, StringComparer.OrdinalIgnoreCase) Then Continue For
            Dim name = If(v("Name").FirstOrDefault(), "")
            If name = "" OrElse name.StartsWith("@"c) Then name = app
            If Not found.Contains(name) Then found.Add(name)
        Next
        Return found
    End Function

    Private Function Has(values As IEnumerable(Of String), one As String) As Boolean
        Return values.Contains(one, StringComparer.OrdinalIgnoreCase)
    End Function
End Module
