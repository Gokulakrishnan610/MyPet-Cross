package dev.nova.app

import android.content.Context
import android.os.Handler
import android.os.Looper
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import dev.nova.app.data.ChatTurn
import dev.nova.app.data.HistoryStore
import dev.nova.app.data.Prefs
import dev.nova.app.llm.Catalog
import dev.nova.app.llm.LocalLlm
import dev.nova.app.llm.ModelStore
import dev.nova.app.tools.IntentParser
import dev.nova.app.tools.PhoneTools
import dev.nova.app.tools.ToolCall
import dev.nova.app.agent.PhoneAgent
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/**
 * NOVA's brain on this phone: understands actions (alarms, timers, reminders, calendar) exactly, and answers
 * everything else with the downloaded on-device model. The chat screen and the "Hey Nova" service both use it.
 */
class PhoneAssistant private constructor(private val context: Context) {
    val prefs = Prefs.get(context)
    val store = ModelStore.get(context)
    private val llm = LocalLlm.get(context)
    private val tools = PhoneTools(context)
    val agent = PhoneAgent(context)
    private val history = HistoryStore(context)
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val main = Handler(Looper.getMainLooper())
    private var job: Job? = null
    private var saveJob: Job? = null

    val turns = mutableStateListOf<ChatTurn>().apply { addAll(history.load(prefs.historyDays)) }
    var generating by mutableStateOf(false); private set
    var notice by mutableStateOf("")
    /** Text shared into NOVA from another app. The chat screen puts it in the message box. */
    var incoming by mutableStateOf<String?>(null)
    /** A document picked in the chat; the next message is a question about it. */
    var attachment by mutableStateOf<Pair<android.net.Uri, String>?>(null)
    /** Permissions the pending request needs. The screen asks for them, then calls [resumePending]. */
    var permissionRequest by mutableStateOf<List<String>>(emptyList()); private set
    private var pending: Triple<String, Boolean, (String, Boolean) -> Unit>? = null

    fun activeModel() = Catalog.byId(prefs.activeModel)?.takeIf { store.installed(it.id) }
        ?: Catalog.models.firstOrNull { store.installed(it.id) }

    fun resumePending(granted: Boolean) {
        val p = pending; pending = null; permissionRequest = emptyList()
        if (p == null) return
        if (granted) send(p.first, p.second, p.third)
        else { turns.add(ChatTurn(question = p.first, answer = "I need that permission to do it. You can allow it in Settings → Apps → NOVA → Permissions.")); persist() }
    }

    fun send(text: String, fromVoice: Boolean, onReply: (String, Boolean) -> Unit = { _, _ -> }) {
        attachment?.let { (uri, name) -> attachment = null; askDocument(uri, name, text); return }
        val question = text.trim()
        if (question.isEmpty() || generating) return
        notice = ""
        val call = IntentParser.parse(question)
        if (call != null) {
            val missing = tools.missing(call)
            if (missing.isNotEmpty()) { pending = Triple(question, fromVoice, onReply); permissionRequest = missing; return }
            val result = tools.run(call)
            turns.add(ChatTurn(question = question, answer = result.reply, actions = listOfNotNull(result.action.ifEmpty { null })))
            persist(); onReply(result.reply, fromVoice)
            return
        }
        IntentParser.needsMoreInfo(question)?.let { hint ->
            turns.add(ChatTurn(question = question, answer = hint)); persist(); onReply(hint, fromVoice); return
        }
        val steps = agent.plan(question)
        if (!agent.isPlainChat(steps)) { runAgent(question, steps, fromVoice, onReply); return }
        val model = activeModel()
        if (model == null) {
            val msg = "I can set alarms, timers, reminders and calendar events right now. To chat, download a model in Settings → On-device models."
            turns.add(ChatTurn(question = question, answer = msg)); persist(); onReply(msg, fromVoice); return
        }
        val index = turns.size
        val recent = turns.takeLast(2).map { it.question.take(350) to it.answer.take(500) }
        turns.add(ChatTurn(question = question))
        generating = true
        val system = buildString {
            append("You are NOVA, a concise personal assistant running on the user's phone. Reply in English in under 120 words. ")
            append("Never claim to have done something you did not do. Today is ${SimpleDateFormat("EEEE d MMMM yyyy, h:mm a", Locale.getDefault()).format(Date())}.")
            if (prefs.memory.isNotBlank()) append(" User preferences: ${prefs.memory.take(500)}")
            agent.memory.digest().takeIf { it.isNotBlank() }?.let { append("\n").append(it) }
        }
        val prompt = llm.promptFor(model, system, recent, question.take(1200))
        job = scope.launch {
            try {
                llm.generate(model, store, prompt, prefs.creativity) { chunk ->
                    main.post {
                        if (index < turns.size) {
                            turns[index] = turns[index].copy(answer = clean(turns[index].answer + chunk))
                            // Small models can ramble, so stop after a generous length.
                            if (turns[index].answer.length > 2000) job?.cancel()
                        }
                    }
                }
                delay(30)
                val answer = turns.getOrNull(index)?.answer.orEmpty()
                if (answer.isBlank()) turns[index] = turns[index].copy(answer = "I could not come up with an answer.")
                onReply(turns[index].answer, fromVoice)
            } catch (e: kotlinx.coroutines.CancellationException) {
                if (index < turns.size && turns[index].answer.isEmpty()) turns[index] = turns[index].copy(answer = "Stopped.")
            } catch (e: Throwable) {
                notice = e.message ?: "The model stopped unexpectedly."
                if (index < turns.size) turns[index] = turns[index].copy(answer = turns[index].answer.ifEmpty { "That did not work. ${e.message ?: ""}".trim() })
            } finally { generating = false; persist() }
        }
    }

    /** Collects a full answer from the on-device model, for agent steps that need language. */
    private suspend fun ask(system: String, prompt: String): String {
        val model = activeModel() ?: throw IllegalStateException("Download an on-device model in Settings → On-device models for this step.")
        val text = StringBuilder()
        llm.generate(model, store, llm.promptFor(model, system, emptyList(), prompt.take(3000)), prefs.creativity) { text.append(it) }
        return clean(text.toString()).trim().ifEmpty { "I could not come up with an answer." }
    }

    private fun runAgent(question: String, steps: List<dev.nova.agent.PlanStep>, fromVoice: Boolean, onReply: (String, Boolean) -> Unit) {
        val index = turns.size
        turns.add(ChatTurn(question = question, actions = steps.map { "… ${it.title}" }))
        generating = true
        job = scope.launch {
            try {
                val reply = agent.run(question, steps, ::ask)
                turns[index] = turns[index].copy(answer = reply.text, actions = reply.actions)
                onReply(reply.text, fromVoice)
            } catch (e: kotlinx.coroutines.CancellationException) {
                turns[index] = turns[index].copy(answer = "Stopped.")
            } catch (e: Throwable) {
                turns[index] = turns[index].copy(answer = "That did not work. ${e.message ?: ""}".trim())
            } finally { generating = false; persist() }
        }
    }

    /** Answers a question about a document the user picked. */
    fun askDocument(uri: android.net.Uri, name: String, question: String) {
        if (generating) return
        val index = turns.size
        val q = question.ifBlank { "Summarise the key points." }
        turns.add(ChatTurn(question = "$q  [$name]", actions = listOf("… Read $name")))
        generating = true
        job = scope.launch {
            try {
                val answer = agent.askDocument(uri, name, q, ::ask)
                turns[index] = turns[index].copy(answer = answer, actions = listOf("✓ Read $name"))
            } catch (e: Throwable) {
                turns[index] = turns[index].copy(answer = "Couldn’t read that: ${e.message ?: ""}".trim(), actions = listOf("✕ Read $name"))
            } finally { generating = false; persist() }
        }
    }

    private fun clean(text: String) = text.replace("<|im_end|>", "").replace("</s>", "").replace("<|endoftext|>", "")

    fun stop() { job?.cancel() }

    fun persist() {
        saveJob?.cancel()
        saveJob = scope.launch { delay(800); history.save(turns.toList(), prefs.historyDays) }
    }

    fun applyRetention() {
        val kept = history.prune(turns.toList(), prefs.historyDays)
        turns.clear(); turns.addAll(kept); persist()
    }

    fun clearHistory() { turns.clear(); history.save(emptyList(), prefs.historyDays) }

    companion object {
        @Volatile private var instance: PhoneAssistant? = null
        fun get(context: Context): PhoneAssistant = instance ?: synchronized(this) { instance ?: PhoneAssistant(context.applicationContext).also { instance = it } }
    }
}
