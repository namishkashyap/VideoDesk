package app.videodesk.ui

import android.app.Application
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import app.videodesk.VideoDeskApp
import app.videodesk.core.YtdlException
import kotlinx.coroutines.launch

/** App-wide state: the selected page, the setup banner, and first-run setup of the download engine. */
class MainViewModel(app: Application) : AndroidViewModel(app) {
    val services = (app as VideoDeskApp).services

    var tab by mutableIntStateOf(TAB_HOME)
    var banner by mutableStateOf<String?>(null)
        private set
    var bannerIsError by mutableStateOf(false)
        private set
    var engineReady by mutableStateOf(false)
        private set

    private var setupStarted = false

    /**
     * First launch: unpack Python/ffmpeg (a few seconds), then bring yt-dlp up to date. The copy bundled in the
     * library is from its release date and YouTube changes often, so it's updated once a day at most.
     */
    fun setup() {
        if (setupStarted) return
        setupStarted = true
        viewModelScope.launch {
            try {
                if (!services.ytdl.isReady) {
                    banner = "Setting up the download engine…"
                    bannerIsError = false
                }
                services.ytdl.ensureInit()
                engineReady = true
                val s = services.settings.current
                if (System.currentTimeMillis() - s.lastYtdlpUpdate > 24 * 3600 * 1000L) {
                    banner = "Updating yt-dlp…"
                    try {
                        services.ytdl.update(s.updateChannel)
                        services.settings.update { it.copy(lastYtdlpUpdate = System.currentTimeMillis()) }
                    } catch (e: YtdlException) {
                        // Not fatal: the bundled yt-dlp still works for many videos. Settings has a retry button.
                        banner = "Couldn't update yt-dlp (${e.message}). Downloads may fail until you update it in Settings."
                        bannerIsError = true
                        return@launch
                    }
                }
                banner = null
            } catch (e: Exception) {
                banner = e.message ?: "Couldn't start the download engine."
                bannerIsError = true
            }
        }
    }

    fun dismissBanner() { banner = null }

    companion object {
        const val TAB_HOME = 0
        const val TAB_ADVANCED = 1
        const val TAB_DOWNLOADS = 2
        const val TAB_HISTORY = 3
        const val TAB_SETTINGS = 4
    }
}
