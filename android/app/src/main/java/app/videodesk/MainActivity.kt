package app.videodesk

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.compose.runtime.getValue
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import app.videodesk.core.UrlTools
import app.videodesk.ui.AdvancedViewModel
import app.videodesk.ui.HomeViewModel
import app.videodesk.ui.MainScreen
import app.videodesk.ui.MainViewModel
import app.videodesk.ui.SettingsViewModel
import app.videodesk.ui.VideoDeskTheme

class MainActivity : ComponentActivity() {
    private val main: MainViewModel by viewModels()
    private val home: HomeViewModel by viewModels()
    private val advanced: AdvancedViewModel by viewModels()
    private val settingsVm: SettingsViewModel by viewModels()

    private val notificationPermission = registerForActivityResult(ActivityResultContracts.RequestPermission()) { }
    private val storagePermission = registerForActivityResult(ActivityResultContracts.RequestPermission()) { }

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge()
        super.onCreate(savedInstanceState)
        askPermissions()
        main.setup()
        if (savedInstanceState == null) handleIntent(intent)

        setContent {
            val settings by main.services.settings.state.collectAsStateWithLifecycle()
            VideoDeskTheme(settings.theme) {
                MainScreen(main, home, advanced, settingsVm)
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handleIntent(intent)
    }

    /** "Share → VideoDesk", "Open with VideoDesk", or a tap on a download notification. */
    private fun handleIntent(intent: Intent?) {
        intent ?: return
        intent.getIntExtra(EXTRA_TAB, -1).takeIf { it >= 0 }?.let { main.tab = it; return }
        val text = when (intent.action) {
            Intent.ACTION_SEND -> intent.getStringExtra(Intent.EXTRA_TEXT)
            Intent.ACTION_VIEW -> intent.dataString
            else -> null
        }
        val url = UrlTools.normalize(text) ?: return
        main.tab = MainViewModel.TAB_HOME
        home.openShared(url)
    }

    private fun askPermissions() {
        if (Build.VERSION.SDK_INT >= 33 &&
            ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) notificationPermission.launch(Manifest.permission.POST_NOTIFICATIONS)
        if (Build.VERSION.SDK_INT < 29 &&
            ContextCompat.checkSelfPermission(this, Manifest.permission.WRITE_EXTERNAL_STORAGE) != PackageManager.PERMISSION_GRANTED
        ) storagePermission.launch(Manifest.permission.WRITE_EXTERNAL_STORAGE)
    }

    companion object {
        const val EXTRA_TAB = "tab"
        const val TAB_DOWNLOADS = MainViewModel.TAB_DOWNLOADS
    }
}
