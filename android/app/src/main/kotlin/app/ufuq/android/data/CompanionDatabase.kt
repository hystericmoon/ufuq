package app.ufuq.android.data

import android.content.Context
import android.net.Uri
import androidx.room.Database
import androidx.room.Room
import androidx.room.RoomDatabase
import app.ufuq.core.sync.SyncEvent
import java.io.File
import kotlinx.coroutines.flow.Flow

@Database(
    entities = [
        ShelfItemEntity::class,
        ClipboardEntity::class,
        QuickNoteEntity::class,
        SyncEventEntity::class,
    ],
    version = 1,
    exportSchema = false,
)
abstract class CompanionDatabase : RoomDatabase() {
    abstract fun dao(): CompanionDao

    companion object {
        @Volatile
        private var INSTANCE: CompanionDatabase? = null

        fun getInstance(context: Context): CompanionDatabase =
            INSTANCE ?: synchronized(this) {
                INSTANCE ?: Room.databaseBuilder(
                    context.applicationContext,
                    CompanionDatabase::class.java,
                    "ufuq_companion.db",
                ).fallbackToDestructiveMigration(dropAllTables = true)
                    .build()
                    .also { INSTANCE = it }
            }
    }
}

class CompanionRepository(
    private val dao: CompanionDao,
    private val beamDir: File? = null,
) {
    val shelfItems: Flow<List<ShelfItemEntity>> = dao.observeShelfItems()
    val clipboardItems: Flow<List<ClipboardEntity>> = dao.observeClipboardItems()
    val quickNotes: Flow<List<QuickNoteEntity>> = dao.observeNotes()
    val syncEvents: Flow<List<SyncEventEntity>> = dao.observeSyncEvents()

    suspend fun addShelfItem(
        title: String,
        mimeType: String,
        uriString: String? = null,
        textContent: String? = null,
        byteSize: Long = 0L,
        sourceLabel: String = "This Phone",
    ) {
        dao.insertShelfItem(
            ShelfItemEntity(
                title = title,
                mimeType = mimeType,
                uriString = uriString,
                textContent = textContent,
                byteSize = byteSize,
                sourceLabel = sourceLabel,
            ),
        )
    }

    suspend fun toggleShelfPin(item: ShelfItemEntity) = dao.setShelfItemPinned(item.id, !item.isPinned)

    suspend fun deleteShelfItem(id: Long) {
        val uri = dao.getShelfItemUri(id)
        dao.deleteShelfItem(id)
        deleteCachedBeamFile(uri)
    }

    suspend fun clearUnpinnedShelf() {
        val uris = dao.getUnpinnedShelfUris()
        dao.clearUnpinnedShelfItems()
        uris.forEach(::deleteCachedBeamFile)
    }

    private fun deleteCachedBeamFile(uriString: String?) {
        val dir = beamDir ?: return
        val raw = uriString ?: return
        val uri = runCatching { Uri.parse(raw) }.getOrNull() ?: return
        val segments = uri.pathSegments
        if (segments.size == 2 && segments[0] == "beam") {
            val name = segments[1]
            if (name.isNotBlank() && !name.contains('/') && !name.contains("..")) {
                val target = File(dir, name)
                runCatching { if (target.exists()) target.delete() }
            }
        }
    }

    suspend fun addClipboardClip(content: String, originLabel: String = "This Phone") {
        val trimmed = content.trim()
        if (trimmed.isEmpty()) return
        val kind = classifyClip(trimmed)
        dao.insertClipboardItem(
            ClipboardEntity(
                content = trimmed,
                kind = kind,
                originLabel = originLabel,
            ),
        )
    }

    suspend fun toggleClipboardPin(item: ClipboardEntity) = dao.setClipboardPinned(item.id, !item.isPinned)
    suspend fun deleteClipboardItem(id: Long) = dao.deleteClipboardItem(id)
    suspend fun clearUnpinnedClipboard() = dao.clearUnpinnedClipboard()

    suspend fun saveNote(id: Long?, title: String, body: String, isPinned: Boolean = false) {
        val safeTitle = title.trim().ifEmpty { body.trim().lines().firstOrNull()?.take(42) ?: "Untitled Note" }
        val now = System.currentTimeMillis()
        if (id == null || id == 0L) {
            dao.insertNote(QuickNoteEntity(title = safeTitle, body = body.trim(), isPinned = isPinned, updatedAtMillis = now))
        } else {
            dao.updateNote(QuickNoteEntity(id = id, title = safeTitle, body = body.trim(), isPinned = isPinned, updatedAtMillis = now))
        }
    }

    suspend fun toggleNotePin(note: QuickNoteEntity) = dao.setNotePinned(note.id, !note.isPinned)
    suspend fun deleteNote(id: Long) = dao.deleteNote(id)

    suspend fun recordSyncEvent(event: SyncEvent) {
        dao.insertSyncEvent(
            SyncEventEntity(
                eventKey = "${event.seq}-${event.id}",
                seq = event.seq,
                moduleId = event.moduleId,
                title = event.title,
                message = event.message,
                isCritical = event.isCritical,
                createdAtMillis = event.createdAt.toEpochMilli(),
            ),
        )
        dao.pruneOldSyncEvents()
    }

    suspend fun clearSyncEvents() = dao.clearSyncEvents()

    internal fun classifyClip(text: String): String = when {
        text.startsWith("http://", ignoreCase = true) ||
            text.startsWith("https://", ignoreCase = true) ||
            text.startsWith("ufuq://", ignoreCase = true) -> "LINK"
        text.contains("{") && text.contains("}") ||
            text.contains("fun ") ||
            text.contains("const ") ||
            text.contains("import ") ||
            text.contains("=>") -> "CODE"
        else -> "TEXT"
    }
}
