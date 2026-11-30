package app.videodesk.core

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.widget.Toast
import androidx.core.content.FileProvider
import java.io.File

/** Opening, sharing and copying, in one place. */
object Share {
    /** Android 8-9 store files by path; other apps can only open them through our FileProvider. */
    private fun shareable(context: Context, uri: String): Uri {
        val u = Uri.parse(uri)
        return if (u.scheme == "file") FileProvider.getUriForFile(context, "${context.packageName}.files", File(u.path!!)) else u
    }

    fun viewIntent(context: Context, uri: String, mime: String): Intent =
        Intent(Intent.ACTION_VIEW).setDataAndType(shareable(context, uri), mime)
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)

    fun open(context: Context, uri: String, mime: String) {
        try {
            context.startActivity(viewIntent(context, uri, mime))
        } catch (e: Exception) {
            Toast.makeText(context, "No app on this phone can open this file.", Toast.LENGTH_SHORT).show()
        }
    }

    fun shareFile(context: Context, uri: String, mime: String, title: String) {
        val send = Intent(Intent.ACTION_SEND).setType(mime)
            .putExtra(Intent.EXTRA_STREAM, shareable(context, uri))
            .putExtra(Intent.EXTRA_SUBJECT, title)
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        context.startActivity(Intent.createChooser(send, "Share").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }

    fun shareText(context: Context, text: String, subject: String = "") {
        val send = Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, text).putExtra(Intent.EXTRA_SUBJECT, subject)
        context.startActivity(Intent.createChooser(send, "Share").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }

    fun openUrl(context: Context, url: String) {
        runCatching { context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
    }

    fun copy(context: Context, text: String, what: String = "Copied") {
        val cm = context.getSystemService(ClipboardManager::class.java)
        cm.setPrimaryClip(ClipData.newPlainText("VideoDesk", text))
        Toast.makeText(context, what, Toast.LENGTH_SHORT).show()
    }

    fun clipboardText(context: Context): String? =
        context.getSystemService(ClipboardManager::class.java).primaryClip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(context)?.toString()
}
