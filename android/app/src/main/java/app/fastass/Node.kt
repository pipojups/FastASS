package app.fastass

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.Uri
import android.os.Build
import android.provider.OpenableColumns
import android.provider.Settings
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import java.net.SocketTimeoutException
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.spec.ECGenParameterSpec
import java.util.Date
import java.util.concurrent.Semaphore
import javax.net.ssl.KeyManagerFactory
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import javax.security.auth.x500.X500Principal
import kotlin.concurrent.thread

class SendException(message: String) : Exception(message)

class Peer(val id: String, val name: String, val fp: String, val token: String, @Volatile var host: String, @Volatile var port: Int)

/** Сервер, клиент, сопряжение и поиск. Без интерфейса. */
class Node(private val ctx: Context) {
    private val prefs = ctx.getSharedPreferences("node", Context.MODE_PRIVATE)
    private val cm = ctx.getSystemService(ConnectivityManager::class.java)
    val id: String = prefs.getString("id", null) ?: randomHex(16).also { prefs.edit().putString("id", it).apply() }
    val inbox = Inbox(File(ctx.filesDir, "inbox"))
    private val peers = ArrayList<Peer>()
    private val history = ArrayDeque<HistoryEntry>()

    /** Приходит из фонового потока. */
    @Volatile var onReceived: (Item) -> Unit = {}

    private var server: ServerSocket? = null
    private var udp: DatagramSocket? = null
    @Volatile private var port = DEFAULT_PORT

    init {
        val a = JSONArray(prefs.getString("peers", "[]"))
        for (i in 0 until a.length()) a.getJSONObject(i).run {
            peers.add(Peer(getString("id"), getString("name"), getString("fp"), getString("token"), getString("host"), getInt("port")))
        }
    }

    // ---------- устройства ----------

    fun peers(): List<Peer> = synchronized(peers) { peers.toList() }
    var lastPeer: String?
        get() = prefs.getString("last", null)
        set(v) = prefs.edit().putString("last", v).apply()

    private fun savePeers() = synchronized(peers) {
        val a = JSONArray()
        peers.forEach {
            a.put(JSONObject().put("id", it.id).put("name", it.name).put("fp", it.fp).put("token", it.token).put("host", it.host).put("port", it.port))
        }
        prefs.edit().putString("peers", a.toString()).apply()
    }

    fun removePeer(id: String) {
        synchronized(peers) { peers.removeAll { it.id == id } }
        savePeers()
    }

    private fun setAddress(p: Peer, host: String, port: Int) {
        if (p.host == host && p.port == port) return
        p.host = host
        p.port = port
        savePeers()
    }

    fun history(): List<HistoryEntry> = synchronized(history) { history.toList() }
    private fun addHistory(outgoing: Boolean, name: String) = synchronized(history) {
        history.addFirst(HistoryEntry(outgoing, name))
        while (history.size > 10) history.removeLast()
    }

    // ---------- сертификат ----------

    /** Закрытый ключ создаётся в защищённом хранилище телефона и никогда его не покидает. */
    private val keyStore: KeyStore by lazy {
        KeyStore.getInstance("AndroidKeyStore").apply {
            load(null)
            if (!containsAlias("fastass")) KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC, "AndroidKeyStore").apply {
                initialize(
                    KeyGenParameterSpec.Builder("fastass", KeyProperties.PURPOSE_SIGN)
                        .setAlgorithmParameterSpec(ECGenParameterSpec("secp256r1"))
                        .setDigests(KeyProperties.DIGEST_NONE, KeyProperties.DIGEST_SHA256, KeyProperties.DIGEST_SHA384, KeyProperties.DIGEST_SHA512)
                        .setCertificateSubject(X500Principal("CN=device")) // виден всем в сети, поэтому нейтральный
                        .setCertificateNotBefore(Date(System.currentTimeMillis() - 86400000L))
                        .setCertificateNotAfter(Date(System.currentTimeMillis() + 30L * 365 * 86400000L))
                        .build()
                )
            }.generateKeyPair()
        }
    }
    private val fingerprint by lazy { sha256(keyStore.getCertificate("fastass").encoded) }

    // ---------- сервер ----------

    @Synchronized
    fun start() {
        if (server != null) return
        val s = try { ServerSocket(DEFAULT_PORT) } catch (_: IOException) { ServerSocket(0) }
        server = s
        port = s.localPort
        val slots = Semaphore(16)
        thread(name = "https", isDaemon = true) {
            val kmf = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm()).apply { init(keyStore, null) }
            val tls = SSLContext.getInstance("TLS").apply { init(kmf.keyManagers, null, null) }
            while (!s.isClosed) {
                slots.acquireUninterruptibly()
                val c = try { s.accept() } catch (_: IOException) {
                    slots.release()
                    if (!s.isClosed) Thread.sleep(500)
                    continue
                }
                thread(isDaemon = true) {
                    try { c.use { serve(tls, it) } } catch (_: IOException) { } catch (_: IllegalArgumentException) { } finally { slots.release() }
                }
            }
        }
        thread(name = "udp", isDaemon = true) { udpLoop(s) }
    }

    @Synchronized
    fun stop() {
        server?.close()
        udp?.close()
        server = null
        udp = null
    }

    private fun serve(tls: SSLContext, plain: Socket) {
        plain.soTimeout = 15000
        val host = plain.inetAddress.hostAddress ?: return
        (tls.socketFactory.createSocket(plain, host, plain.port, true) as SSLSocket).use { ssl ->
            ssl.useClientMode = false
            ssl.startHandshake()
            val status = handle(HttpMessage.read(ssl.inputStream.buffered(65536)), host)
            ssl.outputStream.write("HTTP/1.1 $status X\r\nConnection: close\r\nContent-Length: 0\r\n\r\n".toByteArray())
            ssl.outputStream.flush()
        }
    }

    private fun handle(req: HttpMessage, host: String): Int {
        val from = req.header("X-From")
        val peer = peers().find { it.id == from } ?: return 401
        if (!same(req.header("Authorization"), "Bearer " + peer.token)) return 401
        if (req.startLine.startsWith("POST /v1/hello ")) {
            val p = formDecode(req.smallBody())["port"]?.toIntOrNull() ?: return 400
            if (p !in 1..65535) return 400
            setAddress(peer, host, p)
            return 200
        }
        if (req.startLine.startsWith("POST /v1/item ")) {
            val kind = req.header("X-Kind")
            if (kind !in setOf("text", "photo", "file")) return 400
            if (kind == "text" && req.length > MAX_TEXT) return 413
            if (req.length > ctx.filesDir.usableSpace - 200L * 1024 * 1024) return 507
            val item = inbox.receive(req.body, req.length, kind, dec(req.header("X-Name")), peer.name)
            addHistory(false, if (kind == "text") preview(item.text()) else item.name)
            onReceived(item)
            return 200
        }
        return 404
    }

    // ---------- сопряжение ----------

    fun pair(qr: String): Peer {
        if (!qr.startsWith("fastass:1?")) throw SendException(ctx.getString(R.string.not_our_qr))
        val q = formDecode(qr.substringAfter('?'))
        val fp = q["f"] ?: ""
        val p = q["p"]?.toIntOrNull() ?: throw SendException(ctx.getString(R.string.bad_qr))
        start() // порт должен быть известен до сопряжения
        val name = Settings.Global.getString(ctx.contentResolver, Settings.Global.DEVICE_NAME) ?: Build.MODEL
        val body = formEncode("code" to (q["c"] ?: ""), "id" to id, "name" to name, "port" to port.toString(), "fp" to fingerprint).toByteArray()
        for (host in (q["h"] ?: "").split(',').filter { it.isNotEmpty() }.take(8)) {
            val r = try {
                httpsPost(host, p, fp, "/v1/pair", emptyList(), body.inputStream(), body.size.toLong(), 2500, ::bindLan)
            } catch (_: IOException) { continue }
            if (r.status != 200) throw SendException(ctx.getString(R.string.old_code))
            val peer = Peer(r.fields["id"] ?: "", r.fields["name"] ?: ctx.getString(R.string.pc), fp, r.fields["token"] ?: "", host, p)
            synchronized(peers) { peers.removeAll { it.id == peer.id }; peers.add(peer) }
            savePeers()
            lastPeer = peer.id
            return peer
        }
        throw SendException(ctx.getString(R.string.pc_silent))
    }

    // ---------- отправка ----------

    fun sendText(peer: Peer, text: String) {
        val b = text.toByteArray()
        if (b.size > MAX_TEXT) throw SendException(ctx.getString(R.string.too_big_text))
        send(peer, "text", "text", b.inputStream(), b.size.toLong(), preview(text)) {}
    }

    fun sendUri(peer: Peer, uri: Uri, progress: (Int) -> Unit = {}) {
        if (uri.scheme != "content") throw SendException(ctx.getString(R.string.cant_open))
        val cr = ctx.contentResolver
        var tmp: File? = null
        try {
            var name: String? = null
            cr.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { if (it.moveToFirst()) name = it.getString(0) }
            val label = name ?: uri.lastPathSegment ?: "file"
            val kind = if (cr.getType(uri)?.startsWith("image/") == true) "photo" else "file"
            val fd = cr.openAssetFileDescriptor(uri, "r") ?: throw SendException(ctx.getString(R.string.cant_open))
            fd.use {
                if (it.length >= 0) {
                    it.createInputStream().use { s -> send(peer, kind, label, s, it.length, label, progress) }
                } else { // размер неизвестен (облачные документы): сначала во временный файл
                    val t = File.createTempFile("send", null, ctx.cacheDir).also { f -> tmp = f }
                    it.createInputStream().use { s -> t.outputStream().use { o -> s.copyTo(o) } }
                    t.inputStream().use { s -> send(peer, kind, label, s, t.length(), label, progress) }
                }
            }
        } catch (_: SecurityException) { throw SendException(ctx.getString(R.string.no_access))
        } catch (_: IOException) { throw SendException(ctx.getString(R.string.cant_read))
        } finally { tmp?.delete() }
    }

    private fun send(peer: Peer, kind: String, name: String, body: InputStream, length: Long, label: String, progress: (Int) -> Unit) {
        ensureReachable(peer)
        var shown = -1
        val r = try {
            httpsPost(peer.host, peer.port, peer.fp, "/v1/item", auth(peer) + listOf("X-Kind" to kind, "X-Name" to enc(name)), body, length, 3000, ::bindLan) {
                val pct = (it * 100 / length).toInt()
                if (pct != shown) { shown = pct; progress(pct) }
            }
        } catch (_: IOException) { throw SendException(ctx.getString(R.string.lost)) }
        check(r, peer)
        lastPeer = peer.id
        addHistory(true, label)
    }

    private fun auth(p: Peer) = listOf("X-From" to id, "Authorization" to "Bearer " + p.token)

    private fun check(r: HttpResult, p: Peer) = when (r.status) {
        200 -> Unit
        401 -> throw SendException(ctx.getString(R.string.unlinked, p.name))
        507 -> throw SendException(ctx.getString(R.string.no_space, p.name))
        else -> throw SendException(ctx.getString(R.string.error_code, p.name, r.status))
    }

    /** Проверяет связь по известному адресу, при неудаче ищет устройство в сети. */
    fun ensureReachable(peer: Peer) {
        val r = hello(peer, peer.host, peer.port)
            ?: discover(peer.id, 3000) { host, port -> hello(peer, host, port, 1000) }
            ?: throw SendException(ctx.getString(R.string.offline, peer.name))
        check(r, peer)
    }

    private fun hello(p: Peer, host: String, toPort: Int, connectMs: Int = 2500): HttpResult? = try {
        val b = "port=$port".toByteArray()
        httpsPost(host, toPort, p.fp, "/v1/hello", auth(p), b.inputStream(), b.size.toLong(), connectMs, ::bindLan)
            .also { if (it.status == 200) setAddress(p, host, toPort) }
    } catch (_: IOException) { null }

    /** Сообщает связанным ПК свой адрес: после запуска и смены сети. */
    fun announce() = peers().forEach { try { ensureReachable(it) } catch (_: SendException) { } }

    // ---------- сеть ----------

    @Suppress("DEPRECATION")
    private fun lan(): Network? = cm.allNetworks.firstOrNull {
        val c = cm.getNetworkCapabilities(it)
        c != null && !c.hasTransport(NetworkCapabilities.TRANSPORT_VPN) &&
            (c.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) || c.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET))
    }

    private fun bindLan(s: Socket) { lan()?.bindSocket(s) }

    private fun udpLoop(owner: ServerSocket) {
        val s = try {
            DatagramSocket(null).apply { reuseAddress = true; bind(InetSocketAddress(DISCOVERY_PORT)) }
        } catch (_: IOException) { return } // без поиска, но по известным адресам работает
        synchronized(this) { if (owner.isClosed) { s.close(); return }; udp = s }
        val buf = ByteArray(200)
        while (!s.isClosed) try {
            val p = DatagramPacket(buf, buf.size)
            s.receive(p)
            if (String(p.data, 0, p.length, Charsets.US_ASCII) != "FASTASS1 Q $id") continue
            val a = "FASTASS1 A $id $port".toByteArray()
            s.send(DatagramPacket(a, a.size, p.socketAddress))
        } catch (_: IOException) { if (!s.isClosed) Thread.sleep(200) }
    }

    /** Перебирает ответы, пока attempt не вернёт результат: ответить может и чужой, и недоступный адрес. */
    private fun <T : Any> discover(peerId: String, timeoutMs: Int, attempt: (String, Int) -> T?): T? {
        val net = lan() ?: return null
        val q = "FASTASS1 Q $peerId".toByteArray()
        val prefix = "FASTASS1 A $peerId "
        try {
            DatagramSocket().use { s ->
                net.bindSocket(s)
                s.broadcast = true
                val targets = arrayListOf(InetAddress.getByName("255.255.255.255"))
                cm.getLinkProperties(net)?.linkAddresses?.map { it.address }?.filterIsInstance<Inet4Address>()?.forEach { ip ->
                    for (i in 1..255) targets.add(InetAddress.getByAddress(ip.address.also { it[3] = i.toByte() }))
                }
                targets.add(targets[0]) // broadcast ещё раз в конце
                // Порциями: если отправить всё разом, сеть захлёбывается и теряет нужный ответ.
                thread(isDaemon = true) {
                    for ((i, t) in targets.withIndex()) {
                        if (s.isClosed) break
                        try { s.send(DatagramPacket(q, q.size, t, DISCOVERY_PORT)) } catch (_: IOException) { }
                        if (i % 8 == 0) Thread.sleep(25)
                    }
                }
                val until = System.currentTimeMillis() + timeoutMs
                val buf = ByteArray(200)
                val tried = HashSet<InetSocketAddress>()
                while (true) {
                    val left = (until - System.currentTimeMillis()).toInt()
                    if (left <= 0) return null
                    s.soTimeout = left
                    val p = DatagramPacket(buf, buf.size)
                    s.receive(p)
                    val a = String(p.data, 0, p.length, Charsets.US_ASCII)
                    val port = if (a.startsWith(prefix)) a.substring(prefix.length).toIntOrNull() else null
                    if (port != null && port in 1..65535 && tried.size < 5 && tried.add(InetSocketAddress(p.address, port)))
                        attempt(p.address.hostAddress ?: continue, port)?.let { return it }
                }
            }
        } catch (_: SocketTimeoutException) { return null } catch (_: IOException) { return null }
    }

    companion object {
        const val DEFAULT_PORT = 47820
        const val DISCOVERY_PORT = 47821
        const val MAX_TEXT = 1024 * 1024
        fun preview(s: String) = s.replace(Regex("\\s+"), " ").trim().let { if (it.length > 60) it.take(60) + "…" else it }
    }
}
