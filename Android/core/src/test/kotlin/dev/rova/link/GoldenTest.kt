package dev.rova.link

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class GoldenTest {
    private val dir = File("../../Protocol/golden")
    private fun text(name: String) = File(dir, name).readText()
    private fun tree(json: String): JsonElement = Json.parseToJsonElement(json)

    @Test fun requestsRoundTrip() {
        for (name in listOf("request-status.json", "request-submit-chat.json", "request-model-pull.json")) {
            val request = RovaJson.decodeFromString(Request.serializer(), text(name))
            assertEquals(tree(text(name)), tree(RovaJson.encodeToString(Request.serializer(), request)), name)
        }
    }

    @Test fun repliesRoundTrip() {
        for (name in listOf("reply-full.json", "reply-error.json")) {
            val reply = RovaJson.decodeFromString(Reply.serializer(), text(name))
            assertEquals(tree(text(name)), tree(RovaJson.encodeToString(Reply.serializer(), reply)), name)
        }
    }

    @Test fun fullReplyFields() {
        val reply = RovaJson.decodeFromString(Reply.serializer(), text("reply-full.json"))
        assertEquals(7, reply.revision)
        assertEquals(Action.Automate, reply.jobs.single().action)
        assertTrue(reply.jobs.single().active)
        assertEquals("qwen2.5:1.5b", reply.models?.single()?.name)
        assertEquals(true, reply.allowsControl)
    }

    @Test fun pairingLinkFromSwift() {
        val lines = text("pairing.txt").lines()
        val fromCode = assertNotNull(Pairing.fromCode(lines[0]))
        val scanned = assertNotNull(PairingLink.parse(lines[1]))
        assertEquals("Rova’s MacBook Pro", scanned.computerName)
        assertEquals(fromCode.code, scanned.pairing.code)
        assertTrue(fromCode.fingerprint.all { it == 0xAB.toByte() })
    }

    @Test fun plusIsNotASpace() {
        val pairing = Pairing(ByteArray(32) { 0xFB.toByte() }, ByteArray(32) { 0xFB.toByte() })
        assertTrue(pairing.code.contains('+') || pairing.code.contains('/'))
        val plusCode = Pairing(ByteArray(32) { 0xF8.toByte() }, ByteArray(32) { 0xF8.toByte() }).code
        assertTrue(plusCode.contains('+'))
        val scanned = assertNotNull(PairingLink.parse("rovalink://pair?n=Mac&c=" + plusCode.replace("=", "%3D")))
        assertEquals(plusCode, scanned.pairing.code)
    }

    @Test fun addressHintsFromSwiftAndOldLinksStillWork() {
        val lines = text("pairing.txt").lines()
        val hinted = assertNotNull(PairingLink.parse(lines[2]))
        assertEquals(listOf("192.168.1.20", "10.0.0.5"), hinted.hosts)
        assertEquals(50047, hinted.port)
        assertEquals("Test PC", hinted.computerName)
        // The older link without hints is still accepted.
        assertEquals(emptyList(), assertNotNull(PairingLink.parse(lines[1])).hosts)
        // Public or malformed addresses in a scanned code are never used.
        val bad = assertNotNull(PairingLink.parse(lines[2].replace("192.168.1.20,10.0.0.5", "8.8.8.8,999.1.1.1,192.168.1.5")))
        assertEquals(listOf("192.168.1.5"), bad.hosts)
    }

    @Test fun capabilitiesRoundTrip() {
        val reply = RovaJson.decodeFromString(Reply.serializer(), text("reply-capabilities.json"))
        assertEquals(listOf("chat", "search", "agent", "screen", "models"), reply.capabilities)
        assertEquals(tree(text("reply-capabilities.json")), tree(RovaJson.encodeToString(Reply.serializer(), reply)))
    }

    @Test fun badInputIsRejected() {
        assertNull(PairingLink.parse("rovalink://pair?c=bad"))
        assertNull(Pairing.fromCode("not base64!"))
    }

    @Test fun framing() {
        val bytes = Frames.encode("""{"a":1}""")
        assertEquals(7 + 4, bytes.size)
        assertEquals(7, bytes[3].toInt())
    }
}
