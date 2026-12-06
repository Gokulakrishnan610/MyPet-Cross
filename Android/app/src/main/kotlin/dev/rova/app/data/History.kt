package dev.rova.app.data

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.util.UUID

data class ChatTurn(
    val id: String = UUID.randomUUID().toString(),
    val question: String,
    val answer: String = "",
    val actions: List<String> = emptyList(),
    val time: Long = System.currentTimeMillis(),
)

/** Chats stay in this app's private storage for the number of days chosen in Settings. */
class HistoryStore(context: Context) {
    private val file = File(context.applicationContext.filesDir, "history.json")

    fun prune(turns: List<ChatTurn>, days: Int): List<ChatTurn> = when {
        days < 0 -> emptyList()
        days == 0 -> turns.takeLast(5000)
        else -> { val cutoff = System.currentTimeMillis() - days * 86_400_000L; turns.filter { it.time >= cutoff } }
    }

    fun load(days: Int): List<ChatTurn> {
        if (days < 0 || !file.exists()) return emptyList()
        return try {
            val array = JSONArray(file.readText())
            prune((0 until array.length()).map { i ->
                val o = array.getJSONObject(i)
                ChatTurn(o.getString("id"), o.getString("q"), o.optString("a"),
                    o.optJSONArray("actions")?.let { a -> (0 until a.length()).map { a.getString(it) } } ?: emptyList(), o.getLong("t"))
            }, days)
        } catch (_: Exception) { emptyList() }
    }

    fun save(turns: List<ChatTurn>, days: Int) {
        val kept = prune(turns, days)
        if (kept.isEmpty()) { file.delete(); return }
        val array = JSONArray()
        kept.forEach { t ->
            array.put(JSONObject().put("id", t.id).put("q", t.question).put("a", t.answer).put("t", t.time)
                .put("actions", JSONArray(t.actions)))
        }
        val temp = File(file.parentFile, "history.json.tmp")
        temp.writeText(array.toString())
        temp.renameTo(file)
    }
}
