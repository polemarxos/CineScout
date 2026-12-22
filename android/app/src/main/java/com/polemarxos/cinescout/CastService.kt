package com.polemarxos.cinescout

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.wifi.WifiManager
import android.os.IBinder
import android.os.PowerManager
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat

/** While the TV plays, the phone sends the video, so it has to stay awake with the screen off. */
class CastService : Service() {
    private var wake: PowerManager.WakeLock? = null
    private var wifi: WifiManager.WifiLock? = null

    companion object {
        private var on = false
        /** null ends it. */
        fun show(c: Context, tv: String?) {
            val i = Intent(c, CastService::class.java)
            if (tv == null) { if (on) c.stopService(i); on = false; return }
            try { c.startForegroundService(i.putExtra("tv", tv)); on = true } catch (_: IllegalStateException) { }
        }
    }

    override fun onBind(i: Intent?): IBinder? = null

    @Suppress("DEPRECATION")
    override fun onStartCommand(i: Intent?, flags: Int, id: Int): Int {
        getSystemService(NotificationManager::class.java).createNotificationChannel(NotificationChannel("tv", getString(R.string.tv), NotificationManager.IMPORTANCE_LOW))
        val back = PendingIntent.getActivity(this, 2, Intent(this, PlayerActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_REORDER_TO_FRONT), PendingIntent.FLAG_IMMUTABLE)
        val n = NotificationCompat.Builder(this, "tv").setSmallIcon(android.R.drawable.ic_media_play).setOngoing(true).setContentIntent(back).setContentTitle("CineScout").setContentText(getString(R.string.tv_on, i?.getStringExtra("tv") ?: "")).build()
        try { ServiceCompat.startForeground(this, 2, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK) } catch (_: IllegalStateException) { stopSelf(); return START_NOT_STICKY }
        if (wake == null) {
            wake = getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "CineScout:tv").apply { acquire(6 * 3_600_000L) }
            wifi = (applicationContext.getSystemService(Context.WIFI_SERVICE) as WifiManager).createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "CineScout:tv").apply { acquire() }
        }
        return START_NOT_STICKY
    }

    override fun onDestroy() { wake?.takeIf { it.isHeld }?.release(); wifi?.takeIf { it.isHeld }?.release(); super.onDestroy() }
}
