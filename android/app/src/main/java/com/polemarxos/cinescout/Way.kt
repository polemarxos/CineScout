package com.polemarxos.cinescout

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.IOException
import java.net.URI

/** At home the phone talks to the home address; outside, to the address from outside, when there is one. */
object Way {
    @Volatile var away = false

    fun base(s: Server): String = if (away && s.out.isNotEmpty()) s.out else s.url
    fun sync(p: Peer): String = if (away && p.out.isNotEmpty()) p.out else "http://${p.address}/sync"

    /** Prowlarr writes its links with the address that it was asked at. After a change of place they get the present one. */
    fun link(s: Server, u: String): String {
        val l = runCatching { URI(u) }.getOrNull() ?: return u
        val b = URI(base(s))
        val ours = listOf(s.url, s.out).filter { it.isNotEmpty() }.map { URI(it) }.any { it.host.equals(l.host, true) && (it.scheme == "https" || l.port == it.port) }
        return if (!ours) u else "${b.scheme}://${b.rawAuthority}${l.rawPath}${l.rawQuery?.let { "?$it" } ?: ""}"
    }

    /** Asks without any key whether a Prowlarr is there. */
    private fun answers(base: String): Boolean = try {
        val c = Lan.open("$base/ping", 3000) { readTimeout = 5000; instanceFollowRedirects = false }
        try { c.responseCode == 200 } finally { c.disconnect() }
    } catch (_: IOException) { false }

    /**
     * Another Wi-Fi can have the same numbers as the home, so with a connected computer only its proof counts as "at home".
     * Returns whether the way changed.
     */
    suspend fun decide(s: Server?, p: Peer?): Boolean = withContext(Dispatchers.IO) {
        val before = away
        val out = s?.out.orEmpty()
        away = if (out.isEmpty() && p?.out.isNullOrEmpty()) false
        else if (Lan.home() && (if (p != null) Finder.knows(p) else s != null && answers(s.url))) false
        else if (out.isEmpty() || answers(out)) true
        else !(Lan.home() && s != null && answers(s.url))
        if (away != before) DebugLog.write("home", if (away) "now from outside" else "now at home")
        away != before
    }
}
