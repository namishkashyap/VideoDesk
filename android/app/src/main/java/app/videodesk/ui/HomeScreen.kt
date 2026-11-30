package app.videodesk.ui

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.ContentPaste
import androidx.compose.material.icons.outlined.Description
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.ExpandLess
import androidx.compose.material.icons.outlined.ExpandMore
import androidx.compose.material.icons.outlined.Image
import androidx.compose.material.icons.outlined.Link
import androidx.compose.material.icons.outlined.MusicNote
import androidx.compose.material.icons.outlined.Search
import androidx.compose.material.icons.outlined.Videocam
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CheckboxDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.videodesk.core.AudioFormat
import app.videodesk.core.Output
import app.videodesk.core.Share
import app.videodesk.core.TranscriptExport
import coil.compose.AsyncImage

@Composable
fun HomeScreen(vm: HomeViewModel, engineReady: Boolean, onOpenAdvanced: (String?) -> Unit, onShowDownloads: () -> Unit) {
    val c = Vd.colors
    val context = LocalContext.current
    var moreOptions by rememberSaveable { mutableStateOf(false) }

    Column(
        Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 20.dp, vertical = 24.dp),
    ) {
        // ---------------- Hero
        Text("Download from YouTube", fontSize = 28.sp, fontWeight = FontWeight.Bold, color = c.text,
            textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth())
        Spacer(Modifier.height(6.dp))
        Text("Paste a link and choose what to save.", fontSize = 16.sp, color = c.textSecondary,
            textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth())
        Spacer(Modifier.height(24.dp))

        // ---------------- Link + Analyze
        OutlinedTextField(
            value = vm.url,
            onValueChange = vm::onUrlChange,
            placeholder = { Text("youtube.com/watch?v=… or a playlist") },
            leadingIcon = { Icon(Icons.Outlined.Link, null, tint = c.textSecondary) },
            trailingIcon = {
                TextButton(onClick = vm::paste) {
                    Icon(Icons.Outlined.ContentPaste, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text("Paste")
                }
            },
            singleLine = true,
            shape = RoundedCornerShape(12.dp),
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri, imeAction = ImeAction.Go),
            keyboardActions = KeyboardActions(onGo = { vm.analyze() }),
            colors = OutlinedTextFieldDefaults.colors(unfocusedBorderColor = c.strokeStrong, focusedBorderColor = c.brand,
                unfocusedContainerColor = c.surface, focusedContainerColor = c.surface),
            modifier = Modifier.fillMaxWidth(),
        )
        Spacer(Modifier.height(12.dp))
        BrandOutlineButton("Analyze video", Icons.Outlined.Search, onClick = vm::analyze,
            enabled = !vm.fetching && vm.url.isNotBlank(), modifier = Modifier.fillMaxWidth())

        if (vm.fetching) {
            Spacer(Modifier.height(14.dp))
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(if (engineReady) "Analyzing video…" else "Starting the download engine…", color = c.brandText, modifier = Modifier.weight(1f))
                TextButton(onClick = vm::cancelFetch) { Text("Cancel") }
            }
            LinearProgressIndicator(Modifier.fillMaxWidth(), color = c.brand, trackColor = c.brandSoft)
        } else if (vm.info == null && vm.error == null) {
            Spacer(Modifier.height(10.dp))
            Caption("Works with videos, Shorts and playlists. Tip: share a video from the YouTube app to VideoDesk.")
        }

        vm.error?.let { Spacer(Modifier.height(14.dp)); ErrorBox(it) }

        // ---------------- Analyzed
        vm.info?.let { info ->
            Spacer(Modifier.height(18.dp))
            SuccessLine(if (info.isPlaylist) "Playlist analyzed" else "Video analyzed")
            Spacer(Modifier.height(10.dp))
            Text(info.title, fontSize = 19.sp, fontWeight = FontWeight.Bold, color = c.text)
            Spacer(Modifier.height(4.dp))
            Text(vm.infoLine, fontSize = 15.sp, color = c.textSecondary)
            if (!info.isPlaylist) {
                Row(Modifier.padding(top = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text(
                        "View video details", color = c.brandText, fontSize = 15.sp, textDecoration = TextDecoration.Underline,
                        modifier = Modifier.clickable { onOpenAdvanced(info.url) }.padding(vertical = 6.dp),
                    )
                    Spacer(Modifier.weight(1f))
                    TextButton(onClick = vm::saveThumbnail, enabled = !vm.thumbSaving) {
                        Icon(Icons.Outlined.Image, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp))
                        Text(if (vm.thumbSaving) "Saving…" else "Save thumbnail")
                    }
                }
            } else {
                Spacer(Modifier.height(12.dp))
                PlaylistPicker(vm)
            }
        }

        // ---------------- Video / Audio / Transcript
        Spacer(Modifier.height(22.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            OptionCard("Video", Icons.Outlined.Videocam, vm.output == Output.Video, true, { vm.output = Output.Video }, Modifier.weight(1f))
            OptionCard("Audio", Icons.Outlined.MusicNote, vm.output == Output.Audio, true, { vm.output = Output.Audio }, Modifier.weight(1f))
            OptionCard("Transcript", Icons.Outlined.Description, vm.output == Output.Transcript, vm.canTranscript,
                { vm.output = Output.Transcript }, Modifier.weight(1f))
        }
        Spacer(Modifier.height(20.dp))
        when (vm.output) {
            Output.Video -> Dropdown("Quality", vm.qualities, vm.quality, { it.label }, { vm.quality = it })
            Output.Audio -> Dropdown("Audio format", AudioFormat.entries, vm.audioFormat, { it.label }, { vm.audioFormat = it })
            Output.Transcript -> Dropdown("Language", vm.info?.captions.orEmpty(), vm.track, { it.label }, { vm.track = it },
                enabled = vm.info?.captions?.isNotEmpty() == true)
        }

        // ---------------- More options
        Row(
            Modifier.fillMaxWidth().padding(top = 10.dp).clip(RoundedCornerShape(8.dp)).clickable { moreOptions = !moreOptions }.padding(vertical = 8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text("More options", color = c.textSecondary, fontSize = 14.sp, modifier = Modifier.weight(1f))
            Icon(if (moreOptions) Icons.Outlined.ExpandLess else Icons.Outlined.ExpandMore, null, tint = c.textSecondary)
        }
        if (moreOptions) {
            if (vm.output == Output.Transcript) {
                Dropdown("File type", TranscriptExport.entries, vm.transcriptFormat, { it.name }, { vm.transcriptFormat = it })
                SwitchRow("Include timestamps", vm.timestamps, enabled = vm.transcriptFormat == TranscriptExport.TXT) { vm.timestamps = it }
            } else {
                if (vm.output == Output.Video) SwitchRow("Download subtitles (English)", vm.subtitles) { vm.subtitles = it }
                SwitchRow("Embed thumbnail", vm.embedThumbnail) { vm.embedThumbnail = it }
                SwitchRow("Embed metadata", vm.embedMetadata) { vm.embedMetadata = it }
            }
            Caption("Saves to Downloads/VideoDesk", Modifier.padding(top = 4.dp))
        }

        // ---------------- Download
        Spacer(Modifier.height(18.dp))
        PrimaryButton(vm.buttonText, Icons.Outlined.Download, onClick = vm::download, enabled = vm.canDownload,
            modifier = Modifier.fillMaxWidth(), height = 58.dp)
        Spacer(Modifier.height(12.dp))
        Text(vm.sizeText, color = c.textSecondary, fontSize = 15.sp, textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth())

        if (vm.saving) {
            Spacer(Modifier.height(12.dp))
            Text("Fetching captions…", color = c.brandText, textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth())
            LinearProgressIndicator(Modifier.fillMaxWidth().padding(top = 8.dp), color = c.brand, trackColor = c.brandSoft)
        }

        vm.message?.let { msg ->
            Spacer(Modifier.height(14.dp))
            Card(padding = 12.dp, modifier = Modifier.fillMaxWidth()) {
                Column {
                    SuccessLine(msg)
                    Row {
                        if (vm.showProgressLink) TextButton(onClick = onShowDownloads) { Text("View progress") }
                        vm.savedUri?.let { (uri, mime) ->
                            TextButton(onClick = { Share.open(context, uri, mime) }) { Text("Open") }
                            TextButton(onClick = { Share.shareFile(context, uri, mime, vm.info?.title ?: "Transcript") }) { Text("Share") }
                        }
                    }
                }
            }
        }
        Spacer(Modifier.height(24.dp))
    }
}

@Composable
private fun PlaylistPicker(vm: HomeViewModel) {
    val c = Vd.colors
    val entries = vm.info?.entries.orEmpty()
    Card(padding = 8.dp, modifier = Modifier.fillMaxWidth()) {
        Column {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Checkbox(
                    checked = vm.selected.size == entries.count { it.available } && entries.isNotEmpty(),
                    onCheckedChange = vm::selectAll,
                    colors = CheckboxDefaults.colors(checkedColor = c.brand),
                )
                Text("Select all", modifier = Modifier.weight(1f), color = c.text)
                Caption("${vm.selected.size} of ${entries.size} selected", Modifier.padding(end = 8.dp))
            }
            LazyColumn(Modifier.heightIn(max = 320.dp)) {
                items(entries, key = { it.index }) { e ->
                    Row(
                        Modifier.fillMaxWidth().clickable(enabled = e.available) { vm.toggle(e.url) }.padding(vertical = 4.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Checkbox(e.url in vm.selected, { vm.toggle(e.url) }, enabled = e.available,
                            colors = CheckboxDefaults.colors(checkedColor = c.brand))
                        AsyncImage(e.thumbnail, null, Modifier.size(width = 80.dp, height = 45.dp).clip(RoundedCornerShape(6.dp)))
                        Spacer(Modifier.width(10.dp))
                        Column(Modifier.weight(1f)) {
                            Text(e.title, maxLines = 2, overflow = TextOverflow.Ellipsis, fontSize = 14.sp, fontWeight = FontWeight.SemiBold, color = c.text)
                            Caption(listOf("#${e.index}", app.videodesk.core.Fmt.duration(e.duration)).filter { it.isNotBlank() }.joinToString(" · "), maxLines = 1)
                        }
                    }
                }
            }
        }
    }
}

@Composable
fun SwitchRow(label: String, checked: Boolean, enabled: Boolean = true, onChange: (Boolean) -> Unit) {
    val c = Vd.colors
    Row(Modifier.fillMaxWidth().padding(vertical = 4.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(label, color = if (enabled) c.text else c.textTertiary, fontSize = 15.sp, modifier = Modifier.weight(1f))
        Switch(checked, onChange, enabled = enabled, colors = SwitchDefaults.colors(checkedTrackColor = c.brand))
    }
}

@Suppress("unused") @Composable private fun Unused() { IconButton({}) {} }
