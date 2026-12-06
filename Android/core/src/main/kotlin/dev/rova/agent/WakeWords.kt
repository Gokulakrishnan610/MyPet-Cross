package dev.rova.agent

/**
 * Finds "Hey Rova" in recognised speech. Recognition writes the name in several ways ("He Rova", "Hey Rover",
 * "Herova", "Here over"), so each of those counts. "However" does not: it starts too many ordinary sentences.
 */
object WakeWords {
    private const val NAME = "(?:rova|rover|roba|rowa|rovah)"
    private val phrase = Regex(
        """(?i)(?:\b(?:hey|hi|hay|he|here|okay|ok)[\s,]+$NAME\b|\b(?:herova|heyrova|hereover|here\s+over)\b|^\s*$NAME\b)[\s,.!?:]*""")

    /** Words biasing the recogniser towards the name (Android 13+). */
    val hints = arrayListOf("Rova", "Hey Rova")

    /** The request after the wake phrase; "" when only the wake phrase was said; null when it wasn't said. */
    fun command(text: String): String? {
        val match = phrase.findAll(text).lastOrNull() ?: return null
        return text.substring(match.range.last + 1).trim()
    }

    /** The first recognition guess that contains the wake phrase, so a near miss in the top guess still counts. */
    fun command(guesses: List<String>): String? = guesses.firstNotNullOfOrNull { command(it) }

    fun endsSession(text: String) = normalized(text) in setOf("close", "close rova", "stop listening", "stop listening rova", "that's all", "thats all", "bye rova")

    fun isNoise(text: String): Boolean {
        val clean = normalized(text)
        return clean.isEmpty() || clean in setOf("you", "thank you", "thanks", "bye", "okay", "ok", "oh", "uh", "um", "hmm", "yeah")
    }

    private fun normalized(text: String) = text.lowercase().trim { it.isWhitespace() || it in ".,!?…" }.split(Regex("\\s+")).joinToString(" ")
}
