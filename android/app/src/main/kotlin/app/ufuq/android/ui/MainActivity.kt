package app.ufuq.android.ui

import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.OpenableColumns
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.lifecycleScope
import app.ufuq.android.graph
import app.ufuq.android.ui.companion.UfuqCompanionApp
import app.ufuq.core.sync.PairingPayload
import kotlinx.coroutines.launch

class MainActivity : ComponentActivity() {
    private val openMediaAccess = mutableStateOf(false)
    private var pairRequests by mutableIntStateOf(0)
    private val pairLink = mutableStateOf<String?>(null)
    private var openTrayRequests by mutableIntStateOf(0)

    private fun handleIntent(intent: Intent?) {
        intent ?: return
        if (intent.action == ACTION_ALLOW_MEDIA) openMediaAccess.value = true
        if (intent.getBooleanExtra(EXTRA_OPEN_PAIRING, false)) pairRequests++
        if (intent.getBooleanExtra(EXTRA_OPEN_TRAY, false)) openTrayRequests++

        if (intent.action == Intent.ACTION_VIEW) {
            val data = intent.dataString
            if (data != null && data.startsWith(PairingPayload.LINK_PREFIX)) {
                pairLink.value = data
                pairRequests++
            }
        }

        if (intent.action == Intent.ACTION_SEND) {
            val uri = parcelableExtra<Uri>(intent, Intent.EXTRA_STREAM)
            val text = intent.getStringExtra(Intent.EXTRA_TEXT)
            if (uri != null) {
                stageSharedUris(listOf(uri))
            } else if (!text.isNullOrBlank()) {
                lifecycleScope.launch {
                    graph.companionRepository.addShelfItem(
                        title = text.trim().lines().firstOrNull()?.take(48) ?: "Shared text",
                        mimeType = "text/plain",
                        textContent = text.trim(),
                        byteSize = text.length.toLong(),
                        sourceLabel = "Share Sheet",
                    )
                    openTrayRequests++
                }
            }
        } else if (intent.action == Intent.ACTION_SEND_MULTIPLE) {
            val uris = parcelableArrayListExtra<Uri>(intent, Intent.EXTRA_STREAM).orEmpty()
            if (uris.isNotEmpty()) stageSharedUris(uris)
        }
    }

    private fun stageSharedUris(uris: List<Uri>) {
        lifecycleScope.launch {
            uris.forEach { uri ->
                val mime = contentResolver.getType(uri) ?: "application/octet-stream"
                var title = uri.lastPathSegment?.substringAfterLast('/') ?: "Shared item"
                var size = 0L
                runCatching {
                    contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE), null, null, null)?.use { c ->
                        if (c.moveToFirst()) {
                            val nIdx = c.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                            val sIdx = c.getColumnIndex(OpenableColumns.SIZE)
                            if (nIdx >= 0) c.getString(nIdx)?.takeIf { it.isNotBlank() }?.let { title = it }
                            if (sIdx >= 0) size = c.getLong(sIdx)
                        }
                    }
                    contentResolver.takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION)
                }
                graph.companionRepository.addShelfItem(
                    title = title,
                    mimeType = mime,
                    uriString = uri.toString(),
                    byteSize = size,
                    sourceLabel = "Share Sheet",
                )
            }
            openTrayRequests++
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        handleIntent(intent)
        setContent {
            UfuqCompanionApp(
                pairRequests = pairRequests,
                openMediaAccess = openMediaAccess,
                pairLink = pairLink,
                openTrayRequests = openTrayRequests,
            )
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handleIntent(intent)
    }

    override fun onStart() {
        super.onStart()
        graph.sync.acquire()
    }

    override fun onStop() {
        graph.sync.release()
        super.onStop()
    }

    @Suppress("DEPRECATION")
    private inline fun <reified T : android.os.Parcelable> parcelableExtra(intent: Intent, key: String): T? =
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            intent.getParcelableExtra(key, T::class.java)
        } else {
            intent.getParcelableExtra(key) as? T
        }

    @Suppress("DEPRECATION")
    private inline fun <reified T : android.os.Parcelable> parcelableArrayListExtra(intent: Intent, key: String): ArrayList<T>? =
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            intent.getParcelableArrayListExtra(key, T::class.java)
        } else {
            intent.getParcelableArrayListExtra(key)
        }

    companion object {
        const val ACTION_ALLOW_MEDIA = "app.ufuq.android.action.ALLOW_MEDIA"
        const val EXTRA_OPEN_PAIRING = "app.ufuq.android.extra.OPEN_PAIRING"
        const val EXTRA_OPEN_TRAY = "app.ufuq.android.extra.OPEN_TRAY"
    }
}
