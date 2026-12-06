package dev.rova.app

import android.app.Application
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import dev.rova.link.Action
import dev.rova.link.Job
import dev.rova.link.LinkException
import dev.rova.link.ModelInfo
import dev.rova.link.RovaLinkClient
import dev.rova.link.Operation
import dev.rova.link.Pairing
import dev.rova.link.PairingLink
import dev.rova.link.Reply
import dev.rova.link.Request
import dev.rova.link.RuntimeInfo
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import java.util.Base64
import java.util.UUID

class LinkViewModel(app: Application) : AndroidViewModel(app) {
    val discovery = Discovery(app)

    var computer by mutableStateOf<FoundComputer?>(null); private set
    private var pairing: Pairing? = null
    private var revision = 0
    private var linkId = UUID.randomUUID()

    var connected by mutableStateOf(false); private set
    var jobs by mutableStateOf<List<Job>>(emptyList()); private set
    var models by mutableStateOf<List<ModelInfo>>(emptyList()); private set
    var runtime by mutableStateOf<RuntimeInfo?>(null); private set
    var allowsControl by mutableStateOf(false); private set
    var capabilities by mutableStateOf<List<String>?>(null); private set

    /** A host that does not list its abilities (an older one) is assumed to do everything. */
    fun can(feature: String): Boolean = capabilities?.contains(feature) ?: true
    var notice by mutableStateOf(""); private set
    var screen by mutableStateOf<Bitmap?>(null); private set

    /**
     * Connects from a scanned QR link. It tries the addresses printed in the QR code first, so it also works on Wi-Fi
     * that blocks discovery, then falls back to finding the computer on the network. The certificate is always checked
     * against the pairing code, so a wrong address can never be trusted.
     */
    fun connect(text: String) {
        val scanned = PairingLink.parse(text)
        if (scanned == null) { notice = "That is not a Rova pairing code."; return }
        notice = "Connecting…"
        viewModelScope.launch {
            val port = scanned.port
            if (port != null) {
                for (host in scanned.hosts) {
                    if (tryConnect(FoundComputer(scanned.computerName ?: host, host, port), scanned.pairing)) return@launch
                }
            }
            notice = "Looking for your computer on the network…"
            val match = withTimeoutOrNull(6_000) {
                discovery.computers.first { list -> list.any { it.name == scanned.computerName } || list.size == 1 }
            }?.let { list -> list.firstOrNull { it.name == scanned.computerName } ?: list.firstOrNull() }
            if (match == null) {
                notice = "Could not reach that computer. Check that both are on the same Wi-Fi and that the computer is still sharing."
                return@launch
            }
            if (!tryConnect(match, scanned.pairing)) { /* the reason is already in notice */ }
        }
    }

    private suspend fun tryConnect(target: FoundComputer, pair: Pairing): Boolean {
        computer = target; pairing = pair; revision = 0
        if (request(Operation.Status)) { connected = true; notice = ""; return true }
        pairing = null; computer = null
        return false
    }

    /** For networks where nothing else works: type the computer's address (for example 192.168.1.20:50047) and the code. */
    fun connectManually(address: String, code: String) {
        val pair = Pairing.fromCode(code)
        val host = address.substringBeforeLast(':', "").trim()
        val port = address.substringAfterLast(':', "").trim().toIntOrNull()
        if (pair == null) { notice = "That is not a Rova pairing code."; return }
        if (!PairingLink.isPrivateIPv4(host) || port == null || port !in 1..65535) {
            notice = "Enter the address like 192.168.1.20:50047 (a private network address and the port)."
            return
        }
        notice = "Connecting…"
        viewModelScope.launch { tryConnect(FoundComputer(host, host, port), pair) }
    }

    fun connectTo(found: FoundComputer, code: String) {
        val pair = Pairing.fromCode(code)
        if (pair == null) { notice = "That is not a Rova pairing code."; return }
        computer = found; pairing = pair; revision = 0
        viewModelScope.launch { if (request(Operation.Status)) { connected = true; notice = "" } else pairing = null }
    }

    fun disconnect() {
        linkId = UUID.randomUUID(); connected = false; pairing = null; computer = null
        jobs = emptyList(); models = emptyList(); runtime = null; allowsControl = false; capabilities = null; screen = null; notice = ""
    }

    suspend fun request(op: Operation, id: String? = null, action: Action? = null, prompt: String? = null): Boolean {
        val target = computer ?: return false
        val pair = pairing ?: return false
        val link = linkId
        return try {
            val reply = RovaLinkClient.exchange(
                Request(token = pair.tokenBase64, operation = op, id = id, action = action, prompt = prompt), target.host, target.port, pair)
            if (link != linkId) return false
            apply(reply)
            reply.error == null
        } catch (e: LinkException) {
            if (link == linkId) notice = e.message ?: "The connection failed."
            false
        }
    }

    private fun apply(reply: Reply) {
        if (reply.revision < revision) return
        revision = reply.revision
        if (reply.error == null) jobs = reply.jobs
        notice = reply.error ?: ""
        reply.models?.let { models = it }
        reply.runtime?.let { runtime = it }
        reply.allowsControl?.let { allowsControl = it }
        reply.capabilities?.let { capabilities = it }
    }

    fun submit(action: Action, prompt: String) { viewModelScope.launch { request(Operation.Submit, UUID.randomUUID().toString().uppercase(), action, prompt) } }
    fun submitTracked(action: Action, prompt: String, onId: (String) -> Unit) {
        val id = UUID.randomUUID().toString().uppercase()
        onId(id)
        viewModelScope.launch { request(Operation.Submit, id, action, prompt) }
    }

    fun dismissNotice(message: String) { notice = message }

    fun cancel(id: String) { viewModelScope.launch { request(Operation.Cancel, id) } }
    fun remove(id: String) { viewModelScope.launch { request(Operation.RemoveJob, id) } }
    fun clear(all: Boolean) { viewModelScope.launch { request(Operation.ClearJobs, prompt = if (all) "all" else "finished") } }
    fun pull(name: String) { viewModelScope.launch { request(Operation.PullModel, prompt = name) } }
    fun cancelModel(name: String) { viewModelScope.launch { request(Operation.CancelModel, prompt = name) } }
    fun delete(name: String) { viewModelScope.launch { request(Operation.DeleteModel, prompt = name) } }

    /** Polls while a screen that needs fresh data is visible. */
    suspend fun poll(op: Operation = Operation.Status, everyMs: Long = 1000) {
        while (connected) { request(op); delay(everyMs) }
    }

    suspend fun watchScreen() {
        while (connected) {
            val target = computer; val pair = pairing
            if (target == null || pair == null) return
            try {
                val reply = RovaLinkClient.exchange(Request(token = pair.tokenBase64, operation = Operation.Snapshot), target.host, target.port, pair)
                screen = reply.snapshot?.let { Base64.getDecoder().decode(it) }?.let { BitmapFactory.decodeByteArray(it, 0, it.size) }
                notice = if (screen == null) "The computer is not sharing a screen or window." else ""
            } catch (e: LinkException) { notice = e.message ?: ""; delay(2000) }
            delay(700)
        }
    }

    fun clearScreen() { screen = null }

    override fun onCleared() { discovery.stop() }
}
