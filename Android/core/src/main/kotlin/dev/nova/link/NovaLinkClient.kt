package dev.nova.link

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import java.io.DataInputStream
import java.io.EOFException
import java.net.InetSocketAddress
import java.net.Socket
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.X509Certificate
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLEngine
import javax.net.ssl.SSLSocket
import javax.net.ssl.X509ExtendedTrustManager

class LinkException(message: String) : Exception(message)

object Frames {
    const val MAX = 256_000

    fun encode(json: String): ByteArray {
        val body = json.toByteArray(Charsets.UTF_8)
        if (body.size > MAX) throw LinkException("The message is too large.")
        val n = body.size
        return byteArrayOf((n ushr 24).toByte(), (n ushr 16).toByte(), (n ushr 8).toByte(), n.toByte()) + body
    }

    fun read(input: DataInputStream): String {
        val n = try { input.readInt() } catch (_: EOFException) { throw LinkException("The Mac connection closed.") }
        if (n !in 1..MAX) throw LinkException("The Mac sent an invalid message.")
        val body = ByteArray(n)
        input.readFully(body)
        return String(body, Charsets.UTF_8)
    }
}

/**
 * Trusts exactly one certificate: the one whose SHA-256 matches the pairing code.
 * It extends X509ExtendedTrustManager so the platform does no host-name or chain checks of its own.
 */
internal class PinnedTrust(private val fingerprint: ByteArray) : X509ExtendedTrustManager() {
    private fun check(chain: Array<out X509Certificate>?) {
        val leaf = chain?.firstOrNull() ?: throw java.security.cert.CertificateException("No certificate.")
        val digest = MessageDigest.getInstance("SHA-256").digest(leaf.encoded)
        if (!MessageDigest.isEqual(digest, fingerprint)) {
            throw java.security.cert.CertificateException("This is not the Mac from the pairing code.")
        }
    }
    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) = check(chain)
    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?, socket: Socket?) = check(chain)
    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?, engine: SSLEngine?) = check(chain)
    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) = throw java.security.cert.CertificateException()
    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?, socket: Socket?) = throw java.security.cert.CertificateException()
    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?, engine: SSLEngine?) = throw java.security.cert.CertificateException()
    override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
}

object NovaLinkClient {
    /** One request and one reply over a fresh TLS 1.3 connection, pinned to the paired certificate. */
    suspend fun exchange(request: Request, host: String, port: Int, pairing: Pairing): Reply =
        withContext(Dispatchers.IO) {
            try {
                withTimeout(8_000) { exchangeBlocking(request, host, port, pairing) }
            } catch (e: kotlinx.coroutines.TimeoutCancellationException) {
                throw LinkException("The Mac did not respond. Check the pairing code and Wi-Fi.")
            }
        }

    private fun exchangeBlocking(request: Request, host: String, port: Int, pairing: Pairing): Reply {
        val context = SSLContext.getInstance("TLSv1.3")
        context.init(null, arrayOf(PinnedTrust(pairing.fingerprint)), SecureRandom())
        val plain = Socket()
        try {
            plain.connect(InetSocketAddress(host, port), 5_000)
            plain.soTimeout = 8_000
            val socket = context.socketFactory.createSocket(plain, host, port, true) as SSLSocket
            socket.enabledProtocols = arrayOf("TLSv1.3")
            socket.startHandshake()
            socket.outputStream.run {
                write(Frames.encode(NovaJson.encodeToString(Request.serializer(), request)))
                flush()
            }
            val json = Frames.read(DataInputStream(socket.inputStream.buffered()))
            return NovaJson.decodeFromString(Reply.serializer(), json)
        } catch (e: LinkException) {
            throw e
        } catch (e: javax.net.ssl.SSLException) {
            throw LinkException(e.cause?.message ?: e.message ?: "The secure connection failed.")
        } catch (e: java.io.IOException) {
            throw LinkException(e.message ?: "The connection failed.")
        } finally {
            runCatching { plain.close() }
        }
    }
}
