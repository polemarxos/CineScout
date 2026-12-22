package com.polemarxos.cinescout

import android.Manifest
import android.app.ActivityManager
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInstaller
import android.content.pm.PackageManager
import android.os.Build
import androidx.core.app.NotificationCompat
import androidx.work.Constraints
import androidx.work.CoroutineWorker
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.NetworkType
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.WorkerParameters
import org.json.JSONException
import java.io.File
import java.io.IOException
import java.util.concurrent.TimeUnit

/**
 * Installs new versions while nobody uses the app, over Wi-Fi or cable only. Android 12 and later let an app update itself without a question,
 * once the person has allowed CineScout to install apps. Otherwise a notice says that a new version is there.
 */
class UpdateWorker(c: Context, p: WorkerParameters) : CoroutineWorker(c, p) {
    override suspend fun doWork(): Result {
        val c = applicationContext
        if (!Choices(c).autoUpdate) return Result.success()
        NetEngine.setUp(c)
        val u = try { Updater.check(version(c)) } catch (_: IOException) { return Result.retry() } catch (_: JSONException) { null } ?: return Result.success()
        if (Build.VERSION.SDK_INT < 31 || !c.packageManager.canRequestPackageInstalls()) { tell(c, u.version, null); return Result.success() }
        val f = try { Updater.fetch(c, u) { } } catch (e: IOException) { DebugLog.error("update", "download of ${u.version}", e); return Result.retry() }
        if (busy()) return Result.retry() // somebody watches or something downloads; later
        return try { install(c, f, u.version); Result.success() } catch (e: IOException) { DebugLog.error("update", "install", e); Result.success() }
    }

    /** The app is on the screen, plays to a TV or downloads. */
    private fun busy(): Boolean {
        val i = ActivityManager.RunningAppProcessInfo().also { ActivityManager.getMyMemoryState(it) }
        return i.importance <= ActivityManager.RunningAppProcessInfo.IMPORTANCE_VISIBLE || Downloads.items.any { it.active }
    }

    companion object {
        fun plan(c: Context, on: Boolean) {
            if (!WorkManager.isInitialized()) return // only in tests on a computer
            val w = WorkManager.getInstance(c)
            if (!on) { w.cancelUniqueWork("update"); return }
            w.enqueueUniquePeriodicWork("update", ExistingPeriodicWorkPolicy.KEEP, PeriodicWorkRequestBuilder<UpdateWorker>(12, TimeUnit.HOURS)
                .setConstraints(Constraints.Builder().setRequiredNetworkType(NetworkType.UNMETERED).build()).setInitialDelay(1, TimeUnit.HOURS).build())
        }

        fun version(c: Context): String = c.packageManager.getPackageInfo(c.packageName, 0).versionName ?: ""

        /** Android checks the signature itself, and ends the app while it replaces it. */
        fun install(c: Context, f: File, version: String) {
            val pi = c.packageManager.packageInstaller
            val p = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply {
                setAppPackageName(c.packageName); setSize(f.length())
                if (Build.VERSION.SDK_INT >= 31) setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED)
            }
            val id = pi.createSession(p)
            pi.openSession(id).use { s ->
                s.openWrite("CineScout.apk", 0, f.length()).use { o -> f.inputStream().use { it.copyTo(o) }; s.fsync(o) }
                DebugLog.write("update", "installing $version")
                s.commit(PendingIntent.getBroadcast(c, id, Intent(c, UpdateReceiver::class.java).putExtra("version", version), PendingIntent.FLAG_UPDATE_CURRENT or if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0).intentSender)
            }
        }

        /** go = Android's own question, null = open the app, where the button is. */
        fun tell(c: Context, version: String, go: Intent?) {
            if (Build.VERSION.SDK_INT >= 33 && c.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) return
            val m = c.getSystemService(NotificationManager::class.java)
            m.createNotificationChannel(NotificationChannel("update", c.getString(R.string.up_channel), NotificationManager.IMPORTANCE_LOW))
            val open = PendingIntent.getActivity(c, 77, go ?: Intent(c, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
            m.notify("update", 77, NotificationCompat.Builder(c, "update").setSmallIcon(android.R.drawable.stat_sys_download_done).setAutoCancel(true).setOnlyAlertOnce(true).setContentIntent(open)
                .setContentTitle(c.getString(R.string.up_new, version)).setContentText(c.getString(R.string.up_tap)).build())
        }
    }
}

/** What became of an update. When Android wants a yes after all, it is asked with a notice. */
class UpdateReceiver : BroadcastReceiver() {
    override fun onReceive(c: Context, i: Intent) {
        val s = i.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)
        DebugLog.write("update", "Android says $s ${i.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE) ?: ""}")
        @Suppress("DEPRECATION")
        if (s == PackageInstaller.STATUS_PENDING_USER_ACTION) i.getParcelableExtra<Intent>(Intent.EXTRA_INTENT)?.let { UpdateWorker.tell(c, i.getStringExtra("version") ?: "", it.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
    }
}
