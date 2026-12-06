package dev.rova.app.llm

import android.app.ActivityManager
import android.content.Context
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.io.RandomAccessFile
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest

enum class Template { ChatML, Zephyr }

/** A model that can run on this phone. All are open (Apache 2.0 or MIT) and need no account. */
data class LocalModel(
    val id: String, val title: String, val note: String, val file: String, val url: String,
    val bytes: Long, val sha256: String, val template: Template,
)

data class ModelState(val installed: Boolean = false, val progress: Float? = null, val error: String? = null)

object Catalog {
    private const val HF = "https://huggingface.co/litert-community"
    val models = listOf(
        LocalModel("qwen2.5-0.5b", "Qwen2.5 0.5B", "Fast and light. Best first choice.", "qwen2.5-0.5b-q8.task",
            "$HF/Qwen2.5-0.5B-Instruct/resolve/main/Qwen2.5-0.5B-Instruct_multi-prefill-seq_q8_ekv1280.task",
            546_660_344, "e608953f169aeb1bd7b9155fec2559825e08453fc209b84eda3a781ed0452fd2", Template.ChatML),
        LocalModel("qwen2.5-1.5b", "Qwen2.5 1.5B", "Smarter answers, slower and larger.", "qwen2.5-1.5b-q8.task",
            "$HF/Qwen2.5-1.5B-Instruct/resolve/main/Qwen2.5-1.5B-Instruct_multi-prefill-seq_q8_ekv1280.task",
            1_597_913_616, "8d867a7c93a6acf2892f08e0174e2f6f351ad256b7e3cfb6d6cd9c89794b42e0", Template.ChatML),
        LocalModel("tinyllama-1.1b", "TinyLlama 1.1B", "A small general chat model.", "tinyllama-1.1b-q8.task",
            "$HF/TinyLlama-1.1B-Chat-v1.0/resolve/main/TinyLlama-1.1B-Chat-v1.0_multi-prefill-seq_q8_ekv1280.task",
            1_148_331_545, "0f09dc7f792bb8d49b6629effaee3ed1a99e4506b082cd353471bdf391dee053", Template.Zephyr),
        LocalModel("smollm-135m", "SmolLM 135M", "Tiny test model. Quick but simple.", "smollm-135m-q8.task",
            "$HF/SmolLM-135M-Instruct/resolve/main/SmolLM-135M-Instruct_multi-prefill-seq_q8_ekv1280.task",
            166_754_726, "6987dce5ac4f71032b070cf13412a5de0e49c04d271a053fc7d9d59a0dc104e9", Template.ChatML),
    )
    fun byId(id: String) = models.firstOrNull { it.id == id }
}

/** Downloads, verifies and deletes on-device models. Downloads resume if interrupted and are checked against their SHA-256. */
class ModelStore private constructor(context: Context) {
    private val app = context.applicationContext
    private val dir = File(app.filesDir, "models").apply { mkdirs() }
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val jobs = HashMap<String, Job>()
    private val _states = MutableStateFlow(Catalog.models.associate { it.id to ModelState(File(dir, it.file).exists()) })
    val states: StateFlow<Map<String, ModelState>> = _states

    fun file(model: LocalModel) = File(dir, model.file)
    fun installed(id: String) = _states.value[id]?.installed == true
    val usedBytes: Long get() = dir.listFiles()?.sumOf { it.length() } ?: 0
    val freeBytes: Long get() = dir.usableSpace

    /** A rough "will it run here" check, like LM Studio's badges. */
    fun fit(model: LocalModel): Pair<String, String> {
        val info = ActivityManager.MemoryInfo()
        (app.getSystemService(Context.ACTIVITY_SERVICE) as ActivityManager).getMemoryInfo(info)
        val ram = info.totalMem.toDouble().coerceAtLeast(1.0)
        val need = model.bytes * 1.25 + 300_000_000
        val note = "Needs about %.1f GB of %.1f GB memory".format(need / 1e9, ram / 1e9)
        return when {
            need / ram < 0.35 -> "Fits comfortably" to note
            need / ram < 0.6 -> "Tight on this phone" to note
            else -> "May not fit" to note
        }
    }

    private fun set(id: String, change: (ModelState) -> ModelState) = _states.update { it + (id to change(it[id] ?: ModelState())) }

    fun download(model: LocalModel) {
        if (jobs[model.id]?.isActive == true) return
        if (jobs.values.any { it.isActive }) { set(model.id) { it.copy(error = "Wait for the current download to finish.") }; return }
        if (freeBytes < model.bytes * 1.05) { set(model.id) { it.copy(error = "Not enough free storage.") }; return }
        set(model.id) { it.copy(progress = 0f, error = null) }
        jobs[model.id] = scope.launch {
            try {
                fetch(model)
                set(model.id) { ModelState(installed = true) }
            } catch (e: kotlinx.coroutines.CancellationException) {
                set(model.id) { it.copy(progress = null) }
            } catch (e: Exception) {
                set(model.id) { it.copy(progress = null, error = e.message ?: "The download failed.") }
            }
        }
    }

    fun cancel(id: String) { jobs[id]?.cancel() }

    fun delete(model: LocalModel) {
        jobs[model.id]?.cancel()
        file(model).delete(); File(dir, model.file + ".part").delete()
        set(model.id) { ModelState() }
    }

    private suspend fun fetch(model: LocalModel) = withContext(Dispatchers.IO) {
        val part = File(dir, model.file + ".part")
        var have = if (part.exists()) part.length() else 0L
        if (have > model.bytes) { part.delete(); have = 0 }
        if (have < model.bytes) {
            val c = URL(model.url).openConnection() as HttpURLConnection
            c.connectTimeout = 20_000; c.readTimeout = 30_000
            if (have > 0) c.setRequestProperty("Range", "bytes=$have-")
            val code = c.responseCode
            if (code != 200 && code != 206) throw IllegalStateException("The server refused the download (HTTP $code).")
            if (code == 200 && have > 0) { part.delete(); have = 0 }
            RandomAccessFile(part, "rw").use { out ->
                out.seek(have)
                c.inputStream.use { input ->
                    val buffer = ByteArray(256 * 1024)
                    var done = have
                    var lastReport = 0L
                    while (true) {
                        if (!isActive) throw kotlinx.coroutines.CancellationException()
                        val n = input.read(buffer)
                        if (n < 0) break
                        out.write(buffer, 0, n)
                        done += n
                        if (done - lastReport > 512 * 1024) { lastReport = done; set(model.id) { it.copy(progress = (done.toFloat() / model.bytes).coerceIn(0f, 1f)) } }
                    }
                }
            }
        }
        if (part.length() != model.bytes) throw IllegalStateException("The download was cut short. Try again to resume.")
        set(model.id) { it.copy(progress = 1f) }
        val digest = MessageDigest.getInstance("SHA-256")
        part.inputStream().use { s -> val b = ByteArray(1 shl 20); while (true) { val n = s.read(b); if (n < 0) break; digest.update(b, 0, n) } }
        val sum = digest.digest().joinToString("") { "%02x".format(it) }
        if (sum != model.sha256) { part.delete(); throw IllegalStateException("The file failed its safety check and was removed. Try again.") }
        if (!part.renameTo(file(model))) throw IllegalStateException("Could not save the model.")
    }

    companion object {
        @Volatile private var instance: ModelStore? = null
        fun get(context: Context): ModelStore = instance ?: synchronized(this) { instance ?: ModelStore(context).also { instance = it } }
    }
}
