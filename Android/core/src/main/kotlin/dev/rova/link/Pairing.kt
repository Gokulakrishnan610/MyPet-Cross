package dev.rova.link

import java.net.URLDecoder
import java.util.Base64

/** The 32-byte certificate fingerprint and 32-byte secret from the Mac's pairing code. */
class Pairing(val fingerprint: ByteArray, val token: ByteArray) {
    init { require(fingerprint.size == 32 && token.size == 32) }

    val code: String get() = Base64.getEncoder().encodeToString(fingerprint + token)
    val tokenBase64: String get() = Base64.getEncoder().encodeToString(token)

    companion object {
        fun fromCode(text: String): Pairing? {
            val bytes = try { Base64.getDecoder().decode(text.trim()) } catch (_: IllegalArgumentException) { return null }
            if (bytes.size != 64) return null
            return Pairing(bytes.copyOfRange(0, 32), bytes.copyOfRange(32, 64))
        }
    }
}

/** `hosts` and `port` are optional address hints from the QR code, used when Wi-Fi discovery is blocked. */
class ScannedPairing(val pairing: Pairing, val computerName: String?, val hosts: List<String> = emptyList(), val port: Int? = null)

object PairingLink {
    /**
     * Accepts `rovalink://pair?n=Name&c=Code` or a bare pairing code.
     * A plus sign in the code is a real base64 character, so it is never turned into a space.
     */
    fun parse(text: String): ScannedPairing? {
        val trimmed = text.trim()
        if (trimmed.startsWith("rovalink://pair", ignoreCase = true)) {
            val query = trimmed.substringAfter('?', "")
            var name: String? = null
            var code: String? = null
            var hosts: List<String> = emptyList()
            var port: Int? = null
            for (part in query.split('&')) {
                val key = part.substringBefore('=')
                val value = decode(part.substringAfter('=', ""))
                if (key == "n") name = value
                if (key == "c") code = value
                if (key == "h") hosts = value.split(',').map { it.trim() }.filter { isPrivateIPv4(it) }.take(4)
                if (key == "p") port = value.toIntOrNull()?.takeIf { it in 1..65535 }
            }
            val pairing = code?.let { Pairing.fromCode(it) } ?: return null
            return ScannedPairing(pairing, name, hosts, port)
        }
        return Pairing.fromCode(trimmed)?.let { ScannedPairing(it, null) }
    }

    /** Only private network addresses are ever dialled from a scanned code. */
    fun isPrivateIPv4(text: String): Boolean {
        val parts = text.split('.').mapNotNull { it.toIntOrNull() }
        if (parts.size != 4 || text.split('.').size != 4 || parts.any { it !in 0..255 }) return false
        return parts[0] == 10 || (parts[0] == 172 && parts[1] in 16..31) || (parts[0] == 192 && parts[1] == 168)
    }

    private fun decode(value: String): String = URLDecoder.decode(value.replace("+", "%2B"), "UTF-8")
}
