package app.ufuq.android.data

import androidx.room.Entity
import androidx.room.PrimaryKey

@Entity(tableName = "shelf_items")
data class ShelfItemEntity(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val title: String,
    val mimeType: String,
    val uriString: String? = null,
    val textContent: String? = null,
    val byteSize: Long = 0L,
    val sourceLabel: String = "This Phone",
    val isPinned: Boolean = false,
    val createdAtMillis: Long = System.currentTimeMillis(),
)

@Entity(tableName = "clipboard_items")
data class ClipboardEntity(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val content: String,
    val kind: String, // "TEXT", "LINK", "CODE"
    val originLabel: String = "This Phone",
    val isPinned: Boolean = false,
    val createdAtMillis: Long = System.currentTimeMillis(),
)

@Entity(tableName = "quick_notes")
data class QuickNoteEntity(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val title: String,
    val body: String,
    val isPinned: Boolean = false,
    val updatedAtMillis: Long = System.currentTimeMillis(),
)

@Entity(tableName = "sync_events")
data class SyncEventEntity(
    @PrimaryKey val eventKey: String,
    val seq: Long,
    val moduleId: String,
    val title: String,
    val message: String,
    val isCritical: Boolean,
    val createdAtMillis: Long,
)
