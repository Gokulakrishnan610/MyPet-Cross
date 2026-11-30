package dev.nova.link

import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import java.io.BufferedReader
import java.io.File
import java.io.InputStreamReader
import java.util.Base64
import java.util.UUID
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertNotNull
import kotlin.test.assertTrue

/** Talks to the real Swift host from Mac NOVA. Set NOVA_MAC_HOST to the binary built by tools/run-mac-host.sh. */
class MacInteropTest {
    private class Host(val process: Process, val port: Int, val pairing: Pairing) : AutoCloseable {
        override fun close() { process.destroyForcibly() }
    }

    private fun startHost(allowControl: Boolean): Host? {
        val path = System.getenv("NOVA_MAC_HOST").orEmpty()
        if (path.isEmpty() || !File(path).exists()) { println("SKIPPED: NOVA_MAC_HOST is not set"); return null }
        val command = buildList { add(path); if (allowControl) add("--allow-control") }
        val process = ProcessBuilder(command).redirectErrorStream(false).start()
        val reader = BufferedReader(InputStreamReader(process.inputStream))
        var port = 0
        var code = ""
        repeat(2) {
            val line = reader.readLine() ?: error("Host exited early")
            if (line.startsWith("PORT ")) port = line.removePrefix("PORT ").trim().toInt()
            if (line.startsWith("CODE ")) code = line.removePrefix("CODE ").trim()
        }
        return Host(process, port, assertNotNull(Pairing.fromCode(code)))
    }

    private suspend fun Host.call(operation: Operation, id: String? = null, action: Action? = null, prompt: String? = null,
                                  pairing: Pairing = this.pairing, token: String = this.pairing.tokenBase64): Reply =
        NovaLinkClient.exchange(Request(token = token, operation = operation, id = id, action = action, prompt = prompt),
            "127.0.0.1", port, pairing)

    @Test fun chatRoundTrip() = runBlocking {
        startHost(false)?.use { host ->
            val id = UUID.randomUUID().toString().uppercase()
            val started = host.call(Operation.Submit, id, Action.Chat, "hello from kotlin")
            assertEquals(1, started.jobs.size)
            var last = started
            repeat(30) {
                if (last.jobs.single().state == JobState.Complete) return@repeat
                delay(150)
                last = host.call(Operation.Status)
            }
            assertEquals(JobState.Complete, last.jobs.single().state)
            assertEquals("Reply to hello from kotlin", last.jobs.single().result)
            // Submitting the same id again does not create a second job.
            assertEquals(1, host.call(Operation.Submit, id, Action.Chat, "hello from kotlin").jobs.size)
            // Remove and clear.
            assertTrue(host.call(Operation.RemoveJob, id).jobs.isEmpty())
        }
        Unit
    }

    @Test fun controlIsGated() = runBlocking {
        startHost(false)?.use { host ->
            val denied = host.call(Operation.Submit, UUID.randomUUID().toString(), Action.Automate, "open Notes")
            assertNotNull(denied.error)
            assertEquals(false, host.call(Operation.Status).allowsControl)
        }
        startHost(true)?.use { host ->
            val id = UUID.randomUUID().toString()
            host.call(Operation.Submit, id, Action.Automate, "Notes")
            var last = host.call(Operation.Status)
            repeat(30) {
                if (last.jobs.single().state == JobState.Complete) return@repeat
                delay(150); last = host.call(Operation.Status)
            }
            assertTrue(last.jobs.single().result.endsWith("Done"))
            assertEquals(true, last.allowsControl)
            assertTrue(host.call(Operation.ClearJobs, prompt = "finished").jobs.isEmpty())
        }
        Unit
    }

    @Test fun wrongCertificateAndTokenAreRejected() = runBlocking {
        startHost(false)?.use { host ->
            val wrongPin = Pairing(ByteArray(32) { 1 }, host.pairing.token)
            assertFailsWith<LinkException> { host.call(Operation.Status, pairing = wrongPin) }
            val wrongToken = Base64.getEncoder().encodeToString(ByteArray(32))
            assertFailsWith<LinkException> { host.call(Operation.Status, token = wrongToken) }
            // The right credentials still work afterwards.
            assertEquals(0, host.call(Operation.Status).jobs.size)
        }
        Unit
    }
}
