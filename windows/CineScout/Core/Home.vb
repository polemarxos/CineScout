Imports System.Collections.Generic
Imports System.Globalization
Imports System.Linq
Imports System.Net
Imports System.Net.NetworkInformation
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>This computer in the home network: its address, and the answer to a phone that looks for it.</summary>
Public Module Home
    ''' <summary>The phone knows this number, so it is always the same one.</summary>
    Public Const FindPort As Integer = 9796

    ''' <summary>The address that other devices use. A real card with a router comes before virtual ones and VPNs.</summary>
    Public Function Address() As String
        Dim cards As NetworkInterface()
        Try
            cards = NetworkInterface.GetAllNetworkInterfaces()
        Catch ex As NetworkInformationException
            Return ""
        End Try
        Dim best = "", points = -1
        For Each n In cards.Where(Function(x) x.OperationalStatus = OperationalStatus.Up AndAlso x.NetworkInterfaceType <> NetworkInterfaceType.Loopback AndAlso x.NetworkInterfaceType <> NetworkInterfaceType.Tunnel)
            Dim p = n.GetIPProperties()
            For Each a In p.UnicastAddresses.Where(Function(u) u.Address.AddressFamily = AddressFamily.InterNetwork)
                Dim s = Score(a.Address, p.GatewayAddresses.Any(Function(g) g.Address.AddressFamily = AddressFamily.InterNetwork AndAlso Not g.Address.Equals(IPAddress.Any)),
                              n.NetworkInterfaceType, n.Description & " " & n.Name)
                If s > points Then points = s : best = a.Address.ToString()
            Next
        Next
        Return best
    End Function

    ''' <summary>The address of this computer in Tailscale, which works from everywhere, or "".</summary>
    Public Function Tailscale() As String
        Try
            Return If(NetworkInterface.GetAllNetworkInterfaces().Where(Function(n) n.OperationalStatus = OperationalStatus.Up AndAlso (n.Name & n.Description).Contains("tailscale", StringComparison.OrdinalIgnoreCase)).
                SelectMany(Function(n) n.GetIPProperties().UnicastAddresses).Select(Function(a) a.Address).
                FirstOrDefault(Function(a) a.AddressFamily = AddressFamily.InterNetwork AndAlso a.GetAddressBytes()(0) = 100)?.ToString(), "")
        Catch ex As NetworkInformationException
            Return ""
        End Try
    End Function

    ''' <summary>
    ''' What the person typed as the address from outside, as the two addresses for the phone. "https://name" stands before both servers and
    ''' sends /sync to the second one; a bare name or address is a private network such as Tailscale, with the same ports as at home.
    ''' </summary>
    Public Function Outside(text As String, port As Integer, basePath As String, sync As Integer) As (Server As String, Sync As String, Safe As Boolean)
        Dim t = text.Trim().TrimEnd("/"c), u As Uri = Nothing
        If t = "" Then Return ("", "", True)
        If Not Uri.TryCreate(If(t.Contains("://"), t, "http://" & t), UriKind.Absolute, u) OrElse (u.Scheme <> "http" AndAlso u.Scheme <> "https") OrElse u.Host = "" Then Return ("", "", False)
        If t.Contains("://") Then
            Return (t, t & "/sync", u.Scheme = "https" OrElse NetEngine.IsHome(u.Host))
        End If
        Dim host = If(u.HostNameType = UriHostNameType.IPv6, "[" & u.Host.Trim("["c, "]"c) & "]", u.Host)
        Return ($"http://{host}:{If(u.IsDefaultPort, port, u.Port)}{basePath}", If(sync = 0, "", $"http://{host}:{sync}/sync"), NetEngine.IsHome(u.Host))
    End Function

    ''' <summary>-1 = can't be a home address.</summary>
    Public Function Score(ip As IPAddress, router As Boolean, kind As NetworkInterfaceType, name As String) As Integer
        Dim b = ip.GetAddressBytes()
        If b(0) = 127 OrElse (b(0) = 169 AndAlso b(1) = 254) OrElse b(0) = 100 OrElse Not NetEngine.IsHome(ip.ToString()) Then Return -1
        Dim s = If(router, 100, 0)
        If kind = NetworkInterfaceType.Ethernet OrElse kind = NetworkInterfaceType.Wireless80211 OrElse kind = NetworkInterfaceType.GigabitEthernet Then s += 20
        If {"virtual", "hyper-v", "vethernet", "vmware", "virtualbox", "wsl", "docker", "vpn", "tap", "tun", "wireguard", "wintun", "tailscale", "zerotier", "hamachi", "nordlynx", "openvpn"}.Any(Function(w) name.Contains(w, StringComparison.OrdinalIgnoreCase)) Then s -= 60
        If b(0) = 192 Then s += 5
        Return Math.Max(0, s)
    End Function

    ''' <summary>What the phone gets. The proof shows a phone that already has the key that this is really its computer.</summary>
    Public Function Answer(nonce As String, key As String, name As String, server As Integer, sync As Integer) As String
        Dim proof = ""
        If key <> "" Then proof = Convert.ToHexString(HMACSHA256.HashData(Convert.FromHexString(key), Encoding.UTF8.GetBytes($"{nonce}|{server}|{sync}"))).ToLowerInvariant()
        Return New JsonObject From {{"cinescout", "here"}, {"name", name}, {"server", server}, {"sync", sync}, {"proof", proof}}.ToJsonString()
    End Function

    ''' <summary>The random part of a question, "" when it is not one.</summary>
    Public Function Nonce(question As String) As String
        Try
            Dim n = JsonNode.Parse(question)
            Dim x = If(n?("x")?.ToString(), "")
            Return If(n?("cinescout")?.ToString() = "find" AndAlso x.Length >= 8 AndAlso x.Length <= 64, x, "")
        Catch ex As Exception When TypeOf ex Is JsonException OrElse TypeOf ex Is InvalidOperationException
            Return ""
        End Try
    End Function
End Module

''' <summary>Answers "where are you?" that a phone calls into the home network.</summary>
Public Class HomeBeacon
    Implements IDisposable
    Private ReadOnly _udp As UdpClient
    Private ReadOnly _cts As New CancellationTokenSource()

    Public Sub New(answer As Func(Of String, String), Optional port As Integer = Home.FindPort)
        _udp = New UdpClient(AddressFamily.InterNetwork)
        _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, True)
        _udp.Client.Bind(New IPEndPoint(IPAddress.Any, port))
        Dim t = RunAsync(answer)
    End Sub

    Private Async Function RunAsync(answer As Func(Of String, String)) As Task
        While Not _cts.IsCancellationRequested
            Try
                Dim q = Await _udp.ReceiveAsync(_cts.Token).ConfigureAwait(False)
                If q.Buffer.Length > 500 OrElse Not NetEngine.IsHome(q.RemoteEndPoint.Address.ToString()) Then Continue While
                Dim x = Home.Nonce(Encoding.UTF8.GetString(q.Buffer))
                If x = "" Then Continue While
                DebugLog.Write("home", "a phone is looking for this computer, from " & q.RemoteEndPoint.Address.ToString())
                Await _udp.SendAsync(Encoding.UTF8.GetBytes(answer(x)), q.RemoteEndPoint, _cts.Token).ConfigureAwait(False)
            Catch ex As OperationCanceledException
                Return
            Catch ex As ObjectDisposedException
                Return
            Catch ex As SocketException
                ' Windows reports here that an earlier answer did not arrive; the next question still counts.
            End Try
        End While
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        _cts.Cancel() : _udp.Dispose()
    End Sub
End Class

''' <summary>
''' Connecting a phone without a QR code. Both sides make a fresh pair of keys, and both screens show the same six digits.
''' The phone first sends only a fingerprint of its key, so nobody in between can choose keys that give the same digits.
''' </summary>
Public Class PhonePairing
    Implements IDisposable
    Public Const Purpose As String = "cinescout-pair"
    Private ReadOnly _own As ECDiffieHellman = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256)
    Private ReadOnly _promise As String
    Public ReadOnly Property Id As String = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant()
    Public ReadOnly Property PhoneName As String
    Public ReadOnly Property Born As Date = Date.UtcNow

    Public Sub New(phone As String, promise As String)
        PhoneName = String.Concat(phone.Where(Function(c) Not Char.IsControl(c)).Take(40)) : _promise = promise.ToLowerInvariant()
    End Sub

    Public ReadOnly Property PublicKey As Byte()
        Get
            Return _own.ExportSubjectPublicKeyInfo()
        End Get
    End Property

    ''' <summary>Nothing when the key is not the one that was promised.</summary>
    Public Function Finish(phoneKey As Byte(), salt As Byte()) As (Code As String, Key As String)?
        If Convert.ToHexString(SHA256.HashData(phoneKey.Concat(salt).ToArray())).ToLowerInvariant() <> _promise Then Return Nothing
        Using p = ECDiffieHellman.Create()
            Dim n As Integer
            p.ImportSubjectPublicKeyInfo(phoneKey, n)
            Dim z = _own.DeriveRawSecretAgreement(p.PublicKey)
            Return (Digits(phoneKey, PublicKey), Convert.ToHexString(SHA256.HashData(z.Concat(Encoding.ASCII.GetBytes(Purpose)).ToArray())).ToLowerInvariant())
        End Using
    End Function

    Public Shared Function Digits(phoneKey As Byte(), computerKey As Byte()) As String
        Dim h = SHA256.HashData(Encoding.ASCII.GetBytes("digits").Concat(phoneKey).Concat(computerKey).ToArray())
        Return (Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(h) Mod 1000000UI).ToString("000000", CultureInfo.InvariantCulture)
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        _own.Dispose()
    End Sub
End Class

''' <summary>
''' The four digits for a TV, which has no camera. They live five minutes, connect one device, and end after five wrong tries.
''' The digits never travel: the TV proves that it knows them with the key that both sides just made, and gets its answer sealed with it.
''' </summary>
Public Class TempCode
    Public Const Purpose As String = "cinescout-code"
    Public Const Most As Integer = 5
    Public ReadOnly Property Digits As String = RandomNumberGenerator.GetInt32(10000).ToString("0000", CultureInfo.InvariantCulture)
    Public ReadOnly Property Until As Date = Date.UtcNow.AddMinutes(5)
    Private _wrong As Integer
    Private _used As Boolean
    Private ReadOnly _waiting As New List(Of (Id As String, Key As String, Name As String))

    Public ReadOnly Property Alive As Boolean
        Get
            Return Not _used AndAlso _wrong < Most AndAlso Date.UtcNow < Until
        End Get
    End Property

    ''' <summary>First step: both public keys. Gives back what the TV needs.</summary>
    Public Function Meet(name As String, theirs As Byte()) As (Id As String, PublicKey As Byte())
        Using own = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256), p = ECDiffieHellman.Create()
            Dim n As Integer
            p.ImportSubjectPublicKeyInfo(theirs, n)
            Dim key = Convert.ToHexString(SHA256.HashData(own.DeriveRawSecretAgreement(p.PublicKey).Concat(Encoding.ASCII.GetBytes(Purpose)).ToArray())).ToLowerInvariant()
            Dim id = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant()
            SyncLock _waiting
                If _waiting.Count >= 8 Then _waiting.RemoveAt(0)
                _waiting.Add((id, key, String.Concat(name.Where(Function(c) Not Char.IsControl(c)).Take(40))))
            End SyncLock
            Return (id, own.ExportSubjectPublicKeyInfo())
        End Using
    End Function

    Public Shared Function Proof(key As String, digits As String) As String
        Return Convert.ToHexString(HMACSHA256.HashData(Convert.FromHexString(key), Encoding.ASCII.GetBytes("code|" & digits))).ToLowerInvariant()
    End Function

    ''' <summary>Second step: the key and the name of the device, or Nothing when the digits were wrong.</summary>
    Public Function Check(id As String, proof1 As String) As (Key As String, Name As String)?
        SyncLock _waiting
            Dim w = _waiting.FirstOrDefault(Function(x) x.Id = id)
            If Not Alive OrElse w.Id Is Nothing Then Return Nothing
            _waiting.Remove(w) ' every try needs new keys
            If Not CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Proof(w.Key, Digits)), Encoding.ASCII.GetBytes(proof1.ToLowerInvariant())) Then _wrong += 1 : Return Nothing
            _used = True
            Return (w.Key, w.Name)
        End SyncLock
    End Function
End Class
