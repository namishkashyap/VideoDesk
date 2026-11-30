package app.videodesk.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Delete
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.History
import androidx.compose.material.icons.outlined.MusicNote
import androidx.compose.material.icons.outlined.Search
import androidx.compose.material.icons.outlined.Share
import androidx.compose.material.icons.outlined.Videocam
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import app.videodesk.Services
import app.videodesk.core.DownloadJob
import app.videodesk.core.Fmt
import app.videodesk.core.HistoryItem
import app.videodesk.core.JobState
import app.videodesk.core.MediaSaver
import app.videodesk.core.Output
import app.videodesk.core.Share
import coil.compose.AsyncImage
import java.text.DateFormat
import java.util.Date

@Composable
private fun PageHeader(title: String, subtitle: String) {
    Column(Modifier.padding(start = 16.dp, end = 16.dp, top = 20.dp, bottom = 8.dp)) {
        Text(title, fontSize = 26.sp, fontWeight = FontWeight.Bold, color = Vd.colors.text)
        Text(subtitle, fontSize = 14.sp, color = Vd.colors.textSecondary)
    }
}

@Composable
private fun EmptyState(icon: ImageVector, title: String, text: String) {
    Column(Modifier.fillMaxWidth().padding(top = 60.dp, start = 32.dp, end = 32.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        Icon(icon, null, tint = Vd.colors.textTertiary, modifier = Modifier.size(44.dp))
        Spacer(Modifier.height(10.dp))
        Text(title, fontWeight = FontWeight.SemiBold, fontSize = 17.sp, color = Vd.colors.text)
        Text(text, color = Vd.colors.textSecondary, fontSize = 14.sp, textAlign = TextAlign.Center)
    }
}

@Composable
private fun Thumb(url: String?, audio: Boolean) {
    Box(Modifier.size(width = 104.dp, height = 58.dp).clip(RoundedCornerShape(8.dp)).background(Vd.colors.surfaceAlt)) {
        AsyncImage(url, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop)
        Icon(if (audio) Icons.Outlined.MusicNote else Icons.Outlined.Videocam, null, tint = Color.White,
            modifier = Modifier.align(Alignment.BottomStart).padding(4.dp).size(16.dp).clip(RoundedCornerShape(4.dp)).background(Color(0x99000000)).padding(1.dp))
    }
}

// ============================================================ Downloads

@Composable
fun DownloadsScreen(services: Services) {
    val jobs by services.downloads.jobs.collectAsStateWithLifecycle()
    val c = Vd.colors
    val context = LocalContext.current
    val active = jobs.count { it.isActive }
    val done = jobs.count { it.state == JobState.Completed }
    val failed = jobs.count { it.state == JobState.Failed }

    LazyColumn(Modifier.fillMaxSize()) {
        item {
            PageHeader("Downloads", "In progress, finished and failed. Progress also shows in the notification.")
            Row(Modifier.padding(horizontal = 16.dp), verticalAlignment = Alignment.CenterVertically) {
                Caption("$active active · $done completed · $failed failed", Modifier.weight(1f))
                TextButton(onClick = services.downloads::clearFinished, enabled = jobs.any { !it.isActive }) { Text("Clear finished") }
            }
        }
        if (jobs.isEmpty()) item { EmptyState(Icons.Outlined.Download, "Nothing here yet", "Downloads you start appear here with their progress.") }
        items(jobs.reversed(), key = { it.id }) { job -> JobRow(job, services, context) }
    }
}

@Composable
private fun JobRow(job: DownloadJob, services: Services, context: android.content.Context) {
    val c = Vd.colors
    Card(padding = 12.dp, modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 6.dp)) {
        Column {
            Row {
                Thumb(job.thumbnail, job.options.output == Output.Audio)
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f)) {
                    Text(job.title, maxLines = 2, overflow = TextOverflow.Ellipsis, fontWeight = FontWeight.SemiBold, fontSize = 15.sp, color = c.text)
                    Caption(job.subtitle, maxLines = 1)
                }
            }
            Spacer(Modifier.height(8.dp))
            when (job.state) {
                JobState.Running, JobState.Queued -> {
                    if (job.indeterminate || job.state == JobState.Queued) LinearProgressIndicator(Modifier.fillMaxWidth(), color = c.brand, trackColor = c.brandSoft)
                    else LinearProgressIndicator({ job.progress / 100f }, Modifier.fillMaxWidth(), color = c.brand, trackColor = c.brandSoft)
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f).padding(top = 6.dp)) {
                            Text(job.status, color = c.brandText, fontSize = 13.sp)
                            if (job.detail.isNotBlank()) Caption(job.detail, maxLines = 1)
                        }
                        TextButton(onClick = { services.downloads.cancel(job.id) }) { Text("Cancel") }
                    }
                }
                JobState.Completed -> Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text("Completed", color = c.success, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                        Caption(listOf(job.status, job.detail).filter { it.isNotBlank() }.joinToString(" · "), maxLines = 2)
                    }
                    job.uri?.let { uri ->
                        TextButton(onClick = { Share.open(context, uri, job.mime ?: "*/*") }) { Text("Open") }
                        IconButton(onClick = { Share.shareFile(context, uri, job.mime ?: "*/*", job.title) }) { Icon(Icons.Outlined.Share, "Share", tint = c.text) }
                    }
                }
                JobState.Failed, JobState.Canceled -> Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text(if (job.state == JobState.Failed) "Failed" else "Canceled", color = if (job.state == JobState.Failed) c.danger else c.textSecondary,
                            fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                        job.error?.let { Caption(it, maxLines = 3) }
                    }
                    TextButton(onClick = { services.downloads.retry(job.id) }) { Text("Retry") }
                    TextButton(onClick = { services.downloads.remove(job.id) }) { Text("Remove") }
                }
            }
        }
    }
}

// ============================================================ History

@Composable
fun HistoryScreen(services: Services) {
    val items by services.history.items.collectAsStateWithLifecycle()
    var query by rememberSaveable { mutableStateOf("") }
    var confirmClear by remember { mutableStateOf(false) }
    var toDelete by remember { mutableStateOf<HistoryItem?>(null) }
    val context = LocalContext.current
    val c = Vd.colors
    val shown = query.trim().let { q -> if (q.isEmpty()) items else items.filter { it.title.contains(q, true) || it.channel.contains(q, true) } }

    LazyColumn(Modifier.fillMaxSize()) {
        item {
            PageHeader("History", "Everything you've downloaded. Tap to open.")
            OutlinedTextField(
                value = query, onValueChange = { query = it }, singleLine = true,
                placeholder = { Text("Search by title or channel") },
                leadingIcon = { Icon(Icons.Outlined.Search, null, tint = c.textSecondary) },
                shape = RoundedCornerShape(10.dp),
                colors = OutlinedTextFieldDefaults.colors(unfocusedBorderColor = c.strokeStrong, focusedBorderColor = c.brand),
                modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
            )
            Row(Modifier.padding(horizontal = 16.dp), verticalAlignment = Alignment.CenterVertically) {
                Caption("${items.size} download${if (items.size == 1) "" else "s"} · ${Fmt.bytes(items.sumOf { it.size })}", Modifier.weight(1f))
                TextButton(onClick = { confirmClear = true }, enabled = items.isNotEmpty()) { Text("Clear history") }
            }
        }
        if (items.isEmpty()) item { EmptyState(Icons.Outlined.History, "No downloads yet", "Finished downloads are listed here.") }
        items(shown, key = { it.id }) { h ->
            Row(
                Modifier.fillMaxWidth().clickable { Share.open(context, h.uri, h.mime) }.padding(horizontal = 16.dp, vertical = 8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Thumb(h.thumbnail, h.isAudio)
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f)) {
                    Text(h.title, maxLines = 2, overflow = TextOverflow.Ellipsis, fontWeight = FontWeight.SemiBold, fontSize = 14.sp, color = c.text)
                    Caption(listOf(h.channel, h.label, Fmt.bytes(h.size)).filter { it.isNotBlank() }.joinToString(" · "), maxLines = 1)
                    Caption(DateFormat.getDateTimeInstance(DateFormat.MEDIUM, DateFormat.SHORT).format(Date(h.date)), maxLines = 1)
                }
                IconButton(onClick = { Share.shareFile(context, h.uri, h.mime, h.title) }) { Icon(Icons.Outlined.Share, "Share", tint = c.text) }
                IconButton(onClick = { toDelete = h }) { Icon(Icons.Outlined.Delete, "Delete", tint = c.text) }
            }
        }
        item { Spacer(Modifier.height(20.dp)) }
    }

    if (confirmClear) {
        AlertDialog(
            onDismissRequest = { confirmClear = false },
            title = { Text("Clear history?") },
            text = { Text("The list is cleared. Downloaded files stay in Downloads/VideoDesk.") },
            confirmButton = { TextButton({ services.history.clear(); confirmClear = false }) { Text("Clear") } },
            dismissButton = { TextButton({ confirmClear = false }) { Text("Cancel") } },
        )
    }
    toDelete?.let { h ->
        AlertDialog(
            onDismissRequest = { toDelete = null },
            title = { Text("Remove from history?") },
            text = { Text(h.title) },
            confirmButton = {
                TextButton({ MediaSaver.delete(context, h.uri); services.history.remove(h.id); toDelete = null }) { Text("Delete file too") }
            },
            dismissButton = { TextButton({ services.history.remove(h.id); toDelete = null }) { Text("Remove from list") } },
        )
    }
}

@Suppress("unused") private val spacing = Arrangement.spacedBy(8.dp)
