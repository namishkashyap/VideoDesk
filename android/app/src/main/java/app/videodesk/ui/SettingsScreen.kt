package app.videodesk.ui

import android.app.Application
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Refresh
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewModelScope
import androidx.compose.runtime.remember
import androidx.compose.ui.platform.LocalContext
import app.videodesk.VideoDeskApp
import app.videodesk.core.AudioFormat
import app.videodesk.core.Output
import app.videodesk.core.Quality
import kotlinx.coroutines.launch

class SettingsViewModel(app: Application) : AndroidViewModel(app) {
    val services = (app as VideoDeskApp).services
    var version by mutableStateOf<String?>(null)
        private set
    var updating by mutableStateOf(false)
        private set
    var status by mutableStateOf<String?>(null)
        private set

    fun refresh() { viewModelScope.launch { runCatching { services.ytdl.ensureInit() }; version = services.ytdl.version() ?: "unknown" } }

    fun update() {
        viewModelScope.launch {
            updating = true
            val channel = services.settings.current.updateChannel
            status = "Checking for a newer yt-dlp…"
            try {
                val (before, after, same) = services.ytdl.update(channel)
                version = after
                services.settings.update { it.copy(lastYtdlpUpdate = System.currentTimeMillis()) }
                status = if (same) "Already up to date: $after ($channel)." else "Updated: ${before ?: "?"} → $after"
            } catch (e: Exception) {
                status = e.message ?: "Update failed."
            } finally {
                updating = false
            }
        }
    }
}

@Composable
fun SettingsScreen(vm: SettingsViewModel) {
    val s by vm.services.settings.state.collectAsStateWithLifecycle()
    val c = Vd.colors
    val store = vm.services.settings
    LaunchedEffect(Unit) { vm.refresh() }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Column(Modifier.padding(top = 4.dp, bottom = 4.dp)) {
            Text("Settings", fontSize = 26.sp, fontWeight = FontWeight.Bold, color = c.text)
            Text("yt-dlp updates, download defaults and appearance.", fontSize = 14.sp, color = c.textSecondary)
        }

        Card(modifier = Modifier.fillMaxWidth()) {
            Column {
                SectionTitle("yt-dlp engine")
                Caption("YouTube changes often. If downloads start failing, update yt-dlp here first.", Modifier.padding(top = 4.dp, bottom = 10.dp))
                Row {
                    Text("Installed version", color = c.textSecondary, modifier = Modifier.weight(1f))
                    Text(vm.version ?: "checking…", color = c.text, fontWeight = FontWeight.SemiBold)
                }
                Spacer(Modifier.height(10.dp))
                Dropdown("Update channel", listOf("stable", "nightly"), s.updateChannel,
                    { if (it == "stable") "Stable (recommended)" else "Nightly (fixes land here first)" },
                    { ch -> store.update { it.copy(updateChannel = ch) } })
                Spacer(Modifier.height(12.dp))
                PrimaryButton("Update yt-dlp", Icons.Outlined.Refresh, vm::update, Modifier.fillMaxWidth(), enabled = !vm.updating, height = 48.dp)
                if (vm.updating) LinearProgressIndicator(Modifier.fillMaxWidth().padding(top = 10.dp), color = c.brand, trackColor = c.brandSoft)
                vm.status?.let { Text(it, color = c.text, fontSize = 14.sp, modifier = Modifier.padding(top = 10.dp)) }
            }
        }

        Card(modifier = Modifier.fillMaxWidth()) {
            Column {
                SectionTitle("Downloads")
                Caption("Files are saved to Downloads/VideoDesk (Video, Audio, Transcripts and Subtitles folders).", Modifier.padding(top = 4.dp, bottom = 10.dp))
                Dropdown("Downloads at the same time", listOf(1, 2, 3), s.maxConcurrent, { it.toString() }, { n -> store.update { it.copy(maxConcurrent = n) } })
            }
        }

        Card(modifier = Modifier.fillMaxWidth()) {
            Column {
                SectionTitle("Defaults")
                Spacer(Modifier.height(8.dp))
                Dropdown("Default format", listOf(Output.Video, Output.Audio), runCatching { Output.valueOf(s.defaultOutput) }.getOrDefault(Output.Video),
                    { if (it == Output.Video) "Video (MP4)" else "Audio only" }, { o -> store.update { it.copy(defaultOutput = o.name) } })
                Spacer(Modifier.height(10.dp))
                Dropdown("Default video quality", Quality.entries, runCatching { Quality.valueOf(s.defaultQuality) }.getOrDefault(Quality.Best),
                    { it.label }, { q -> store.update { it.copy(defaultQuality = q.name) } })
                Spacer(Modifier.height(10.dp))
                Dropdown("Default audio format", AudioFormat.entries, runCatching { AudioFormat.valueOf(s.defaultAudio) }.getOrDefault(AudioFormat.Mp3),
                    { it.label }, { a -> store.update { it.copy(defaultAudio = a.name) } })
                Spacer(Modifier.height(6.dp))
                SwitchRow("Download subtitles (English)", s.subtitles) { v -> store.update { it.copy(subtitles = v) } }
                SwitchRow("Embed thumbnail", s.embedThumbnail) { v -> store.update { it.copy(embedThumbnail = v) } }
                SwitchRow("Embed metadata", s.embedMetadata) { v -> store.update { it.copy(embedMetadata = v) } }
            }
        }

        Card(modifier = Modifier.fillMaxWidth()) {
            Column {
                SectionTitle("Appearance")
                Spacer(Modifier.height(8.dp))
                Dropdown("Theme", listOf("System", "Light", "Dark"), s.theme, { it }, { t -> store.update { it.copy(theme = t) } })
            }
        }

        Column(Modifier.padding(horizontal = 4.dp, vertical = 4.dp)) {
            val ctx = LocalContext.current
            val appVersion = remember { runCatching { ctx.packageManager.getPackageInfo(ctx.packageName, 0).versionName }.getOrNull() ?: "" }
            Caption("VideoDesk $appVersion · yt-dlp ${vm.version ?: "…"}")
            Caption("Only download videos you own or have permission to use.")
        }
    }
}
