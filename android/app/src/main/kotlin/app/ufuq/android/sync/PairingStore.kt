package app.ufuq.android.sync

import android.content.Context
import android.util.Base64
import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import app.ufuq.core.sync.PairingPayload
import app.ufuq.core.sync.SyncProtocol
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import org.json.JSONArray
import org.json.JSONObject

private val Context.syncStore: DataStore<Preferences> by preferencesDataStore(name = "ufuq_sync")

/** Where paired desktops live. The sync loop watches both the active host and the full saved list. */
interface PairingSource {
    /** The active paired desktop, or null when unpaired (or the stored key can no longer be opened). */
    val pairing: Flow<PairingPayload?>

    /** All saved desktops in display order. */
    val pairings: Flow<List<PairingPayload>>
        get() = pairing.map { listOfNotNull(it) }
}

private data class StoredHostRecord(
    val deviceId: String,
    val host: String,
    val port: Int,
    val name: String? = null,
    val wrappedKey: String,
)

/**
 * Saved desktops in DataStore. Each pairing key is stored only as ciphertext from [KeyWrapper];
 * host, port, device id and name are not secret. Automatically migrates legacy single-host data.
 */
class PairingStore(
    private val store: DataStore<Preferences>,
    private val wrapper: KeyWrapper,
) : PairingSource {
    constructor(context: Context) : this(context.applicationContext.syncStore, KeystoreKeyWrapper())

    override val pairings: Flow<List<PairingPayload>> = store.data.map(::readList)

    override val pairing: Flow<PairingPayload?> = store.data.map { prefs ->
        val list = readList(prefs)
        if (list.isEmpty()) return@map null
        val activeId = prefs[ACTIVE_DEVICE_ID]
        list.firstOrNull { it.deviceId == activeId } ?: list.first()
    }

    suspend fun current(): PairingPayload? = pairing.first()

    suspend fun all(): List<PairingPayload> = pairings.first()

    suspend fun save(payload: PairingPayload) {
        val wrapped = Base64.encodeToString(wrapper.wrap(payload.keyBytes), Base64.NO_WRAP)
        store.edit { p ->
            val currentRecords = readRawRecords(p).filterNot { it.deviceId == payload.deviceId }.toMutableList()
            currentRecords.add(
                StoredHostRecord(
                    deviceId = payload.deviceId,
                    host = payload.host,
                    port = payload.port,
                    name = payload.name,
                    wrappedKey = wrapped,
                ),
            )
            p[SAVED_HOSTS] = encodeRecords(currentRecords)
            p[ACTIVE_DEVICE_ID] = payload.deviceId
            clearLegacyKeys(p)
        }
    }

    suspend fun select(deviceId: String) {
        store.edit { p ->
            val list = readRawRecords(p)
            if (list.any { it.deviceId == deviceId }) {
                p[ACTIVE_DEVICE_ID] = deviceId
            }
        }
    }

    suspend fun forget(deviceId: String) {
        store.edit { p ->
            val remaining = readRawRecords(p).filterNot { it.deviceId == deviceId }
            clearLegacyKeys(p)
            if (remaining.isEmpty()) {
                p.remove(SAVED_HOSTS)
                p.remove(ACTIVE_DEVICE_ID)
            } else {
                p[SAVED_HOSTS] = encodeRecords(remaining)
                if (p[ACTIVE_DEVICE_ID] == deviceId) {
                    p[ACTIVE_DEVICE_ID] = remaining.first().deviceId
                }
            }
        }
    }

    suspend fun forget() {
        store.edit { it.clear() }
    }

    private fun readList(p: Preferences): List<PairingPayload> =
        readRawRecords(p).mapNotNull(::unwrapRecord)

    private fun readRawRecords(p: Preferences): List<StoredHostRecord> {
        val encoded = p[SAVED_HOSTS]
        if (!encoded.isNullOrBlank()) {
            val parsed = decodeRecords(encoded)
            if (parsed != null) return parsed
        }
        val legacy = readLegacyRecord(p)
        return listOfNotNull(legacy)
    }

    private fun encodeRecords(records: List<StoredHostRecord>): String {
        val arr = JSONArray()
        records.forEach { r ->
            val obj = JSONObject()
                .put("deviceId", r.deviceId)
                .put("host", r.host)
                .put("port", r.port)
                .put("wrappedKey", r.wrappedKey)
            if (r.name != null) obj.put("name", r.name)
            arr.put(obj)
        }
        return arr.toString()
    }

    private fun decodeRecords(raw: String): List<StoredHostRecord>? = runCatching {
        val arr = JSONArray(raw)
        buildList(arr.length()) {
            for (i in 0 until arr.length()) {
                val obj = arr.getJSONObject(i)
                add(
                    StoredHostRecord(
                        deviceId = obj.getString("deviceId"),
                        host = obj.getString("host"),
                        port = obj.getInt("port"),
                        name = if (obj.has("name") && !obj.isNull("name")) obj.getString("name") else null,
                        wrappedKey = obj.getString("wrappedKey"),
                    ),
                )
            }
        }
    }.getOrNull()

    private fun readLegacyRecord(p: Preferences): StoredHostRecord? {
        val deviceId = p[DEVICE_ID] ?: return null
        val host = p[HOST] ?: return null
        val port = p[PORT] ?: return null
        val wrapped = p[WRAPPED_KEY] ?: return null
        return StoredHostRecord(
            deviceId = deviceId,
            host = host,
            port = port,
            name = p[NAME],
            wrappedKey = wrapped,
        )
    }

    private fun unwrapRecord(record: StoredHostRecord): PairingPayload? {
        val wrapped = runCatching { Base64.decode(record.wrappedKey, Base64.NO_WRAP) }.getOrNull() ?: return null
        val key = wrapper.unwrap(wrapped)?.takeIf { it.size == SyncProtocol.KEY_LENGTH } ?: return null
        return PairingPayload(
            v = SyncProtocol.VERSION,
            host = record.host,
            port = record.port,
            deviceId = record.deviceId,
            key = java.util.Base64.getUrlEncoder().withoutPadding().encodeToString(key),
            name = record.name,
        )
    }

    private fun clearLegacyKeys(p: androidx.datastore.preferences.core.MutablePreferences) {
        p.remove(DEVICE_ID)
        p.remove(HOST)
        p.remove(PORT)
        p.remove(NAME)
        p.remove(WRAPPED_KEY)
    }

    private companion object {
        val SAVED_HOSTS = stringPreferencesKey("saved_hosts")
        val ACTIVE_DEVICE_ID = stringPreferencesKey("active_device_id")

        // Legacy v1 single-host keys (auto-migrated on save/forget)
        val DEVICE_ID = stringPreferencesKey("device_id")
        val HOST = stringPreferencesKey("host")
        val PORT = intPreferencesKey("port")
        val NAME = stringPreferencesKey("name")
        val WRAPPED_KEY = stringPreferencesKey("wrapped_key")
    }
}
