# CineScout: a server, and use from outside the home

[Ελληνικά](remote-el.md)

On the same Wi-Fi none of this is needed: the phone finds the computer by itself. This guide covers three things:

1. [A computer that is only the server](#1-only-the-server)
2. [Starting with Windows](#2-starting-with-windows)
3. Connecting from outside, with [Tailscale](#3-from-outside-with-tailscale-recommended) or with [your own address on the internet](#4-from-outside-with-your-own-address)

## 1. Only the server

![Server](windows-server-only-en.png)

1. Unpack `CineScout-win-x64.zip` on the computer that will be the server. Not in Program Files.
2. Open `CineScout-Server.cmd`. Prowlarr is installed and started by itself.
3. Answer **Yes** to the question about the Windows firewall.
4. Do you already have indexers on another computer? There: **Server… → Save Indexers**. Here: **Import Indexers**. The file holds their keys, so don't share it.
5. On the phone: **Settings → Find my computer**, and allow it on the server's screen if both show the same number.

The server has no movie window. It stays next to the clock and keeps the computer from going to sleep while it runs. Click the icon for its settings, right click for Exit.

## 2. Starting with Windows

**Only Prowlarr:** **Server… → Start Prowlarr with Windows**. It starts after you sign in and goes on without CineScout. The same button stops it. Syncing the list with the phone needs CineScout open.

**The whole CineScout, next to the clock: Server… → Start CineScout with Windows:**

| Choice | When it starts | For |
|---|---|---|
| After I sign in to Windows | after signing in | the computer you use every day |
| When the computer turns on, without sign-in | about half a minute after it turns on | a server where nobody sits |

The second one asks once for administrator rights. Windows looks every five minutes whether it runs, and starts it again if needed. So if you press Exit, it comes back by itself: to stop it for good, first choose "No" here. To connect a **new** phone, sign in to Windows and open CineScout, because somebody has to press Allow.

To have the computer come back after a power cut, find *Restore on AC Power Loss* (or similar) in the BIOS and set it to *Power On*.

## 3. From outside, with Tailscale (recommended)

Tailscale puts the computer and the phone in one private network wherever they are. You open no port on the router, need no fixed IP, and it works even when your provider shares one IP among many homes (CGNAT).

**On the computer**

1. Install Tailscale from <https://tailscale.com/download> and sign in (Google, Microsoft and others).
2. Right click its icon next to the clock → **Preferences → Run unattended**. Then it also works when nobody is signed in.
3. At <https://login.tailscale.com/admin/machines>, in the **…** menu of the computer, press **Disable key expiry**. Otherwise it asks for a new sign-in after 180 days.

**On the phone**

4. Install Tailscale from the Play Store, sign in with **the same** account and leave it on.

**In CineScout**

5. **Server… → Use from outside the home…** Next to Tailscale there must be an address that starts with `100.`. Leave the box empty.
6. If you had allowed CineScout in the firewall with an older version, press **Connect Android → It doesn't connect**, so that Tailscale is allowed too.
7. Connect the phone **once more** (Find my computer, or the QR code), so that it learns the address.
8. Test: turn Wi-Fi off on the phone. After a few seconds the connection says "from outside".

> Android allows **one** VPN at a time. If you use another VPN app, or a firewall that works as a VPN, Tailscale can't be on together with it. Then use the next way.

## 4. From outside, with your own address

Here the computer is seen on the internet with a name and HTTPS. It takes more steps, but the phone needs no VPN.

**A. Check that you have an IP of your own**

1. Look at "Internet" in **Server… → Use from outside the home…**.
2. Open the page of your router (usually `http://192.168.1.1`) and find the IP of its connection (WAN / Internet).
3. If they are **the same**, go on. If the router's starts with `100.64` to `100.127` or with `10.`, you are behind CGNAT: ask your provider for a public IP, or use Tailscale.

**B. A name that follows your IP**

1. At <https://www.duckdns.org> sign in and make a name, for example `mynamehere`. It becomes `mynamehere.duckdns.org`.
2. Follow the steps of DuckDNS under *install → windows* for the automatic update. Many routers also have their own *Dynamic DNS* setting. If yours supports DuckDNS, you need no program.

**C. A fixed address and two ports on the router**

1. In the router, under *DHCP reservation* (or *Static lease*), always give the computer the same address, for example `192.168.1.10`.
2. Under *Port forwarding* (or *Virtual server*) add two rules to that address:

| Outside | Inside | Protocol |
|---|---|---|
| 80 | 80 | TCP |
| 443 | 443 | TCP |

Do **not** forward ports 9696 and 9797. They are plain HTTP, and your key would travel in the open.

**D. HTTPS with Caddy**

1. Download Caddy for Windows amd64 from <https://caddyserver.com/download>, put it in `C:\caddy` and name it `caddy.exe`.
2. In the same folder make a file named `Caddyfile`, without an extension:

```
mynamehere.duckdns.org {
	handle /sync {
		reverse_proxy 127.0.0.1:9797
	}
	@phone path /ping /api/* /*/download
	handle @phone {
		reverse_proxy 127.0.0.1:9696
	}
	handle {
		respond 404
	}
}
```

This way the internet sees only what the phone needs, and everything except `/ping` asks for a key. The page of Prowlarr does not open from outside. If CineScout shows another port than 9696, write that one.

3. Open PowerShell **as administrator** and type, one line at a time:

```
netsh advfirewall firewall add rule name="Caddy" dir=in action=allow protocol=TCP localport=80,443
sc.exe create caddy start= auto binPath= "C:\caddy\caddy.exe run --config C:\caddy\Caddyfile"
sc.exe start caddy
```

Caddy gets and renews the certificate by itself, and starts with Windows.

**E. In CineScout**

![Use from outside](windows-outside-en.png)

1. **Server… → Use from outside the home…**, type `https://mynamehere.duckdns.org` and press **Save and test**.
2. Connect the phone **once more**.
3. Turn Wi-Fi off on the phone and try a search.

## If something does not work

| What you see | What to look at |
|---|---|
| Works at home, not outside | Did you connect the phone again after setting the address? Phone: Settings → Server → "Address from outside" must be filled in. |
| The test on the computer fails, but the phone works on mobile data | Normal. The router does not let a computer at home go out and come back in. |
| `https://…/ping` opens in no browser | Ports 80 and 443 on the router, and whether the name points to the right IP. See what `C:\caddy\caddy.exe run` says in a command window, after stopping the service with `sc.exe stop caddy`. |
| The computer has a VPN for everything | What comes from outside can get lost. Turn it off and give the VPN only to Prowlarr: **Server… → Prowlarr's network…** |
| Tailscale: no answer | Is it on in both devices, with the same account? Do step 6. |
| None of these | Send the debug log. Windows: **Settings… → Save debug log…** (on the server, in its window). Phone: **Settings → Share debug log**. |

## What goes which way

- **Watching and downloads** run from the device where you watch, over its own connection, and not through the server at home. To send them through a VPN, set WireGuard in Network on that same device.
- **Searches** run from the Prowlarr at home, over **Prowlarr's network**.
- **Sync** is encrypted with its own key in every case.
