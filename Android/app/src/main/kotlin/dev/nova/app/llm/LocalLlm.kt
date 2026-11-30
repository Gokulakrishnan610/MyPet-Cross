package dev.nova.app.llm

import android.content.Context
import android.os.Handler
import android.os.Looper
import com.google.mediapipe.tasks.genai.llminference.LlmInference
import com.google.mediapipe.tasks.genai.llminference.LlmInferenceSession
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/** Runs a downloaded model on this phone. The model is loaded when needed and released after a quiet minute. */
class LocalLlm private constructor(private val context: Context) {
    private var engine: LlmInference? = null
    private var loadedId: String? = null
    private val handler = Handler(Looper.getMainLooper())
    private val release = Runnable { close() }

    @Synchronized
    private fun load(model: LocalModel, store: ModelStore): LlmInference {
        if (engine != null && loadedId == model.id) return engine!!
        close()
        val options = LlmInference.LlmInferenceOptions.builder()
            .setModelPath(store.file(model).absolutePath).setMaxTokens(1280).setMaxTopK(40).build()
        return LlmInference.createFromOptions(context, options).also { engine = it; loadedId = model.id }
    }

    @Synchronized
    fun close() { handler.removeCallbacks(release); runCatching { engine?.close() }; engine = null; loadedId = null }

    fun promptFor(model: LocalModel, system: String, history: List<Pair<String, String>>, user: String): String {
        val turns = StringBuilder()
        when (model.template) {
            Template.ChatML -> {
                turns.append("<|im_start|>system\n$system<|im_end|>\n")
                history.forEach { (q, a) -> turns.append("<|im_start|>user\n$q<|im_end|>\n<|im_start|>assistant\n$a<|im_end|>\n") }
                turns.append("<|im_start|>user\n$user<|im_end|>\n<|im_start|>assistant\n")
            }
            Template.Zephyr -> {
                turns.append("<|system|>\n$system</s>\n")
                history.forEach { (q, a) -> turns.append("<|user|>\n$q</s>\n<|assistant|>\n$a</s>\n") }
                turns.append("<|user|>\n$user</s>\n<|assistant|>\n")
            }
        }
        return turns.toString()
    }

    /** Streams the reply. Each fragment is passed to [onText]. Cancelling the coroutine stops generation. */
    suspend fun generate(model: LocalModel, store: ModelStore, prompt: String, temperature: Float, onText: (String) -> Unit) {
        withContext(Dispatchers.Default) {
            handler.removeCallbacks(release)
            val llm = load(model, store)
            val session = LlmInferenceSession.createFromOptions(
                llm, LlmInferenceSession.LlmInferenceSessionOptions.builder().setTopK(40).setTopP(0.95f).setTemperature(temperature).build())
            try {
                session.addQueryChunk(prompt)
                suspendCancellableCoroutine { continuation ->
                    continuation.invokeOnCancellation { runCatching { session.cancelGenerateResponseAsync() } }
                    try {
                        session.generateResponseAsync { partial, done ->
                            if (partial.isNotEmpty()) onText(partial)
                            if (done && continuation.isActive) continuation.resume(Unit)
                        }
                    } catch (e: Exception) { if (continuation.isActive) continuation.resumeWithException(e) }
                }
            } finally {
                runCatching { session.close() }
                handler.postDelayed(release, 60_000)
            }
        }
    }

    companion object {
        @Volatile private var instance: LocalLlm? = null
        fun get(context: Context): LocalLlm = instance ?: synchronized(this) { instance ?: LocalLlm(context.applicationContext).also { instance = it } }
    }
}
