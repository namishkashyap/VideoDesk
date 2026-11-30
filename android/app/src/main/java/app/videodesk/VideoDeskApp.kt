package app.videodesk

import android.app.Application
import app.videodesk.core.DownloadManager
import app.videodesk.core.HistoryStore
import app.videodesk.core.SettingsStore
import app.videodesk.core.Ytdl

/** One instance of each service for the whole app (the Windows app's AppServices). */
class Services(app: Application) {
    val settings = SettingsStore(app)
    val history = HistoryStore(app)
    val ytdl = Ytdl(app)
    val downloads = DownloadManager(app, ytdl, settings, history)
}

class VideoDeskApp : Application() {
    lateinit var services: Services
        private set

    override fun onCreate() {
        super.onCreate()
        services = Services(this)
    }
}
