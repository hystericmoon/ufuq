package app.ufuq.core.sync

import app.ufuq.core.UsageResult
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URI
import java.net.URLEncoder
import java.time.Clock
import java.time.Duration
import java.time.Instant
import java.util.Base64
import kotlin.coroutines.cancellation.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.SerializationException

/** Reads the Mac's usage and agent status. A broken link is [UsageResult.Unavailable], never a throw. */
interface SyncClient {
    suspend fun snapshot(): UsageResult<SyncSnapshot>

    /** Long-polls (up to 30 s) for events after [since]; an empty batch means nothing happened. */
    suspend fun events(since: Long): UsageResult<SyncEventBatch>

    suspend fun beamItems(): UsageResult<SyncBeamList> = UsageResult.Unavailable("Not supported")

    suspend fun beamFile(id: String): UsageResult<ByteArray> = UsageResult.Unavailable("Not supported")

    suspend fun sendBeam(payload: SyncBeamPayload): UsageResult<SyncBeamAck> = UsageResult.Unavailable("Not supported")

    suspend fun sendCommand(command: SyncCommand): UsageResult<SyncCommandAck> = UsageResult.Unavailable("Not supported")
}

class TransportResponse(val status: Int, val body: ByteArray)

/** Blocking HTTP transport. Throws [IOException] when the Mac cannot be reached. */
fun interface SyncTransport {
    fun get(url: String, headers: Map<String, String>, readTimeoutMillis: Int): TransportResponse

    fun post(
        url: String,
        headers: Map<String, String>,
        body: ByteArray,
        readTimeoutMillis: Int,
    ): TransportResponse = throw UnsupportedOperationException("POST not supported")
}

/** The default transport, on `java.net.HttpURLConnection` (no third-party HTTP library). */
class HttpUrlTransport(private val connectTimeoutMillis: Int = 5_000) : SyncTransport {
    override fun get(url: String, headers: Map<String, String>, readTimeoutMillis: Int): TransportResponse =
        request("GET", url, headers, null, readTimeoutMillis)

    override fun post(
        url: String,
        headers: Map<String, String>,
        body: ByteArray,
        readTimeoutMillis: Int,
    ): TransportResponse = request("POST", url, headers, body, readTimeoutMillis)

    private fun request(
        method: String,
        url: String,
        headers: Map<String, String>,
        body: ByteArray?,
        readTimeoutMillis: Int,
    ): TransportResponse {
        val connection = URI(url).toURL().openConnection() as HttpURLConnection
        try {
            connection.requestMethod = method
            connection.connectTimeout = connectTimeoutMillis
            connection.readTimeout = readTimeoutMillis
            connection.useCaches = false
            headers.forEach { (name, value) -> connection.setRequestProperty(name, value) }
            if (body != null) {
                connection.doOutput = true
                connection.setRequestProperty("Content-Type", "application/octet-stream")
                connection.setFixedLengthStreamingMode(body.size)
                connection.outputStream.use { it.write(body) }
            }
            val status = connection.responseCode
            val stream = if (status in 200..299) connection.inputStream else connection.errorStream
            return TransportResponse(status, stream?.use { it.readBytes() } ?: ByteArray(0))
        } finally {
            connection.disconnect()
        }
    }
}

class HttpSyncClient(
    private val pairing: PairingPayload,
    private val sealer: SyncSealer,
    /** The address NSD resolved; falls back to the QR's host hint. */
    private val host: String = pairing.host,
    private val clock: Clock = Clock.systemUTC(),
    private val transport: SyncTransport = HttpUrlTransport(),
    /** Sent as `X-Ufuq-Client` so the Mac can show which phone is paired; null sends nothing. */
    clientName: String? = null,
) : SyncClient {
    private val clientHeader: String? = SyncProtocol.clientHeaderValue(clientName)

    override suspend fun snapshot(): UsageResult<SyncSnapshot> =
        fetch("/v1/snapshot", SNAPSHOT_TIMEOUT_MS) { text ->
            val snapshot = SyncJson.decodeFromString(SyncSnapshot.serializer(), text)
            Triple(snapshot, snapshot.version, snapshot.generatedAt)
        }

    override suspend fun events(since: Long): UsageResult<SyncEventBatch> =
        fetch("/v1/events?since=$since", EVENTS_TIMEOUT_MS) { text ->
            val batch = SyncJson.decodeFromString(SyncEventBatch.serializer(), text)
            Triple(batch, batch.version, batch.generatedAt)
        }

    override suspend fun beamItems(): UsageResult<SyncBeamList> =
        fetch("/v1/beam", SNAPSHOT_TIMEOUT_MS) { text ->
            val list = SyncJson.decodeFromString(SyncBeamList.serializer(), text)
            Triple(list, list.version, list.generatedAt)
        }

    override suspend fun beamFile(id: String): UsageResult<ByteArray> = withContext(Dispatchers.IO) {
        val encodedId = URLEncoder.encode(id, "UTF-8").replace("+", "%20")
        val response = try {
            transport.get("http://${hostForUrl(host)}:${pairing.port}/v1/beam/file?id=$encodedId", authHeaders(), BEAM_TIMEOUT_MS)
        } catch (e: CancellationException) {
            throw e
        } catch (e: IOException) {
            return@withContext UsageResult.Unavailable("Mac not reachable")
        }
        when {
            response.status == 401 -> UsageResult.Unavailable(PAIR_AGAIN)
            response.status != 200 -> UsageResult.Unavailable("Mac replied with HTTP ${response.status}")
            else -> try {
                UsageResult.Available(sealer.open(response.body))
            } catch (e: SealException) {
                UsageResult.Unavailable(PAIR_AGAIN)
            }
        }
    }

    override suspend fun sendBeam(payload: SyncBeamPayload): UsageResult<SyncBeamAck> = withContext(Dispatchers.IO) {
        val response = try {
            val plain = SyncJson.encodeToString(SyncBeamPayload.serializer(), payload).toByteArray(Charsets.UTF_8)
            val sealedBody = sealer.seal(plain)
            transport.post("http://${hostForUrl(host)}:${pairing.port}/v1/beam", authHeaders(), sealedBody, BEAM_TIMEOUT_MS)
        } catch (e: CancellationException) {
            throw e
        } catch (e: IOException) {
            return@withContext UsageResult.Unavailable("Mac not reachable")
        }
        when {
            response.status == 401 -> UsageResult.Unavailable(PAIR_AGAIN)
            response.status != 200 -> UsageResult.Unavailable("Mac replied with HTTP ${response.status}")
            else -> interpret(response.body) { text ->
                val ack = SyncJson.decodeFromString(SyncBeamAck.serializer(), text)
                Triple(ack, ack.version, ack.generatedAt)
            }
        }
    }

    override suspend fun sendCommand(command: SyncCommand): UsageResult<SyncCommandAck> = withContext(Dispatchers.IO) {
        val response = try {
            val plain = SyncJson.encodeToString(SyncCommand.serializer(), command).toByteArray(Charsets.UTF_8)
            val sealedBody = sealer.seal(plain)
            transport.post("http://${hostForUrl(host)}:${pairing.port}/v1/command", authHeaders(), sealedBody, BEAM_TIMEOUT_MS)
        } catch (e: CancellationException) {
            throw e
        } catch (e: IOException) {
            return@withContext UsageResult.Unavailable("Mac not reachable")
        }
        when {
            response.status == 401 -> UsageResult.Unavailable(PAIR_AGAIN)
            response.status != 200 -> UsageResult.Unavailable("Mac replied with HTTP ${response.status}")
            else -> interpret(response.body) { text ->
                val ack = SyncJson.decodeFromString(SyncCommandAck.serializer(), text)
                Triple(ack, ack.version, ack.generatedAt)
            }
        }
    }

    private fun authHeaders(): Map<String, String> {
        val token = Base64.getUrlEncoder().withoutPadding().encodeToString(
            sealer.seal("${SyncProtocol.AUTH_PREFIX}${clock.instant().epochSecond}".toByteArray(Charsets.UTF_8)),
        )
        return buildMap {
            put(SyncProtocol.AUTH_HEADER, token)
            clientHeader?.let { put(SyncProtocol.CLIENT_HEADER, it) }
        }
    }

    private suspend fun <T> fetch(
        path: String,
        timeoutMillis: Int,
        decode: (String) -> Triple<T, Int, Instant>,
    ): UsageResult<T> = withContext(Dispatchers.IO) {
        val response = try {
            transport.get("http://${hostForUrl(host)}:${pairing.port}$path", authHeaders(), timeoutMillis)
        } catch (e: CancellationException) {
            throw e
        } catch (e: IOException) {
            return@withContext UsageResult.Unavailable("Mac not reachable")
        }
        when {
            response.status == 401 -> UsageResult.Unavailable(PAIR_AGAIN)
            response.status != 200 -> UsageResult.Unavailable("Mac replied with HTTP ${response.status}")
            else -> interpret(response.body, decode)
        }
    }

    private fun <T> interpret(body: ByteArray, decode: (String) -> Triple<T, Int, Instant>): UsageResult<T> {
        val plain = try {
            sealer.open(body)
        } catch (e: SealException) {
            return UsageResult.Unavailable(PAIR_AGAIN)
        }
        val (value, version, generatedAt) = try {
            decode(plain.toString(Charsets.UTF_8))
        } catch (e: SerializationException) {
            return UsageResult.Unavailable("Unexpected reply from the Mac")
        } catch (e: IllegalArgumentException) {
            return UsageResult.Unavailable("Unexpected reply from the Mac")
        }
        if (version > SyncProtocol.VERSION) return UsageResult.Unavailable("Update Ufuq on this phone")
        val skew = Duration.between(generatedAt, clock.instant()).abs()
        if (skew.seconds > SyncProtocol.MAX_CLOCK_SKEW_SECONDS) {
            return UsageResult.Unavailable("Clocks differ by more than 5 minutes")
        }
        return UsageResult.Available(value)
    }

    private fun hostForUrl(host: String) = if (host.contains(':') && !host.startsWith("[")) "[$host]" else host

    companion object {
        const val PAIR_AGAIN = "Pair again"
        private const val SNAPSHOT_TIMEOUT_MS = 10_000
        private const val EVENTS_TIMEOUT_MS = 35_000
        private const val BEAM_TIMEOUT_MS = 60_000
    }
}
