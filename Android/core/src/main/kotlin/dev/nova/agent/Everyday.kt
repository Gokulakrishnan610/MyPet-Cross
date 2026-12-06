package dev.nova.agent

import kotlinx.serialization.Serializable
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.io.File
import java.text.SimpleDateFormat
import java.util.Calendar
import java.util.Date
import java.util.Locale
import java.util.UUID
import kotlin.math.ln

private val json = Json { ignoreUnknownKeys = true; prettyPrint = true }

/** When something should happen: next time in milliseconds, optional repeat in seconds, and the user's words. */
data class When(val next: Long, val every: Long?, val label: String)

/** Understands "in 10 minutes", "at 6:30 pm", "tomorrow at 9am", "on friday at 3pm", "every 2 hours", "every day at 8:00", "daily 7am", "hourly". */
object TimeParser {
    fun parse(raw: String, now: Calendar = Calendar.getInstance()): When? {
        val text = raw.lowercase(Locale.ROOT).trim()
        fun seconds(n: Double, unit: String) = when (unit[0]) { 's' -> n; 'h' -> n * 3600; 'd' -> n * 86400; 'w' -> n * 604800; else -> n * 60 }.toLong()
        fun clock(value: String): Pair<Int, Int>? {
            val c = Regex("""(\d{1,2})(?:[:.](\d{2}))?\s*(am|pm)?""").find(value) ?: return null
            var hour = c.groupValues[1].toInt()
            val minute = c.groupValues[2].ifEmpty { "0" }.toInt()
            if (c.groupValues[3] == "pm" && hour < 12) hour += 12
            if (c.groupValues[3] == "am" && hour == 12) hour = 0
            return if (hour in 0..23 && minute in 0..59) hour to minute else null
        }
        fun at(time: Pair<Int, Int>, addDays: Int = 0): Long {
            val c = (now.clone() as Calendar).apply {
                add(Calendar.DAY_OF_YEAR, addDays); set(Calendar.HOUR_OF_DAY, time.first); set(Calendar.MINUTE, time.second); set(Calendar.SECOND, 0); set(Calendar.MILLISECOND, 0)
            }
            if (addDays == 0 && c.timeInMillis <= now.timeInMillis) c.add(Calendar.DAY_OF_YEAR, 1)
            return c.timeInMillis
        }
        val nowMs = now.timeInMillis
        Regex("""^in\s+(\d+(?:\.\d+)?)\s*(sec|second|min|minute|hour|hr|day|week)s?$""").find(text)?.let {
            val s = seconds(it.groupValues[1].toDouble(), it.groupValues[2])
            return if (s in 1..60L * 86400) When(nowMs + s * 1000, null, raw) else null
        }
        if (text == "hourly") return When(nowMs + 3_600_000, 3600, "every hour")
        Regex("""^(?:every\s*day|every\s+morning|every\s+evening|daily)\s*(?:at\s+)?(.+)$""").find(text)?.let { m ->
            return clock(m.groupValues[1])?.let { When(at(it), 86400, raw) }
        }
        Regex("""^every\s+(\d+)?\s*(min|minute|hour|hr|day|week)s?$""").find(text)?.let {
            val s = seconds(it.groupValues[1].ifEmpty { "1" }.toDouble(), it.groupValues[2])
            return if (s >= 60) When(nowMs + s * 1000, s, raw) else null
        }
        Regex("""^tomorrow\s*(?:at\s+)?(.*)$""").find(text)?.let { return When(at(clock(it.groupValues[1]) ?: (9 to 0), 1), null, raw) }
        val days = listOf("sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday")
        Regex("""^(?:on\s+|next\s+)?(sunday|monday|tuesday|wednesday|thursday|friday|saturday)\s*(?:at\s+)?(.*)$""").find(text)?.let {
            val time = clock(it.groupValues[2]) ?: (9 to 0)
            var ahead = (days.indexOf(it.groupValues[1]) - (now.get(Calendar.DAY_OF_WEEK) - 1) + 7) % 7
            val c = (now.clone() as Calendar).apply { add(Calendar.DAY_OF_YEAR, ahead); set(Calendar.HOUR_OF_DAY, time.first); set(Calendar.MINUTE, time.second); set(Calendar.SECOND, 0); set(Calendar.MILLISECOND, 0) }
            if (c.timeInMillis <= nowMs) c.add(Calendar.DAY_OF_YEAR, 7)
            return When(c.timeInMillis, null, raw)
        }
        Regex("""^(?:at|today at)?\s*(\d{1,2}(?:[:.]\d{2})?\s*(?:am|pm)?)$""").find(text)?.let { m -> return clock(m.groupValues[1])?.let { When(at(it), null, raw) } }
        return null
    }
}

/** Watches a product price or a web page. */
object Watchers {
    @Serializable
    data class Target(val product: String? = null, val store: String? = null, val url: String? = null, val below: Double? = null, var last: String? = null)

    fun parse(text: String): Pair<Target, String>? {
        val lower = text.lowercase(Locale.ROOT)
        val every = Regex("""every\s+(\d+)\s*(hour|hr|minute|min|day)s?""").find(lower)?.let { "every ${it.groupValues[1]} ${it.groupValues[2]}" }
        val url = Regex("""(?i)\b((?:https?://)?[a-z0-9-]+(?:\.[a-z0-9-]+)+(?:/\S*)?)""").find(text)
        if (url != null && Regex("""\b(changes?|updates?)\b|^(watch|monitor|keep an eye on)\s""").containsMatchIn(lower) && !Regex("""\b(price|cost|below|under)\b""").containsMatchIn(lower)) {
            val address = url.groupValues[1].let { if (it.startsWith("http")) it else "https://$it" }
            return Target(url = address) to (every ?: "every 1 hour")
        }
        if (!Regex("""\b(tell me|let me know|alert me|notify me|watch|track|monitor)\b""").containsMatchIn(lower)) return null
        val limit = Regex("""(?:below|under|less than|drops? to|falls? to)\s*(?:rs\.?|inr|₹|\$|£|€)?\s*([\d,]+(?:\.\d+)?)\s*(k)?""").find(lower) ?: return null
        var amount = limit.groupValues[1].replace(",", "").toDoubleOrNull() ?: return null
        if (limit.groupValues[2].isNotEmpty()) amount *= 1000
        var product = text
        for (p in listOf("""(?i)^(?:please\s+)?(?:tell me|let me know|alert me|notify me|watch|track|monitor)\s+(?:when|if)?\s*""",
            """(?i)\b(the\s+)?price\s+of\s+""", """(?i)\s+(?:drops?|falls?|goes|is|gets)?\s*(?:below|under|less than|to)\s+.*$""",
            """(?i)\s+(?:on|at|in)\s+(?:amazon(?:\.in|\.com|\.co\.uk)?|flipkart)\b""", """(?i)'?s?\s+price$"""))
            product = Regex(p).replace(product, "")
        product = product.trim(' ', '.', ',', '?', '!')
        if (product.isEmpty()) return null
        return Target(product = product, store = TaskPlanner.storeName(lower) ?: TaskPlanner.defaultAmazon, below = amount) to (every ?: "every 6 hours")
    }

    fun describe(t: Target) = if (t.product != null && t.below != null) "the price of ${t.product} on ${t.store} dropping below ${t.below.toLong()}" else "changes to ${t.url}"
}

/** Reminders, repeating requests and watches, stored as JSON in the app's own folder. */
class ScheduleStore(private val folder: File) {
    @Serializable
    data class Job(val id: String = UUID.randomUUID().toString().take(8), val kind: String, val text: String, var next: Long, val every: Long? = null, val label: String = "", var watch: Watchers.Target? = null)

    private val file get() = File(folder, "schedules.json")

    @Synchronized fun load(): List<Job> = runCatching { json.decodeFromString<List<Job>>(file.readText()) }.getOrDefault(emptyList())
    @Synchronized private fun save(jobs: List<Job>) { folder.mkdirs(); file.writeText(json.encodeToString(jobs)) }

    @Synchronized
    fun add(kind: String, text: String, whenText: String, watch: Watchers.Target? = null): Job {
        val w = TimeParser.parse(whenText) ?: throw IllegalArgumentException("Say when, e.g. “in 10 minutes”, “at 18:30”, “tomorrow at 9am” or “every day at 8:00”.")
        require(!Credentials.containsSecret(text)) { "Scheduled jobs cannot contain passwords or codes." }
        val jobs = load().toMutableList()
        require(jobs.size < 50) { "There are already 50 scheduled jobs." }
        val job = Job(kind = kind, text = text.take(1000), next = w.next, every = w.every, label = w.label, watch = watch)
        save(jobs + job)
        return job
    }

    @Synchronized fun remove(id: String): Boolean { val jobs = load(); val kept = jobs.filterNot { it.id == id || (id.length > 3 && it.text.contains(id, true)) }; save(kept); return kept.size != jobs.size }
    @Synchronized fun update(job: Job) { save(load().map { if (it.id == job.id) it.copy(watch = job.watch) else it }) }

    /** Due jobs; repeating ones move to their next time. */
    @Synchronized
    fun takeDue(now: Long = System.currentTimeMillis()): List<Job> {
        val jobs = load()
        val due = jobs.filter { it.next <= now }
        if (due.isEmpty()) return due
        save(jobs.mapNotNull { job ->
            when {
                job.next > now -> job
                job.every == null || job.every < 60 -> null
                else -> { var next = job.next; while (next <= now) next += job.every * 1000; job.copy(next = next) }
            }
        })
        return due
    }
}

/** Facts the user asked to keep, a daily log of finished requests, and user skills. */
class LongMemory(private val folder: File) {
    private val facts get() = File(folder, "MEMORY.md")
    private val logs get() = File(folder, "memory")
    private fun day(ms: Long) = File(logs, SimpleDateFormat("yyyy-MM-dd", Locale.ROOT).format(Date(ms)) + ".md")

    fun remember(fact: String) {
        require(!Credentials.containsSecret(fact)) { "NOVA does not store passwords, codes or card numbers." }
        val clean = Credentials.redact(fact).trim()
        require(clean.isNotEmpty()) { "Nothing to remember." }
        folder.mkdirs(); facts.appendText("- ${clean.take(400)}\n")
    }

    fun forget(text: String): Int {
        if (!facts.exists()) return 0
        val lines = facts.readLines()
        val kept = lines.filterNot { it.contains(text, true) }
        facts.writeText(kept.joinToString("\n", postfix = "\n"))
        return lines.size - kept.size
    }

    fun log(request: String, result: String) {
        logs.mkdirs()
        day(System.currentTimeMillis()).appendText("- ${SimpleDateFormat("h:mm a", Locale.getDefault()).format(Date())} ${Credentials.redact(request).take(160)} → ${Credentials.redact(result).take(160)}".replace('\n', ' ') + "\n")
    }

    fun digest(limit: Int = 1200): String {
        val parts = mutableListOf<String>()
        if (facts.exists()) parts += "Saved facts about the user:\n" + facts.readText().takeLast(limit * 2 / 3)
        val recent = listOf(day(System.currentTimeMillis() - 86_400_000), day(System.currentTimeMillis())).filter { it.exists() }.joinToString("") { it.readText() }.trim()
        if (recent.isNotEmpty()) parts += "Recent requests:\n" + recent.takeLast(limit / 3)
        return parts.joinToString("\n")
    }

    fun search(query: String): List<String> {
        val words = query.lowercase(Locale.ROOT).split(Regex("""\s+""")).filter { it.isNotEmpty() }
        val files = listOf(facts) + (logs.listFiles()?.sortedDescending() ?: emptyList())
        return files.filter { it.exists() }.flatMap { f -> f.readLines().filter { l -> l.isNotBlank() && words.all { l.contains(it, true) } }.map { "${f.nameWithoutExtension}: $it" } }.take(30)
    }

    fun weeklySummary(days: Int = 7): String {
        var total = 0; var failed = 0
        val lines = mutableListOf<String>()
        for (offset in days - 1 downTo 0) {
            val ms = System.currentTimeMillis() - offset * 86_400_000L
            val entries = day(ms).takeIf { it.exists() }?.readLines()?.filter { it.startsWith("- ") } ?: continue
            if (entries.isEmpty()) continue
            val fails = entries.count { it.contains("Couldn’t", true) || it.contains("did not work", true) }
            total += entries.size; failed += fails
            lines += "• ${SimpleDateFormat("EEE d MMM", Locale.getDefault()).format(Date(ms))}: ${entries.size} request${if (entries.size == 1) "" else "s"}${if (fails > 0) ", $fails not finished" else ""}"
        }
        if (total == 0) return "There’s nothing logged for the last $days days yet. NOVA logs each finished request on this phone."
        return "Your week with NOVA\n$total requests, ${total - failed} finished. Roughly ${(total - failed) * 2} minutes saved.\n\n${lines.joinToString("\n")}"
    }

    // Skills: folder per skill with SKILL.md
    private val skillsFolder get() = File(folder, "skills")
    data class SkillFile(val name: String, val description: String, val body: String)

    fun skills(): List<SkillFile> = skillsFolder.listFiles()?.mapNotNull { d -> File(d, "SKILL.md").takeIf { it.exists() }?.let { parseSkill(it.readText(), d.name) } }?.sortedBy { it.name } ?: emptyList()

    fun matchingSkill(request: String): SkillFile? {
        fun words(t: String) = t.lowercase(Locale.ROOT).split(Regex("""[^\p{L}\p{N}]+""")).filter { it.length > 3 }.toSet()
        val wanted = words(request)
        return skills().firstOrNull { (words(it.name + " " + it.description) intersect wanted).size >= 2 || request.contains(it.name, true) }
    }

    fun saveSkill(rawName: String?, request: String, steps: List<String>): String {
        val name = (rawName?.takeIf { it.isNotBlank() } ?: usageKey(request)).lowercase(Locale.ROOT).replace(Regex("[^a-z0-9]+"), "-").trim('-').take(40).trim('-')
        require(name.isNotEmpty()) { "Give the skill a name, for example “save that as a skill called price-check”." }
        val dir = File(skillsFolder, name).apply { mkdirs() }
        File(dir, "SKILL.md").writeText("---\nname: $name\ndescription: ${Credentials.redact(request).replace('\n', ' ').take(160)}\n---\nDo what the user asked in this request: ${Credentials.redact(request)}\nSteps that worked before:\n" +
            steps.mapIndexed { i, s -> "${i + 1}. $s" }.joinToString("\n"))
        return name
    }

    /** Counts repeated requests; returns how many times one like this has finished. */
    fun recordUse(request: String): Int {
        val key = usageKey(request)
        if (key.length <= 8) return 0
        val file = File(logs, "patterns.json")
        val counts = runCatching { json.decodeFromString<MutableMap<String, Int>>(file.readText()) }.getOrDefault(mutableMapOf())
        counts[key] = (counts[key] ?: 0) + 1
        logs.mkdirs(); file.writeText(json.encodeToString(counts.toMap()))
        return counts[key]!!
    }

    companion object {
        fun parseSkill(text: String, fallback: String): SkillFile {
            val m = Regex("""^---\s*\n(.*?)\n---\s*\n?(.*)$""", RegexOption.DOT_MATCHES_ALL).find(text) ?: return SkillFile(fallback, "", text)
            var name = fallback; var description = ""
            m.groupValues[1].lines().forEach { line ->
                val pair = line.split(":", limit = 2)
                if (pair.size == 2) when (pair[0].trim()) { "name" -> name = pair[1].trim().trim('"', '\''); "description" -> description = pair[1].trim().trim('"', '\'') }
            }
            return SkillFile(name, description, m.groupValues[2].trim())
        }

        fun usageKey(request: String) = request.lowercase(Locale.ROOT).replace(Regex("[0-9]+"), "#").replace(Regex("[^a-z# ]"), " ")
            .split(" ").filter { it.length > 2 }.take(8).joinToString(" ")
    }
}

/** Picks the passages of a document that answer a question. */
object Passages {
    data class Passage(val source: String, val text: String, val score: Double)

    fun rank(documents: List<Pair<String, String>>, question: String, limit: Int = 5): List<Passage> {
        val stop = setOf("what", "which", "where", "when", "does", "this", "that", "with", "from", "about", "there", "their", "have", "the", "and", "for", "are", "how", "why", "who")
        val terms = question.lowercase(Locale.ROOT).split(Regex("""[^\p{L}\p{N}]+""")).filter { it.length > 2 && it !in stop }.distinct()
        val chunks = documents.flatMap { (source, text) ->
            (0 until text.length step 1200).map { start ->
                val piece = text.substring(start, minOf(text.length, start + 1500))
                val lower = piece.lowercase(Locale.ROOT)
                Passage(source, piece, terms.sumOf { t -> val hits = Regex(Regex.escape(t)).findAll(lower).count(); if (hits > 0) 1 + ln(hits.toDouble()) else 0.0 })
            }
        }
        if (terms.isEmpty()) return chunks.take(limit)
        return chunks.filter { it.score > 0 }.sortedByDescending { it.score }.take(limit).ifEmpty { chunks.take(minOf(limit, 2)) }
    }
}
