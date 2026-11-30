package app.videodesk.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.outlined.ArrowBack
import androidx.compose.material.icons.automirrored.outlined.OpenInNew
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.outlined.ClosedCaption
import androidx.compose.material.icons.outlined.ContentCopy
import androidx.compose.material.icons.outlined.ContentPaste
import androidx.compose.material.icons.outlined.Description
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.Image
import androidx.compose.material.icons.outlined.Info
import androidx.compose.material.icons.outlined.Language
import androidx.compose.material.icons.outlined.Link
import androidx.compose.material.icons.outlined.Schedule
import androidx.compose.material.icons.outlined.Search
import androidx.compose.material.icons.outlined.Share
import androidx.compose.material.icons.outlined.Tune
import androidx.compose.material.icons.outlined.Tv
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CheckboxDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Tab
import androidx.compose.material3.SecondaryTabRow
import androidx.compose.material3.TabRowDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.videodesk.core.Fmt
import app.videodesk.core.MediaInfo
import app.videodesk.core.Share
import app.videodesk.core.TranscriptExport
import app.videodesk.core.Transcripts
import coil.compose.AsyncImage
import java.time.LocalDate
import java.time.format.DateTimeFormatter
import java.util.Locale

@Composable
fun AdvancedScreen(vm: AdvancedViewModel, onDownload: (String) -> Unit) {
    val video = vm.video
    if (video == null) {
        AdvancedStart(vm)
        return
    }

    val c = Vd.colors
    val listState = rememberLazyListState()

    // Follow playback: keep the line being spoken in view (items 0-1 are the info block and the controls).
    LaunchedEffect(vm.currentIndex) {
        val i = vm.currentIndex
        if (vm.followPlayback && vm.pane == Pane.Transcript && vm.search.isBlank() && i >= 0)
            listState.animateScrollToItem((2 + i - 1).coerceAtLeast(0))
    }

    Column(Modifier.fillMaxSize()) {
        // Link bar: "Video ready" + Change video
        Row(
            Modifier.fillMaxWidth().background(c.surface).padding(start = 16.dp, end = 8.dp, top = 6.dp, bottom = 6.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            if (vm.canGoBack) {
                Icon(Icons.AutoMirrored.Outlined.ArrowBack, "Back to list", tint = c.text,
                    modifier = Modifier.clip(CircleShape).clickable { vm.backToList() }.padding(6.dp))
                Spacer(Modifier.width(4.dp))
            }
            SuccessLine("Video ready")
            Spacer(Modifier.weight(1f))
            TextButton(onClick = vm::changeVideo) { Text("Change video") }
        }

        // Player (stays put while the transcript scrolls)
        Box(Modifier.fillMaxWidth().aspectRatio(16f / 9f).background(Color.Black)) {
            if (vm.playerActive) {
                YouTubePlayer(video.id, vm.playerStart, vm.seekRequests, vm::onPlaybackTime, vm::onPlayerError, Modifier.fillMaxSize())
            } else {
                AsyncImage(video.thumbnail, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop)
                Box(Modifier.fillMaxSize().background(Brush.verticalGradient(listOf(Color.Transparent, Color(0x99000000)))))
                if (vm.playerError == null) {
                    Box(
                        Modifier.align(Alignment.Center).size(64.dp).clip(CircleShape).background(Color(0xB3000000)).clickable { vm.play() },
                        contentAlignment = Alignment.Center,
                    ) { Icon(Icons.Filled.PlayArrow, "Play", tint = Color.White, modifier = Modifier.size(38.dp)) }
                    if (video.durationText.isNotEmpty()) {
                        Text(video.durationText, color = Color.White, fontSize = 12.sp,
                            modifier = Modifier.align(Alignment.BottomEnd).padding(10.dp).clip(RoundedCornerShape(5.dp)).background(Color(0xCC000000)).padding(horizontal = 6.dp, vertical = 2.dp))
                    }
                } else {
                    Column(Modifier.align(Alignment.Center).padding(20.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                        Text(vm.playerError!!, color = Color.White, textAlign = TextAlign.Center)
                        val ctx = LocalContext.current
                        TextButton(onClick = { Share.openUrl(ctx, video.url) }) { Text("Open on YouTube", color = Color.White) }
                    }
                }
            }
        }

        LazyColumn(state = listState, modifier = Modifier.weight(1f).fillMaxWidth()) {
            item(key = "info") { VideoInfoBlock(vm, video, onDownload) }
            when (vm.pane) {
                Pane.Transcript -> {
                    item(key = "controls") { TranscriptControls(vm) }
                    itemsIndexed(vm.visibleSegments, key = { _, s -> "s${s.index}" }) { _, s ->
                        SegmentRow(s.startText, s.text, current = s.index == vm.currentIndex) { vm.seek(s.start) }
                    }
                }
                Pane.Subtitles -> {
                    item(key = "controls") { SubtitleControls(vm, video) }
                    val q = vm.subtitleSearch.trim()
                    items(video.captions.filter { q.isEmpty() || it.label.contains(q, true) || it.lang.contains(q, true) }, key = { "t" + it.lang + it.isAuto }) { t ->
                        Row(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
                            Column(Modifier.weight(1f)) {
                                Text(t.name, color = c.text, fontSize = 15.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                                Caption("${t.lang} · ${t.kindLabel}")
                            }
                            TextButton(onClick = { vm.saveSubtitles(t, vtt = false) }, enabled = vm.working == null) { Text("SRT") }
                            TextButton(onClick = { vm.saveSubtitles(t, vtt = true) }, enabled = vm.working == null) { Text("VTT") }
                        }
                        Divider(Modifier.padding(horizontal = 16.dp))
                    }
                }
                Pane.Metadata -> item(key = "meta") { MetadataBlock(vm, video) }
            }
            item(key = "end") { Spacer(Modifier.height(24.dp)) }
        }
    }
}

/** Before a video is open: page title, link bar, and a playlist/channel's videos when that's what was pasted. */
@Composable
private fun AdvancedStart(vm: AdvancedViewModel) {
    val c = Vd.colors
    LazyColumn(Modifier.fillMaxSize().padding(horizontal = 16.dp)) {
        item {
            Row(Modifier.padding(top = 20.dp), verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Outlined.Tune, null, tint = c.text, modifier = Modifier.size(30.dp))
                Spacer(Modifier.width(12.dp))
                Column {
                    Text("Advanced features", fontSize = 24.sp, fontWeight = FontWeight.Bold, color = c.text)
                    Text("Explore transcripts, subtitles, and video details.", fontSize = 14.sp, color = c.textSecondary)
                }
            }
            Spacer(Modifier.height(16.dp))
            Card(padding = 12.dp, modifier = Modifier.fillMaxWidth()) {
                Column {
                    OutlinedTextField(
                        value = vm.url, onValueChange = { vm.url = it },
                        placeholder = { Text("Paste a video, playlist or channel link") },
                        leadingIcon = { Icon(Icons.Outlined.Link, null, tint = c.textSecondary) },
                        singleLine = true, shape = RoundedCornerShape(10.dp),
                        colors = OutlinedTextFieldDefaults.colors(unfocusedBorderColor = c.strokeStrong, focusedBorderColor = c.brand),
                        modifier = Modifier.fillMaxWidth(),
                    )
                    Spacer(Modifier.height(10.dp))
                    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                        SecondaryButton("Paste", Icons.Outlined.ContentPaste, onClick = vm::paste, modifier = Modifier.weight(1f))
                        BrandOutlineButton("Analyze", Icons.Outlined.Search, onClick = { vm.analyze() }, enabled = !vm.busy && vm.url.isNotBlank(), modifier = Modifier.weight(1f))
                    }
                    if (vm.busy) {
                        Spacer(Modifier.height(12.dp))
                        Text("Reading the link…", color = c.brandText, fontSize = 14.sp)
                        LinearProgressIndicator(Modifier.fillMaxWidth().padding(top = 6.dp), color = c.brand, trackColor = c.brandSoft)
                    }
                }
            }
            vm.error?.let { Spacer(Modifier.height(12.dp)); ErrorBox(it) }
            Spacer(Modifier.height(16.dp))
        }
        val list = vm.list
        if (list == null) {
            if (!vm.busy) item {
                Card(modifier = Modifier.fillMaxWidth()) {
                    Column(horizontalAlignment = Alignment.CenterHorizontally, modifier = Modifier.fillMaxWidth()) {
                        Box(Modifier.size(56.dp).clip(CircleShape).background(c.brandSoft), contentAlignment = Alignment.Center) {
                            Icon(Icons.Outlined.Description, null, tint = c.brand)
                        }
                        Spacer(Modifier.height(12.dp))
                        Text("Paste a link to get started", fontWeight = FontWeight.SemiBold, fontSize = 17.sp, color = c.text)
                        Spacer(Modifier.height(6.dp))
                        Text(
                            "A video opens with its player, a searchable transcript you can tap to jump through, subtitles in every language YouTube offers, and its details: views, engagement, tags, chapters and the most-replayed moments.",
                            color = c.textSecondary, fontSize = 14.sp, textAlign = TextAlign.Center,
                        )
                    }
                }
            }
        } else {
            item {
                SectionTitle(list.title)
                Caption(listOf(list.channel, "${list.entries.size} videos · tap one to open it").filter { it.isNotBlank() }.joinToString(" · "))
                Spacer(Modifier.height(8.dp))
            }
            items(list.entries, key = { it.index }) { e ->
                Row(
                    Modifier.fillMaxWidth().clip(RoundedCornerShape(8.dp)).clickable(enabled = e.available) { vm.openEntry(e.url) }.padding(vertical = 6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    AsyncImage(e.thumbnail, null, Modifier.size(width = 96.dp, height = 54.dp).clip(RoundedCornerShape(6.dp)), contentScale = ContentScale.Crop)
                    Spacer(Modifier.width(12.dp))
                    Column(Modifier.weight(1f)) {
                        Text(e.title, maxLines = 2, overflow = TextOverflow.Ellipsis, color = c.text, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
                        Caption(listOf("#${e.index}", Fmt.duration(e.duration)).filter { it.isNotBlank() }.joinToString(" · "))
                    }
                }
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun VideoInfoBlock(vm: AdvancedViewModel, video: MediaInfo, onDownload: (String) -> Unit) {
    val c = Vd.colors
    val ctx = LocalContext.current
    var expanded by rememberSaveable(video.id) { mutableStateOf(false) }
    Column(Modifier.padding(horizontal = 16.dp, vertical = 14.dp)) {
        SelectionContainer { Text(video.title, fontSize = 20.sp, fontWeight = FontWeight.Bold, color = c.text) }
        Spacer(Modifier.height(10.dp))
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(
                Modifier.size(40.dp).clip(CircleShape).background(Brush.linearGradient(listOf(Color(0xFF6C63FF), Color(0xFF3525E6)))),
                contentAlignment = Alignment.Center,
            ) { Text(video.channel.take(1).uppercase(), color = Color.White, fontWeight = FontWeight.SemiBold, fontSize = 17.sp) }
            Spacer(Modifier.width(12.dp))
            Column {
                Text(video.channel, color = c.text, fontSize = 16.sp)
                val sub = listOf(video.handle, video.subscribers?.let { Fmt.count(it) + " subscribers" } ?: "").filter { it.isNotBlank() }.joinToString(" · ")
                if (sub.isNotBlank()) Caption(sub, maxLines = 1)
            }
        }
        Spacer(Modifier.height(12.dp))
        FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            if (video.durationText.isNotEmpty()) Chip(video.durationText, Icons.Outlined.Schedule)
            video.maxHeight?.let { Chip(if (it >= 2160) "${it}p (4K)" else "${it}p", Icons.Outlined.Tv) }
            val lang = Transcripts.languageName(video.language).ifBlank { video.captions.firstOrNull { it.isAuto && !it.isTranslation }?.name ?: "" }
            if (lang.isNotBlank()) Chip(lang, Icons.Outlined.Language)
        }
        Spacer(Modifier.height(14.dp))
        Text("About this video", fontWeight = FontWeight.SemiBold, fontSize = 16.sp, color = c.text)
        Spacer(Modifier.height(4.dp))
        Text(
            video.description.ifBlank { "No description." }, color = c.textSecondary, fontSize = 14.sp,
            maxLines = if (expanded) Int.MAX_VALUE else 3, overflow = TextOverflow.Ellipsis,
            modifier = Modifier.clickable { expanded = !expanded },
        )
        Row(Modifier.padding(top = 6.dp), horizontalArrangement = Arrangement.spacedBy(4.dp)) {
            TextButton(onClick = { Share.openUrl(ctx, video.url) }) {
                Icon(Icons.AutoMirrored.Outlined.OpenInNew, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text("Open on YouTube")
            }
            TextButton(onClick = { onDownload(video.url) }) {
                Icon(Icons.Outlined.Download, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text("Download")
            }
        }
        TextButton(onClick = vm::saveThumbnail, enabled = vm.working == null) {
            Icon(Icons.Outlined.Image, null, Modifier.size(18.dp)); Spacer(Modifier.width(6.dp)); Text("Save thumbnail")
        }
        vm.working?.let {
            Text(it, color = c.brandText, fontSize = 14.sp)
            LinearProgressIndicator(Modifier.fillMaxWidth().padding(vertical = 6.dp), color = c.brand, trackColor = c.brandSoft)
        }
        vm.error?.let { ErrorBox(it, Modifier.padding(vertical = 6.dp)) }
        vm.message?.let { msg ->
            Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(vertical = 4.dp)) {
                Box(Modifier.weight(1f)) { SuccessLine(msg) }
                vm.savedUri?.let { (uri, mime) ->
                    TextButton(onClick = { Share.open(ctx, uri, mime) }) { Text("Open") }
                    TextButton(onClick = { Share.shareFile(ctx, uri, mime, video.title) }) { Text("Share") }
                }
            }
        }
        Spacer(Modifier.height(8.dp))
        val tabs = listOf(Pane.Transcript to Icons.Outlined.Description, Pane.Subtitles to Icons.Outlined.ClosedCaption, Pane.Metadata to Icons.Outlined.Info)
        SecondaryTabRow(
            selectedTabIndex = vm.pane.ordinal, containerColor = Color.Transparent, contentColor = c.brandText,
            indicator = { TabRowDefaults.SecondaryIndicator(Modifier.tabIndicatorOffset(vm.pane.ordinal, matchContentSize = false), height = 3.dp, color = c.brand) },
            divider = { Divider() },
        ) {
            tabs.forEach { (p, icon) ->
                Tab(selected = vm.pane == p, onClick = { vm.pane = p },
                    selectedContentColor = c.brandText, unselectedContentColor = c.text,
                    text = { Text(p.name, fontSize = 14.sp, maxLines = 1) }, icon = { Icon(icon, null, Modifier.size(20.dp)) })
            }
        }
    }
}

@Composable
private fun TranscriptControls(vm: AdvancedViewModel) {
    val c = Vd.colors
    val video = vm.video ?: return
    Column(Modifier.padding(horizontal = 16.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text("Transcript", fontSize = 21.sp, fontWeight = FontWeight.Bold, color = c.text)
            Spacer(Modifier.width(12.dp))
            vm.track?.let { Badge(it.kindLabel) }
        }
        Spacer(Modifier.height(10.dp))
        OutlinedTextField(
            value = vm.search, onValueChange = { vm.search = it }, singleLine = true,
            placeholder = { Text("Search transcript") },
            leadingIcon = { Icon(Icons.Outlined.Search, null, tint = c.textSecondary) },
            trailingIcon = {
                if (vm.search.isNotBlank()) {
                    val n = vm.visibleSegments.size
                    Caption(if (n == 0) "No matches" else if (n == 1) "1 match" else "$n matches", Modifier.padding(end = 12.dp))
                }
            },
            shape = RoundedCornerShape(10.dp),
            colors = OutlinedTextFieldDefaults.colors(unfocusedBorderColor = c.strokeStrong, focusedBorderColor = c.brand),
            modifier = Modifier.fillMaxWidth(),
        )
        Spacer(Modifier.height(10.dp))
        Dropdown(null, video.captions, vm.track, { it.label }, vm::selectTrack, enabled = video.captions.isNotEmpty())
        Row(Modifier.fillMaxWidth().padding(top = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            Text("Follow playback", color = c.textSecondary, fontSize = 15.sp, modifier = Modifier.weight(1f))
            Switch(vm.followPlayback, { vm.followPlayback = it }, colors = SwitchDefaults.colors(checkedTrackColor = c.brand))
        }
        // Export
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(top = 4.dp)) {
            Dropdown(null, TranscriptExport.entries, vm.exportFormat, { it.name }, { vm.exportFormat = it }, Modifier.width(110.dp))
            Checkbox(vm.timestamps, { vm.timestamps = it }, enabled = vm.exportFormat == TranscriptExport.TXT,
                colors = CheckboxDefaults.colors(checkedColor = c.brand))
            Text("Timestamps", color = c.text, fontSize = 14.sp)
        }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(top = 8.dp)) {
            SecondaryButton("Copy", Icons.Outlined.ContentCopy, vm::copyTranscript, Modifier.weight(1f), enabled = vm.segments.isNotEmpty())
            SecondaryButton("Share", Icons.Outlined.Share, vm::shareTranscript, Modifier.weight(1f), enabled = vm.segments.isNotEmpty())
        }
        PrimaryButton("Export transcript", null, vm::exportTranscript, Modifier.fillMaxWidth().padding(top = 8.dp),
            enabled = vm.segments.isNotEmpty() && vm.working == null, height = 46.dp)
        vm.transcriptStatus?.let {
            Spacer(Modifier.height(14.dp))
            if (vm.transcriptLoading) LinearProgressIndicator(Modifier.fillMaxWidth(), color = c.brand, trackColor = c.brandSoft)
            Text(it, color = c.textSecondary, textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth().padding(top = 8.dp))
        }
        if (vm.segments.isNotEmpty()) Caption("Tap a timestamp to jump to that moment.", Modifier.padding(top = 12.dp, bottom = 4.dp))
    }
}

@Composable
private fun SegmentRow(time: String, text: String, current: Boolean, onSeek: () -> Unit) {
    val c = Vd.colors
    Row(
        Modifier.fillMaxWidth().background(if (current) c.brandSoft else Color.Transparent).clickable(onClick = onSeek),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.width(3.dp).height(44.dp).background(if (current) c.brand else Color.Transparent))
        Row(
            Modifier.padding(start = 12.dp, top = 8.dp, bottom = 8.dp).clip(RoundedCornerShape(12.dp)).background(c.brandSoft)
                .border(if (current) 1.dp else 0.dp, if (current) c.brand else Color.Transparent, RoundedCornerShape(12.dp))
                .padding(horizontal = 10.dp, vertical = 3.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            if (current) { Icon(Icons.Filled.PlayArrow, null, tint = c.brandText, modifier = Modifier.size(14.dp)); Spacer(Modifier.width(3.dp)) }
            Text(time, color = c.brandText, fontWeight = FontWeight.SemiBold, fontSize = 13.sp)
        }
        Text(text, color = c.text, fontSize = 15.sp, modifier = Modifier.weight(1f).padding(horizontal = 14.dp, vertical = 8.dp))
    }
    Divider(Modifier.padding(start = 16.dp))
}

@Composable
private fun SubtitleControls(vm: AdvancedViewModel, video: MediaInfo) {
    val c = Vd.colors
    val own = video.captions.count { !it.isAuto }
    val translated = video.captions.count { it.isTranslation }
    Column(Modifier.padding(horizontal = 16.dp)) {
        Text("Subtitles", fontSize = 21.sp, fontWeight = FontWeight.Bold, color = c.text)
        Caption(
            if (video.captions.isEmpty()) "This video has no subtitles."
            else listOf(if (own > 0) "$own from the creator" else "none from the creator",
                if (video.captions.any { it.isAuto && !it.isTranslation }) "automatic captions" else "",
                if (translated > 0) "$translated auto-translated" else "").filter { it.isNotBlank() }.joinToString(" · "),
            Modifier.padding(top = 4.dp),
        )
        OutlinedTextField(
            value = vm.subtitleSearch, onValueChange = { vm.subtitleSearch = it }, singleLine = true,
            placeholder = { Text("Find a language") },
            leadingIcon = { Icon(Icons.Outlined.Search, null, tint = c.textSecondary) },
            shape = RoundedCornerShape(10.dp),
            colors = OutlinedTextFieldDefaults.colors(unfocusedBorderColor = c.strokeStrong, focusedBorderColor = c.brand),
            modifier = Modifier.fillMaxWidth().padding(vertical = 10.dp),
        )
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun MetadataBlock(vm: AdvancedViewModel, v: MediaInfo) {
    val c = Vd.colors
    val ctx = LocalContext.current
    Column(Modifier.padding(horizontal = 16.dp)) {
        Text("Metadata", fontSize = 21.sp, fontWeight = FontWeight.Bold, color = c.text)
        Caption("Title: ${v.title.length} characters" + if (v.title.length > 70) " · longer than ~70, so it's cut off in search" else "", Modifier.padding(top = 4.dp, bottom = 10.dp))

        val published = v.uploadDate?.let { runCatching { LocalDate.parse(it, DateTimeFormatter.BASIC_ISO_DATE) }.getOrNull() }
        val days = published?.let { java.time.temporal.ChronoUnit.DAYS.between(it, LocalDate.now()).coerceAtLeast(1) }
        val views = v.views
        val metrics = listOf(
            "Views" to (views?.let { Fmt.count(it) } ?: "—"),
            "Likes" to (v.likes?.let { Fmt.count(it) } ?: "—"),
            "Comments" to (v.comments?.let { Fmt.count(it) } ?: "—"),
            "Views per day" to (if (views != null && days != null) Fmt.count(views / days) else "—"),
            "Engagement" to (if (views != null && views > 0) Fmt.percent(((v.likes ?: 0) + (v.comments ?: 0)).toDouble() / views) else "—"),
            "Like rate" to (if (views != null && views > 0 && v.likes != null) Fmt.percent(v.likes.toDouble() / views) else "—"),
            "Views ÷ subscribers" to (if (views != null && (v.subscribers ?: 0) > 0) String.format(Locale.US, "%.2f×", views.toDouble() / v.subscribers!!) else "—"),
            "Length" to v.durationText.ifBlank { "—" },
        )
        metrics.chunked(2).forEach { row ->
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.padding(bottom = 8.dp)) {
                row.forEach { (label, value) ->
                    Column(Modifier.weight(1f).clip(RoundedCornerShape(10.dp)).background(c.surfaceAlt).padding(12.dp)) {
                        Caption(label, maxLines = 1)
                        Text(value, fontSize = 19.sp, fontWeight = FontWeight.SemiBold, color = c.text)
                    }
                }
            }
        }

        if (v.heatmap.size >= 5) {
            SectionTitle("Most replayed", Modifier.padding(top = 10.dp, bottom = 8.dp))
            val brand = c.brand
            Canvas(Modifier.fillMaxWidth().height(80.dp).clip(RoundedCornerShape(8.dp)).background(c.surfaceAlt)) {
                val total = v.duration ?: v.heatmap.last().second
                val path = Path().apply {
                    moveTo(0f, size.height)
                    v.heatmap.forEach { (s, e, value) ->
                        lineTo(((s + e) / 2 / total * size.width).toFloat(), (size.height - value * size.height * 0.95).toFloat())
                    }
                    lineTo(size.width, size.height); close()
                }
                drawPath(path, brand.copy(alpha = 0.35f))
                drawPath(path, brand, style = Stroke(width = 4f))
                drawLine(brand.copy(alpha = 0.2f), Offset(0f, size.height), Offset(size.width, size.height))
            }
            Row { Caption("start", Modifier.weight(1f)); Caption("end") }
        }

        SectionTitle("Details", Modifier.padding(top = 14.dp, bottom = 6.dp))
        val details = listOfNotNull(
            published?.let { "Published" to it.format(DateTimeFormatter.ofPattern("d MMM yyyy", Locale.ENGLISH)) },
            "Best quality" to (v.maxHeight?.let { "${it}p" + (v.maxFps?.takeIf { f -> f > 30 }?.let { f -> " ${f.toInt()}fps" } ?: "") + if (v.hdr) " HDR" else "" } ?: "—"),
            if (v.codecs.isNotEmpty()) "Codecs" to v.codecs.joinToString(" · ") else null,
            if (v.categories.isNotEmpty()) "Category" to v.categories.joinToString(", ") else null,
            "Language" to (Transcripts.languageName(v.language).ifBlank { "not set" }),
            "Captions" to "${v.captions.count { !it.isAuto }} from the creator" + if (v.captions.any { it.isAuto }) " · automatic: yes" else "",
            "Video ID" to v.id,
        )
        details.forEach { (k, value) ->
            Row(Modifier.padding(vertical = 3.dp)) {
                Text(k, color = c.textSecondary, fontSize = 14.sp, modifier = Modifier.width(110.dp))
                SelectionContainer { Text(value, color = c.text, fontSize = 14.sp) }
            }
        }

        Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 14.dp)) {
            SectionTitle("Tags", Modifier.weight(1f))
            if (v.tags.isNotEmpty()) TextButton(onClick = { Share.copy(ctx, v.tags.joinToString(", "), "Tags copied") }) { Text("Copy tags") }
        }
        if (v.tags.isEmpty()) Caption("No tags (the creator didn't add any, or YouTube hides them).")
        else FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.padding(top = 6.dp)) {
            v.tags.forEach { Text(it, color = c.brandText, fontSize = 13.sp, modifier = Modifier.clip(RoundedCornerShape(12.dp)).background(c.brandSoft).padding(horizontal = 10.dp, vertical = 3.dp)) }
        }

        if (v.chapters.isNotEmpty()) {
            SectionTitle("Chapters", Modifier.padding(top = 16.dp, bottom = 6.dp))
            v.chapters.forEach { ch ->
                Row(Modifier.fillMaxWidth().clickable { vm.seek(ch.start) }.padding(vertical = 5.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text(Fmt.clock(ch.start), color = c.brandText, fontWeight = FontWeight.SemiBold, fontSize = 13.sp,
                        modifier = Modifier.clip(RoundedCornerShape(12.dp)).background(c.brandSoft).padding(horizontal = 10.dp, vertical = 3.dp))
                    Spacer(Modifier.width(12.dp))
                    Text(ch.title, color = c.text, fontSize = 14.sp)
                }
            }
        }

        Row(verticalAlignment = Alignment.CenterVertically, modifier = Modifier.padding(top = 14.dp)) {
            SectionTitle("Description", Modifier.weight(1f))
            if (v.description.isNotBlank()) TextButton(onClick = { Share.copy(ctx, v.description, "Description copied") }) { Text("Copy") }
        }
        SelectionContainer { Text(v.description.ifBlank { "No description." }, color = c.text, fontSize = 14.sp) }
    }
}

@Suppress("unused") private fun unusedHeight() = Modifier.fillMaxHeight()
