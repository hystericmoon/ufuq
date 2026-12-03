package app.ufuq.android.data

import androidx.room.Dao
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.Query
import androidx.room.Update
import kotlinx.coroutines.flow.Flow

@Dao
interface CompanionDao {
    // Shelf & Beam items
    @Query("SELECT * FROM shelf_items ORDER BY isPinned DESC, createdAtMillis DESC")
    fun observeShelfItems(): Flow<List<ShelfItemEntity>>

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertShelfItem(item: ShelfItemEntity): Long

    @Query("UPDATE shelf_items SET isPinned = :pinned WHERE id = :id")
    suspend fun setShelfItemPinned(id: Long, pinned: Boolean)

    @Query("SELECT uriString FROM shelf_items WHERE id = :id")
    suspend fun getShelfItemUri(id: Long): String?

    @Query("SELECT uriString FROM shelf_items WHERE isPinned = 0 AND uriString IS NOT NULL")
    suspend fun getUnpinnedShelfUris(): List<String>

    @Query("DELETE FROM shelf_items WHERE id = :id")
    suspend fun deleteShelfItem(id: Long)

    @Query("DELETE FROM shelf_items WHERE isPinned = 0")
    suspend fun clearUnpinnedShelfItems()

    // Clipboard history
    @Query("SELECT * FROM clipboard_items ORDER BY isPinned DESC, createdAtMillis DESC")
    fun observeClipboardItems(): Flow<List<ClipboardEntity>>

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertClipboardItem(item: ClipboardEntity): Long

    @Query("UPDATE clipboard_items SET isPinned = :pinned WHERE id = :id")
    suspend fun setClipboardPinned(id: Long, pinned: Boolean)

    @Query("DELETE FROM clipboard_items WHERE id = :id")
    suspend fun deleteClipboardItem(id: Long)

    @Query("DELETE FROM clipboard_items WHERE isPinned = 0")
    suspend fun clearUnpinnedClipboard()

    // Quick Notes
    @Query("SELECT * FROM quick_notes ORDER BY isPinned DESC, updatedAtMillis DESC")
    fun observeNotes(): Flow<List<QuickNoteEntity>>

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertNote(note: QuickNoteEntity): Long

    @Update
    suspend fun updateNote(note: QuickNoteEntity)

    @Query("UPDATE quick_notes SET isPinned = :pinned WHERE id = :id")
    suspend fun setNotePinned(id: Long, pinned: Boolean)

    @Query("DELETE FROM quick_notes WHERE id = :id")
    suspend fun deleteNote(id: Long)

    // Sync event log (persisted locally for history when away from desktop)
    @Query("SELECT * FROM sync_events ORDER BY createdAtMillis DESC LIMIT 100")
    fun observeSyncEvents(): Flow<List<SyncEventEntity>>

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertSyncEvent(event: SyncEventEntity)

    @Query(
        "DELETE FROM sync_events WHERE eventKey NOT IN (" +
            "SELECT eventKey FROM sync_events ORDER BY createdAtMillis DESC LIMIT 200" +
        ")",
    )
    suspend fun pruneOldSyncEvents()

    @Query("DELETE FROM sync_events")
    suspend fun clearSyncEvents()
}
