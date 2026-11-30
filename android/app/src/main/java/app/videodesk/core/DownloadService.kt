package app.videodesk.core

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.app.ServiceCompat
import androidx.lifecycle.LifecycleService
import androidx.lifecycle.lifecycleScope
import app.videodesk.MainActivity
import app.videodesk.R
import app.videodesk.VideoDeskApp
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/**
 * Keeps downloads running when the app is in the background and shows their progress as a notification
 * (the Android equivalent of the Windows taskbar progress). Stops itself when the queue is idle.
 */
class DownloadService : LifecycleService() {

    override fun onCreate() {
        super.onCreate()
        createChannel(this)
        ServiceCompat.startForeground(
            this, NOTIFY_PROGRESS, progressNotification("Starting download…", "", 0, true),
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC else 0,
        )
        val manager = (application as VideoDeskApp).services.downloads
        lifecycleScope.launch {
            var idleTicks = 0
            while (true) {
                val active = manager.jobs.value.filter { it.isActive }
                if (active.isEmpty()) {
                    if (++idleTicks >= 2) break
                } else {
                    idleTicks = 0
                    val running = active.filter { it.state == JobState.Running }
                    val first = running.firstOrNull() ?: active.first()
                    val title = if (active.size == 1) first.title else "${active.size} downloads"
                    val text = listOf(first.status, first.detail).filter { it.isNotBlank() }.joinToString(" · ")
                    val avg = running.filter { !it.indeterminate }.map { it.progress }.average().takeIf { !it.isNaN() }
                    NotificationManagerCompat.from(this@DownloadService).notifySafe(
                        NOTIFY_PROGRESS, progressNotification(title, text, avg?.toInt() ?: 0, avg == null),
                    )
                }
                delay(700)
            }
            ServiceCompat.stopForeground(this@DownloadService, ServiceCompat.STOP_FOREGROUND_REMOVE)
            stopSelf()
        }
    }

    private fun progressNotification(title: String, text: String, percent: Int, indeterminate: Boolean): Notification =
        NotificationCompat.Builder(this, CHANNEL)
            .setSmallIcon(android.R.drawable.stat_sys_download)
            .setContentTitle(title)
            .setContentText(text)
            .setOnlyAlertOnce(true)
            .setOngoing(true)
            .setProgress(100, percent, indeterminate)
            .setContentIntent(openApp(this, MainActivity.TAB_DOWNLOADS))
            .build()

    companion object {
        const val CHANNEL = "downloads"
        private const val NOTIFY_PROGRESS = 1

        fun createChannel(context: Context) {
            val nm = context.getSystemService(NotificationManager::class.java)
            if (nm.getNotificationChannel(CHANNEL) == null) {
                nm.createNotificationChannel(
                    NotificationChannel(CHANNEL, context.getString(R.string.channel_downloads), NotificationManager.IMPORTANCE_LOW).apply {
                        description = context.getString(R.string.channel_downloads_desc)
                    }
                )
            }
        }

        private fun openApp(context: Context, tab: Int): PendingIntent = PendingIntent.getActivity(
            context, tab,
            Intent(context, MainActivity::class.java).putExtra(MainActivity.EXTRA_TAB, tab).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )

        /** "Download complete" notification; tapping it opens the file. */
        fun notifyDone(context: Context, title: String, uri: String, mime: String) {
            createChannel(context)
            val view = Share.viewIntent(context, uri, mime)
            val pi = PendingIntent.getActivity(context, uri.hashCode(), view, PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE)
            val n = NotificationCompat.Builder(context, CHANNEL)
                .setSmallIcon(android.R.drawable.stat_sys_download_done)
                .setContentTitle("Download complete")
                .setContentText(title)
                .setAutoCancel(true)
                .setContentIntent(pi)
                .build()
            NotificationManagerCompat.from(context).notifySafe(uri.hashCode(), n)
        }
    }
}

/** Notifications are optional: without the permission on Android 13+, downloads still work silently. */
@Suppress("MissingPermission")
internal fun NotificationManagerCompat.notifySafe(id: Int, n: Notification) {
    if (areNotificationsEnabled()) runCatching { notify(id, n) }
}
