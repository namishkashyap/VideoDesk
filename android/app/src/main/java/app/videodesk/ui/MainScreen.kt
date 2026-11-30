package app.videodesk.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.ArrowDownward
import androidx.compose.material.icons.outlined.Close
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.History
import androidx.compose.material.icons.outlined.Home
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.outlined.Tune
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Badge
import androidx.compose.material3.BadgedBox
import androidx.compose.material3.Icon
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.NavigationBarItemDefaults
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle

@Composable
fun MainScreen(main: MainViewModel, home: HomeViewModel, advanced: AdvancedViewModel, settingsVm: SettingsViewModel) {
    val jobs by main.services.downloads.jobs.collectAsStateWithLifecycle()
    val settings by main.services.settings.state.collectAsStateWithLifecycle()
    val active = jobs.count { it.isActive }
    val c = Vd.colors

    val openAdvanced: (String?) -> Unit = { url ->
        main.tab = MainViewModel.TAB_ADVANCED
        if (url != null) advanced.openUrl(url)
    }

    Scaffold(
        containerColor = c.page,
        contentWindowInsets = WindowInsets(0),
        topBar = { TopBar(onLogo = { main.tab = MainViewModel.TAB_HOME }) },
        bottomBar = {
            NavigationBar(containerColor = c.surface, tonalElevation = 0.dp) {
                val itemColors = NavigationBarItemDefaults.colors(
                    selectedIconColor = c.brandText, selectedTextColor = c.brandText, indicatorColor = c.brandSoft,
                    unselectedIconColor = c.textSecondary, unselectedTextColor = c.textSecondary,
                )
                NavigationBarItem(main.tab == MainViewModel.TAB_HOME, { main.tab = MainViewModel.TAB_HOME },
                    { Icon(Icons.Outlined.Home, null) }, label = { Text("Home") }, colors = itemColors)
                NavigationBarItem(main.tab == MainViewModel.TAB_ADVANCED, { openAdvanced(null) },
                    { Icon(Icons.Outlined.Tune, null) }, label = { Text("Advanced") }, colors = itemColors)
                NavigationBarItem(main.tab == MainViewModel.TAB_DOWNLOADS, { main.tab = MainViewModel.TAB_DOWNLOADS }, {
                    BadgedBox(badge = { if (active > 0) Badge(containerColor = c.brand) { Text("$active", color = Color.White) } }) {
                        Icon(Icons.Outlined.Download, null)
                    }
                }, label = { Text("Downloads") }, colors = itemColors)
                NavigationBarItem(main.tab == MainViewModel.TAB_HISTORY, { main.tab = MainViewModel.TAB_HISTORY },
                    { Icon(Icons.Outlined.History, null) }, label = { Text("History") }, colors = itemColors)
                NavigationBarItem(main.tab == MainViewModel.TAB_SETTINGS, { main.tab = MainViewModel.TAB_SETTINGS },
                    { Icon(Icons.Outlined.Settings, null) }, label = { Text("Settings") }, colors = itemColors)
            }
        },
    ) { padding ->
        Column(Modifier.fillMaxSize().padding(padding)) {
            main.banner?.let { text ->
                Row(
                    Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp).clip(RoundedCornerShape(10.dp))
                        .background(if (main.bannerIsError) c.dangerSoft else c.brandSoft).padding(start = 14.dp, top = 6.dp, bottom = 6.dp, end = 4.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(text, color = c.text, fontSize = 14.sp, modifier = Modifier.weight(1f))
                    if (main.bannerIsError) {
                        Icon(Icons.Outlined.Close, "Dismiss", tint = c.textSecondary,
                            modifier = Modifier.padding(6.dp).size(20.dp).clickable { main.dismissBanner() })
                    }
                }
            }
            Box(Modifier.weight(1f)) {
                when (main.tab) {
                    MainViewModel.TAB_HOME -> HomeScreen(home, engineReady = main.engineReady,
                        onOpenAdvanced = openAdvanced, onShowDownloads = { main.tab = MainViewModel.TAB_DOWNLOADS })
                    MainViewModel.TAB_ADVANCED -> AdvancedScreen(advanced, onDownload = { url ->
                        main.tab = MainViewModel.TAB_HOME; home.openShared(url)
                    })
                    MainViewModel.TAB_DOWNLOADS -> DownloadsScreen(main.services)
                    MainViewModel.TAB_HISTORY -> HistoryScreen(main.services)
                    MainViewModel.TAB_SETTINGS -> SettingsScreen(settingsVm)
                }
            }
        }
    }

    if (!settings.noticeAccepted) {
        AlertDialog(
            onDismissRequest = {},
            confirmButton = { TextButton({ main.services.settings.update { it.copy(noticeAccepted = true) } }) { Text("OK") } },
            title = { Text("Before you start") },
            text = { Text("Only download videos you own or have permission to use.\n\nVideoDesk runs on this phone. It has no ads, no analytics and no servers.") },
        )
    }
}

@Composable
private fun TopBar(onLogo: () -> Unit) {
    val c = Vd.colors
    Column(Modifier.background(c.surface).statusBarsPadding()) {
        Row(
            Modifier.fillMaxWidth().clickable(onClick = onLogo).padding(horizontal = 18.dp, vertical = 12.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Box(Modifier.size(36.dp).clip(RoundedCornerShape(9.dp)).background(c.brand), contentAlignment = Alignment.Center) {
                Icon(Icons.Filled.ArrowDownward, null, tint = Color.White, modifier = Modifier.size(22.dp))
            }
            Spacer(Modifier.width(12.dp))
            Text("VideoDesk", fontSize = 21.sp, fontWeight = FontWeight.Bold, color = c.text)
        }
        Divider()
    }
}
