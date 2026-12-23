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
        return try { if (Updater.install(c, u, false, { }) { !busy() }) Result.success() else Result.retry() } // somebody watches or something downloads; later
        catch (e: IOException) { DebugLog.error("update", "install of ${u.version}", e); Result.retry() }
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

/** What became of an update. When Android wants a yes, it asks at once if the person pressed the button, and with a notice if not. */
class UpdateReceiver : BroadcastReceiver() {
    override fun onReceive(c: Context, i: Intent) {
        val s = i.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)
        val why = i.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE) ?: ""
        val asked = i.getBooleanExtra("asked", false)
        DebugLog.write("update", "Android says $s $why")
        when (s) {
            PackageInstaller.STATUS_PENDING_USER_ACTION -> {
                @Suppress("DEPRECATION")
                val go = i.getParcelableExtra<Intent>(Intent.EXTRA_INTENT)?.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK) ?: return
                if (!asked) UpdateWorker.tell(c, i.getStringExtra("version") ?: "", go)
                else try { c.startActivity(go) } catch (e: RuntimeException) { DebugLog.error("update", "question", e); told?.invoke(c.getString(R.string.up_failed, e.message ?: "")) }
            }
            PackageInstaller.STATUS_SUCCESS, PackageInstaller.STATUS_FAILURE_ABORTED -> { }
            else -> if (asked) told?.invoke(if (s == PackageInstaller.STATUS_FAILURE_STORAGE || "STORAGE" in why) c.getString(R.string.up_space) else c.getString(R.string.up_failed, why))
        }
    }

    companion object { /** Shows a text in the open app. */ var told: ((String) -> Unit)? = null }
}
