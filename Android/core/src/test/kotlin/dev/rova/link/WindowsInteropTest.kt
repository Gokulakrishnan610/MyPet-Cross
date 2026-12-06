package dev.rova.link

import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import java.io.BufferedReader
import java.io.File
import java.io.InputStreamReader
import java.util.UUID
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertNotNull

/** Talks to the C# host. Set ROVA_WIN_HOST to Rova.TestHost.dll (see ../../tools/swift-client-interop.sh for the build). */
class WindowsInteropTest {
    @Test fun chatAgainstCSharpHost() = runBlocking {
        val dll = System.getenv("ROVA_WIN_HOST").orEmpty()
        if (dll.isEmpty() || !File(dll).exists()) { println("SKIPPED: ROVA_WIN_HOST is not set"); return@runBlocking }
        val process = ProcessBuilder("dotnet", dll).start()
        try {
            val reader = BufferedReader(InputStreamReader(process.inputStream))
            var port = 0; var code = ""
            repeat(2) {
                val line = reader.readLine() ?: error("Host exited early")
                if (line.startsWith("PORT ")) port = line.removePrefix("PORT ").trim().toInt()
                if (line.startsWith("CODE ")) code = line.removePrefix("CODE ").trim()
            }
            val pairing = assertNotNull(Pairing.fromCode(code))
            suspend fun call(op: Operation, id: String? = null, action: Action? = null, prompt: String? = null, p: Pairing = pairing) =
                RovaLinkClient.exchange(Request(token = p.tokenBase64, operation = op, id = id, action = action, prompt = prompt), "127.0.0.1", port, p)
            val id = UUID.randomUUID().toString().uppercase()
            call(Operation.Submit, id, Action.Chat, "hello from kotlin")
            var last = call(Operation.Status)
            repeat(30) { if (last.jobs.any { it.active }) { delay(150); last = call(Operation.Status) } }
            assertEquals("Reply to hello from kotlin", last.jobs.single().result)
            assertNotNull(call(Operation.Submit, UUID.randomUUID().toString(), Action.Automate, "Notes").error)
            assertFailsWith<LinkException> { call(Operation.Status, p = Pairing(ByteArray(32), pairing.token)) }
        } finally { process.destroyForcibly() }
    }
}
