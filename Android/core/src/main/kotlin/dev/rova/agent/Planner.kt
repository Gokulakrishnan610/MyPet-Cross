package dev.rova.agent

import java.util.Locale

/** Rova never types passwords, codes or card numbers from a request. They are hidden before any model sees them. */
object Credentials {
    private val secretAfterLabel = Regex(
        """(?i)\b(password|passwd|pwd|passcode|pass code|pin|otp|one[- ]time code|verification code|2fa code|cvv|cvc|security code|api key|secret key|token)\b(\s*(?:is|=|:|-)\s*|\s+)(["']?)([^\s"',]{3,})\3""")
    private val cardNumber = Regex("""\b(?:\d[ -]?){13,19}\b""")

    fun containsSecret(text: String) = secretAfterLabel.containsMatchIn(text) || cardNumber.containsMatchIn(text)
    fun redact(text: String) = cardNumber.replace(secretAfterLabel.replace(text, "$1$2••••"), "•••• card number ••••")

    const val REFUSAL = "I won’t type passwords, passcodes, one-time codes or card details from a request. I removed them from this chat."
}

enum class Skill {
    youtube, shop, webAnswer, google, openApp, openURL, timer, coding, chat, computer,
    remember, reminder, schedule, system, briefing, calendar, calendarAdd, watch, weekly,
    cleanup, undoCleanup, clipboard, screen, document, saveSkill, resume,
}

/** One step of a request. Same shape as the Mac and Windows planners, so all platforms behave alike. */
data class PlanStep(val skill: Skill, val input: String, val store: String? = null, val `when`: String? = null) {
    val isIndependent get() = skill == Skill.webAnswer || skill == Skill.shop

    val title: String get() = when (skill) {
        Skill.youtube -> "Play “$input” on YouTube"
        Skill.shop -> "Find the price of $input"
        Skill.webAnswer -> "Look up $input"
        Skill.google -> "Search Google for $input"
        Skill.openApp, Skill.openURL -> "Open $input"
        Skill.timer -> "Timer: $input"
        Skill.coding -> "Write code"
        Skill.chat -> "Answer"
        Skill.computer -> input.lineSequence().first().let { if (it.length > 70) it.take(67) + "…" else it }
        Skill.remember -> "Remember: ${input.take(60)}"
        Skill.reminder -> "Reminder ${`when` ?: ""}: ${input.take(50)}"
        Skill.schedule -> "Schedule ${`when` ?: ""}: ${input.take(50)}"
        Skill.system -> "Phone: $input"
        Skill.briefing -> "Morning briefing"
        Skill.calendar -> "Calendar $input"
        Skill.calendarAdd -> "Add event: ${input.take(50)}"
        Skill.watch -> "Watch: ${input.take(60)}"
        Skill.weekly -> "Weekly summary"
        Skill.cleanup -> "Tidy files"
        Skill.undoCleanup -> "Undo the last clean-up"
        Skill.clipboard -> "Copied text: $input"
        Skill.screen -> "Read the screen"
        Skill.document -> "Read ${store ?: input}"
        Skill.saveSkill -> "Save as a skill"
        Skill.resume -> "Resume the unfinished task"
    }
}

/** Splits a request into ordered steps with rules (no model call). Mirrors Mac and Windows Rova. */
object TaskPlanner {
    enum class Mode { Quick, Extended }

    private fun has(text: String, pattern: String) = Regex(pattern, RegexOption.IGNORE_CASE).containsMatchIn(text)
    private fun match(text: String, pattern: String) = Regex(pattern, RegexOption.IGNORE_CASE).find(text)

    fun detectMode(text: String): Mode {
        if (split(text).size >= 3) return Mode.Extended
        if (has(text, """\b(research|analy[sz]e|compar[ei]|investigate|detailed|thorough|report|summariz|design|build|plan|step.by.step)\b""")) return Mode.Extended
        return if (text.split(Regex("""\s+""")).size > 30) Mode.Extended else Mode.Quick
    }

    private const val VERBS = "play|search|find|look up|open|launch|check|tell|show|get|set|start|write|compare|go to|navigate|create|send|price|research|google|summari[sz]e|explain|make|add|read|type|click"

    fun split(text: String): List<String> {
        var working = text
        for (pattern in listOf("""\s*;\s*""", """,?\s+and then\s+""", """,?\s+after that,?\s+""", """,?\s+then\s+""",
            """\.\s+(?:next|then|also),?\s+""", """,?\s+and\s+(?=(?:$VERBS)\b)""", """\.\s+(?=(?:$VERBS)\b)"""))
            working = Regex(pattern, RegexOption.IGNORE_CASE).replace(working, "\u001E")
        val parts = working.split('\u001E').map { it.trim().trim('.', ',', ' ') }.filter { it.isNotEmpty() }
        return (parts.ifEmpty { listOf(text) }).take(8)
    }

    /** Rule-only plan. Parts no rule understands become chat steps answered by the on-device model. */
    fun plan(request: String, matchingSkill: Pair<String, String>? = null): List<PlanStep> {
        val text = Credentials.redact(request).trim()
        val parts = split(text)
        val ruled = parts.map(::classify)
        if (matchingSkill != null && ruled.all { it == null || it.skill in setOf(Skill.chat, Skill.webAnswer, Skill.google, Skill.computer) })
            return listOf(PlanStep(Skill.chat, "$text\nFollow these steps from the user's skill “${matchingSkill.first}”:\n${matchingSkill.second.take(3000)}"))
        return parts.mapIndexed { i, p -> ruled[i] ?: PlanStep(Skill.chat, p) }
    }

    private const val WHEN = """(in\s+\d+(?:\.\d+)?\s*(?:sec|second|min|minute|hour|hr|day|week)s?|at\s+\d{1,2}(?:[:.]\d{2})?\s*(?:am|pm)?|tomorrow(?:\s+(?:at\s+)?\d{1,2}(?:[:.]\d{2})?\s*(?:am|pm)?)?|(?:every\s*day|daily)\s+(?:at\s+)?\d{1,2}(?:[:.]\d{2})?\s*(?:am|pm)?|every\s+(?:\d+\s*)?(?:min|minute|hour|hr|day|week)s?|hourly|(?:on\s+)?(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday)(?:\s+(?:at\s+)?\d{1,2}(?:[:.]\d{2})?\s*(?:am|pm)?)?)"""
    private const val REPEAT = """((?:every\s*day|daily)\s+(?:at\s+)?\d{1,2}(?:[:.]\d{2})?\s*(?:am|pm)?|every\s+(?:\d+\s*)?(?:min|minute|hour|hr|day|week)s?|hourly)"""

    fun classify(raw: String): PlanStep? {
        var text = raw.trim()
        for (lead in listOf("""^(?:then|and|also|next|after that),?\s+""", """^(?:hey |hi |ok )?rova,?\s*""", """^(?:please|can you|could you|would you|kindly)\s+""",
            // Speech often adds a filler before the command: "a open chrome", "um, play believer".
            """^(?:a|uh|um|umm|ah|er|so|okay|ok|now),?\s+(?=(?:$VERBS)\b)"""))
            text = Regex(lead, RegexOption.IGNORE_CASE).replace(text, "")
        text = Regex("""\s*(?:please|for me)\s*[.!?]*$""", RegexOption.IGNORE_CASE).replace(text, "")
        val lower = text.lowercase(Locale.ROOT)
        if (text.isEmpty()) return null
        var m: MatchResult?

        match(text, """^remember\s+(?:that\s+)?(.{3,})$""")?.let { return PlanStep(Skill.remember, it.groupValues[1]) }
        match(text, """^remind me\s+(?:to\s+|about\s+)?(.+?)\s+$WHEN$""")?.let { return PlanStep(Skill.reminder, it.groupValues[1], `when` = it.groupValues[2]) }
        match(text, """^remind me\s+$WHEN\s+(?:to\s+|about\s+)?(.+)$""")?.let { return PlanStep(Skill.reminder, it.groupValues[2], `when` = it.groupValues[1]) }
        match(text, """^$REPEAT,?\s+(.{4,})$""")?.let { return PlanStep(Skill.schedule, it.groupValues[2], `when` = it.groupValues[1]) }
        match(text, """^(.{4,}?)\s+$REPEAT$""")?.let { return PlanStep(Skill.schedule, it.groupValues[1], `when` = it.groupValues[2]) }
        match(lower, """^(?:set\s+(?:the\s+)?)?volume\s+(?:to\s+)?(\d{1,3})\s*%?$""")?.let { return PlanStep(Skill.system, "volume ${it.groupValues[1]}") }
        if (has(lower, """^(mute|unmute)(\s+(the\s+)?(phone|sound|volume|audio))?$""")) return PlanStep(Skill.system, if (lower.startsWith("un")) "unmute" else "mute")
        if (has(lower, """^(turn on|switch on|enable)\s+(the\s+)?(flashlight|torch)$|^(flashlight|torch)\s+on$""")) return PlanStep(Skill.system, "torch on")
        if (has(lower, """^(turn off|switch off|disable)\s+(the\s+)?(flashlight|torch)$|^(flashlight|torch)\s+off$""")) return PlanStep(Skill.system, "torch off")
        if (has(lower, """^(turn on|enable|switch to|use)\s+dark\s+mode$|^dark mode( on)?$""")) return PlanStep(Skill.system, "dark")
        if (has(lower, """^(what'?s|what is|show|check)?\s*(my\s+|the\s+)?battery(\s+(level|status|percentage))?\??$""")) return PlanStep(Skill.system, "battery")
        if (has(lower, """^(turn on|open|show)?\s*(the\s+)?wi-?fi( settings)?$""")) return PlanStep(Skill.system, "wifi")
        if (has(lower, """^(what('?s| is)\s+the\s+(time|date|day)|what\s+time\s+is\s+it|what\s+day\s+is\s+(it|today)|(what('?s| is)\s+)?today'?s\s+date|current\s+(time|date))\b""")
            && !has(lower, """\b(in|at)\s+[a-z]+\s*(\?|$)|\bnews\b""")) return PlanStep(Skill.system, "now")

        if (has(lower, """^(give me (my|the|a) |show (me )?(my|the) |start (my|the) )?(morning|daily) (briefing|brief|summary)$|^brief me$|^what'?s my day( look like)?\??$|^(good morning|kaalai vanakkam)( rova)?$"""))
            return PlanStep(Skill.briefing, "today")
        if (Watchers.parse(text) != null) return PlanStep(Skill.watch, text)
        if (has(lower, """^(give me |show (me )?)?(my |a |the )?(weekly|week'?s) (summary|report|recap)$|^what did (you|rova|we) do this week\??$|^weekly summary$""")) return PlanStep(Skill.weekly, "7")
        match(lower, """^(translate|summari[sz]e|fix|explain|reply to|rewrite|improve|proofread|shorten)\s+(?:this|that|it|the clipboard|my clipboard|what i(?:'ve)? copied|the copied (?:text|code))(?:\s+(?:code|text|email))?(?:\s+(?:to|into|in)\s+(\w+))?$""")
            ?.let { return PlanStep(Skill.clipboard, it.groupValues[1] + if (it.groupValues[2].isNotEmpty()) " to " + it.groupValues[2] else "") }
        if (has(lower, """^(what'?s|what is) (on )?(my|the|this) screen\??$|^(explain|read|help me with) (this|the|my) (screen|error)$""")) return PlanStep(Skill.screen, text)
        match(lower, """^(?:save|keep|remember)\s+(?:that|this|the last (?:request|task))\s+as\s+a\s+skill(?:\s+(?:called|named)\s+(.+))?$""")
            ?.let { return PlanStep(Skill.saveSkill, it.groupValues[1]) }
        if (has(lower, """^(resume|continue|finish)( the| my)?( last| unfinished)?( task| request)?$""")) return PlanStep(Skill.resume, "")

        match(text, """^(?:you\s*tube\s+(?:la|le|il|lla)\s+)?(.+?)\s+(?:song\s+|video\s+|paatu\s+|paattu\s+)?(?:podu|poadu|play pannu|paadu|kelu)$""")?.let { return PlanStep(Skill.youtube, it.groupValues[1]) }
        match(text, """^play\s+(?:the\s+)?(?:song\s+|video\s+)?(.+?)(?:\s+(?:song|video))?(?:\s+(?:on|in|from|using)\s+(?:you\s*tube|yt))?$""")?.let { return PlanStep(Skill.youtube, it.groupValues[1]) }
        match(text, """^(?:search|find|look up|open)\s+(?:for\s+)?(.+?)\s+(?:on|in)\s+you\s*tube$""")?.let { return PlanStep(Skill.youtube, it.groupValues[1]) }

        val store = storeName(lower)
        if (has(lower, """\b(price|prices|rate|rates|cost|costs|how much|cheapest|deal|deals|vilai|evlo|evvalavu)\b""") && (store != null || has(lower, """\b(online|buy|shop|store)\b"""))) {
            val product = productName(text)
            if (product.isNotEmpty()) return PlanStep(Skill.shop, product, store = store)
        }
        if (has(lower, """\b(write|create|generate|fix|debug|refactor|explain|review|convert|optimi[sz]e)\b""") &&
            has(lower, """\b(code|function|script|program|class|method|regex|sql|query|bug|algorithm|python|swift|javascript|typescript|java|kotlin|rust|golang|c\+\+|c#|html|css|react|api|json|bash|shell)\b"""))
            return PlanStep(Skill.coding, text)
        m = match(text, """\bhttps?://[^\s]+""")
        if (m != null && has(lower, """^(open|go to|visit|launch|show)\b""")) return PlanStep(Skill.openURL, m.value)
        match(text, """^(?:open|launch|start|go to|visit)\s+(?:the\s+)?(.+?)(?:\s+(?:app|application|website|site))?$""")?.let {
            // "open youtube in the chrome": the site opens in the browser anyway.
            val target = it.groupValues[1].replace(Regex("""\s+(?:in|on|using|with)\s+(?:the\s+|a\s+|my\s+)?(?:google\s+)?(?:chrome|browser|web browser)$""", RegexOption.IGNORE_CASE), "").trim()
            knownSite(target)?.let { site -> return PlanStep(Skill.openURL, site) }
            if (Regex("""^[a-z0-9-]+(\.[a-z0-9-]+)+(/\S*)?$""", RegexOption.IGNORE_CASE).matches(target)) return PlanStep(Skill.openURL, "https://$target")
            if (target.split(" ").size <= 3 && target.none { c -> c == '?' || c == ',' }) return PlanStep(Skill.openApp, target)
        }
        match(lower, """(?:set|start)\s+(?:a\s+)?timer\s+for\s+([0-9]{1,4})\s*(second|sec|minute|min|hour|hr)s?""")?.let { return PlanStep(Skill.timer, "${it.groupValues[1]} ${it.groupValues[2]}") }
        match(text, """^(?:search|google)\s+(?:for\s+)?(.+?)(?:\s+(?:on|in|using)\s+(?:google|chrome))?$""")?.let { if (!has(lower, """\b(latest|news)\b""")) return PlanStep(Skill.google, it.groupValues[1]) }
        if (has(lower, """^(look up|research|find out|find information|check online)\b|\b(latest|news|today'?s?|this week|right now|current(ly)?|online|on the (web|internet))\b"""))
            return PlanStep(Skill.webAnswer, Regex("""^(look up|research|find out(?: about)?|find information (?:about|on)|check online(?: for)?)\s+""", RegexOption.IGNORE_CASE).replace(text, ""))
        if (text.endsWith("?") || has(lower, """^(what|who|why|how|when|where|which|is|are|can|does|do|should|tell me|explain|summari[sz]e|translate|define|describe|compare|give me|suggest|write (a|an|me)|help me)\b"""))
            return PlanStep(Skill.chat, text)
        return null
    }

    fun storeName(lower: String): String? = when {
        has(lower, """\b(compare|everywhere|all stores|both)\b""") -> "compare"
        "flipkart" in lower -> "flipkart.com"
        has(lower, """amazon\.com\b|amazon us\b""") -> "amazon.com"
        has(lower, """amazon\.co\.uk|amazon uk""") -> "amazon.co.uk"
        "amazon" in lower -> defaultAmazon
        else -> null
    }

    val defaultAmazon: String get() = when (Locale.getDefault().country) { "IN" -> "amazon.in"; "GB" -> "amazon.co.uk"; else -> "amazon.com" }

    fun productName(text: String): String {
        var product = " $text "
        product = Regex("""\b(tell me|show me|show|find|get|check|what('?s| is| are)|how much (is|are|does|do)|does|do|cost|costs|the|current|today'?s?|latest|price|prices|rate|rates|of|for|on|in|at|from|amazon(\.in|\.com|\.co\.uk)?|flipkart|online|store|stores|compare|everywhere|all|both|cheapest|deal|deals|buy|shop|me|please|search|look up|and|la|le|il|lla|sollu|sol|paaru|paru|enna|evlo|evvalavu|vilai|kaatu|venum|thedu|podu|pannu)\b""", RegexOption.IGNORE_CASE).replace(product, " ")
        product = Regex("""[?!.,]""").replace(product, " ")
        return product.split(Regex("""\s+""")).filter { it.isNotEmpty() }.joinToString(" ")
    }

    fun knownSite(name: String): String? = mapOf(
        "youtube" to "https://www.youtube.com", "gmail" to "https://mail.google.com", "amazon" to "https://www.$defaultAmazon",
        "flipkart" to "https://www.flipkart.com", "google" to "https://www.google.com", "github" to "https://github.com",
        "chatgpt" to "https://chatgpt.com", "netflix" to "https://www.netflix.com", "linkedin" to "https://www.linkedin.com",
        "instagram" to "https://www.instagram.com", "twitter" to "https://x.com", "x" to "https://x.com", "reddit" to "https://www.reddit.com",
        "wikipedia" to "https://en.wikipedia.org", "claude" to "https://claude.ai", "perplexity" to "https://www.perplexity.ai",
    )[name.lowercase(Locale.ROOT)]
}

/** A short reply that only declines, such as "I'm sorry, but I can't help with that." */
fun isRefusal(text: String): Boolean {
    if (text.length >= 900) return false
    val head = text.take(220).lowercase(Locale.ROOT).replace('’', '\'')
    return Regex("""^(i'?m sorry|i am sorry|sorry, (but )?i|i can'?not|i can't|i won'?t|i'?m not able|i am not able|i'?m unable|i am unable|as an ai|i must decline|i'?m afraid i can'?t|unfortunately,? i can'?t)""").containsMatchIn(head)
        || Regex("""^(i understand|i see|thank you for)[^.]{0,160}\.\s*(however|but),?\s+(i|as an ai)\b[^.]{0,40}\b(can'?t|cannot|must|won'?t|unable|not able|not programmed|not appropriate)""").containsMatchIn(head)
}
