package app.fastass

import java.io.EOFException
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.net.InetSocketAddress
import java.net.Socket
import java.net.URLDecoder
import java.net.URLEncoder
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import javax.net.ssl.X509TrustManager

fun ByteArray.hex() = joinToString("") { "%02x".format(it) }
fun sha256(b: ByteArray) = MessageDigest.getInstance("SHA-256").digest(b).hex()
fun randomHex(bytes: Int) = ByteArray(bytes).also { SecureRandom().nextBytes(it) }.hex()
fun same(a: String, b: String) = MessageDigest.isEqual(a.toByteArray(), b.toByteArray())

/** percent-encoding: пробел как %20, иначе ПК прочитает «+» */
fun enc(s: String): String = URLEncoder.encode(s, "UTF-8").replace("+", "%20")
fun dec(s: String): String = URLDecoder.decode(s.replace("+", "%2B"), "UTF-8")
fun formEncode(vararg kv: Pair<String, String>) = kv.joinToString("&") { it.first + "=" + enc(it.second) }
fun formDecode(s: String): Map<String, String> = s.trim().split('&').mapNotNull {
    val i = it.indexOf('=')
    if (i > 0) it.substring(0, i) to dec(it.substring(i + 1)) else null
}.toMap()

class HttpMessage(val startLine: String, val headers: Map<String, String>, val length: Long, val body: InputStream) {
    fun header(name: String) = headers[name.lowercase()] ?: ""

    fun smallBody(): String {
        if (length > 16384) throw IOException("тело слишком большое")
        val b = body.readNBytes(length.toInt())
        if (b.size.toLong() != length) throw EOFException()
        return b.toString(Charsets.UTF_8)
    }

    companion object {
        /** Поток должен быть буферизован. */
        fun read(s: InputStream): HttpMessage {
            val lines = ArrayList<String>()
            val sb = StringBuilder()
            var total = 0
            while (true) {
                val b = s.read()
                if (b < 0) throw EOFException()
                if (++total > 16384) throw IOException("заголовки слишком длинные")
                if (b == '\r'.code) continue
                if (b != '\n'.code) { sb.append(b.toChar()); continue }
                if (sb.isEmpty()) break
                lines.add(sb.toString())
                sb.clear()
            }
            if (lines.isEmpty()) throw IOException("пустой запрос")
            val h = lines.drop(1).filter { it.indexOf(':') > 0 }
                .associate { it.substringBefore(':').trim().lowercase() to it.substringAfter(':').trim() }
            val len = h["content-length"]?.toLongOrNull()
            if (len == null || len < 0) throw IOException("нет Content-Length")
            return HttpMessage(lines[0], h, len, s)
        }
    }
}

class HttpResult(val status: Int, val fields: Map<String, String>)

/** Доверяет ровно одному сертификату: тому, чей отпечаток получен при сопряжении. */
private class PinnedTrust(private val fp: String) : X509TrustManager {
    override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
        if (!same(sha256(chain[0].encoded), fp)) throw CertificateException("чужой сертификат")
    }
    override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) = throw CertificateException()
    override fun getAcceptedIssuers() = emptyArray<X509Certificate>()
}

/** POST по TLS. bind привязывает сокет к Wi-Fi, чтобы VPN и мобильный интернет не мешали. */
fun httpsPost(
    host: String, port: Int, fingerprint: String, path: String, headers: List<Pair<String, String>>,
    body: InputStream, length: Long, connectMs: Int, bind: (Socket) -> Unit, progress: (Long) -> Unit = {}
): HttpResult {
    val plain = Socket()
    try {
        bind(plain)
        plain.tcpNoDelay = true
        plain.connect(InetSocketAddress(host, port), connectMs)
        plain.soTimeout = 10000
        val ctx = SSLContext.getInstance("TLS").apply { init(null, arrayOf(PinnedTrust(fingerprint)), null) }
        (ctx.socketFactory.createSocket(plain, host, port, true) as SSLSocket).use { ssl ->
            ssl.startHandshake()
            val out: OutputStream = ssl.outputStream
            val head = buildString {
                append("POST $path HTTP/1.1\r\nHost: device\r\nConnection: close\r\n")
                headers.forEach { append(it.first).append(": ").append(it.second).append("\r\n") }
                append("Content-Length: $length\r\n\r\n")
            }
            out.write(head.toByteArray(Charsets.US_ASCII))
            val buf = ByteArray(65536)
            var sent = 0L
            while (sent < length) {
                val n = body.read(buf, 0, minOf(buf.size.toLong(), length - sent).toInt())
                if (n <= 0) throw EOFException("файл изменился во время отправки")
                out.write(buf, 0, n)
                sent += n
                progress(sent)
            }
            out.flush()
            ssl.soTimeout = 30000
            val r = HttpMessage.read(ssl.inputStream.buffered())
            val status = r.startLine.split(' ').getOrNull(1)?.toIntOrNull() ?: throw IOException("плохой ответ")
            return HttpResult(status, formDecode(r.smallBody()))
        }
    } finally {
        plain.close()
    }
}
