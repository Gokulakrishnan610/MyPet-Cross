package dev.nova.app.tools

import android.Manifest
import android.content.ContentUris
import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.provider.AlarmClock
import android.provider.CalendarContract
import androidx.core.content.ContextCompat
import java.text.SimpleDateFormat
import java.util.Calendar
import java.util.Date
import java.util.Locale
import java.util.TimeZone

sealed interface ToolCall {
    data class Alarm(val at: Long, val label: String) : ToolCall
    data class Timer(val seconds: Int, val label: String) : ToolCall
    data class Reminder(val title: String, val at: Long) : ToolCall
    data class Event(val title: String, val start: Long, val minutes: Int, val place: String?) : ToolCall
    data class Schedule(val days: Int) : ToolCall
}

class ToolResult(val reply: String, val action: String)

/**
 * Understands everyday requests like "set an alarm for 6:30" without needing a language model,
 * so the phone's actions are exact and work even when no model is downloaded.
 */
object IntentParser {
    private val timeToken = Regex("""(?i)\b(\d{1,2})(?:[:.](\d{2}))?\s*(a\.?m\.?|p\.?m\.?)?""")
    private val duration = Regex("""(?i)\b(\d+(?:\.\d+)?)\s*(seconds?|secs?|minutes?|mins?|hours?|hrs?|hr)\b""")
    private val days = listOf("sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday")

    private fun seconds(text: String): Int? {
        val m = duration.find(text) ?: return null
        val n = m.groupValues[1].toDouble()
        val unit = m.groupValues[2].lowercase()
        return (when { unit.startsWith("h") -> n * 3600; unit.startsWith("m") -> n * 60; else -> n }).toInt()
    }

    private fun parseClock(text: String, afterWord: Boolean = true): Pair<Int, Int>? {
        val source = if (afterWord) Regex("""(?i)\b(?:at|for|by|around)\s+(.*)""").find(text)?.groupValues?.get(1) ?: text else text
        val m = timeToken.find(source) ?: return null
        var hour = m.groupValues[1].toInt()
        val minute = m.groupValues[2].ifEmpty { "0" }.toInt()
        val meridiem = m.groupValues[3].lowercase().replace(".", "")
        if (hour > 23 || minute > 59) return null
        if (meridiem.isEmpty() && m.groupValues[2].isEmpty() && afterWord.not()) return null
        if (meridiem == "pm" && hour < 12) hour += 12
        if (meridiem == "am" && hour == 12) hour = 0
        return hour to minute
    }

    /** The next moment this clock time happens. A bare "6" picks whichever of 6 am or 6 pm comes first. */
    private fun nextTime(hour: Int, minute: Int, hasMeridiem: Boolean, now: Calendar, dayOffset: Int = 0): Long {
        fun at(h: Int): Calendar = (now.clone() as Calendar).apply {
            add(Calendar.DAY_OF_YEAR, dayOffset); set(Calendar.HOUR_OF_DAY, h); set(Calendar.MINUTE, minute); set(Calendar.SECOND, 0); set(Calendar.MILLISECOND, 0)
        }
        val first = at(hour)
        if (dayOffset > 0 || hasMeridiem || hour > 12 || hour == 0) {
            if (dayOffset == 0 && first.before(now)) first.add(Calendar.DAY_OF_YEAR, 1)
            return first.timeInMillis
        }
        val options = listOf(at(hour % 12), at(hour % 12 + 12)).map { if (it.before(now)) it.apply { add(Calendar.DAY_OF_YEAR, 1) } else it }
        return options.minOf { it.timeInMillis }
    }

    private fun dayOffset(text: String, now: Calendar): Int {
        val lower = text.lowercase()
        if (Regex("""\btomorrow\b""").containsMatchIn(lower)) return 1
        if (Regex("""\btoday|tonight\b""").containsMatchIn(lower)) return 0
        for ((i, name) in days.withIndex()) if (Regex("""\b$name\b""").containsMatchIn(lower)) {
            val today = now.get(Calendar.DAY_OF_WEEK) - 1
            return ((i - today + 7) % 7).let { if (it == 0) 7 else it }
        }
        return 0
    }

    private fun hasMeridiem(text: String) = Regex("""(?i)\d\s*(a\.?m\.?|p\.?m\.?)\b""").containsMatchIn(text)

    /** For a request that is clearly an action but is missing its time, so the assistant can ask instead of guessing. */
    fun needsMoreInfo(raw: String): String? {
        val lower = raw.lowercase()
        return when {
            Regex("""(set|start|make).*timer""").containsMatchIn(lower) -> "For how long? For example: “timer for 10 minutes”."
            Regex("""(set|make|create).*alarm""").containsMatchIn(lower) || Regex("""wake me( up)?""").containsMatchIn(lower) ->
                "What time should I set it for? For example: “alarm for 6:30 am”."
            Regex("""remind me""").containsMatchIn(lower) -> "When should I remind you? For example: “remind me to call Amma at 5 pm”."
            Regex("""(add|create|schedule).*(meeting|event|appointment)""").containsMatchIn(lower) ->
                "When is it? For example: “add a meeting with Ravi tomorrow at 3 pm for 30 minutes”."
            else -> null
        }
    }

    fun parse(raw: String, now: Calendar = Calendar.getInstance()): ToolCall? {
        val text = raw.trim()
        val lower = text.lowercase()

        // What is on my schedule?
        if (Regex("""\b(schedule|calendar|agenda)\b""").containsMatchIn(lower) &&
            Regex("""\b(what|show|check|read|tell|list)\b""").containsMatchIn(lower)) {
            val n = Regex("""\b(\d+)\s*days?\b""").find(lower)?.groupValues?.get(1)?.toInt()
            return ToolCall.Schedule(n ?: if ("week" in lower) 7 else if ("tomorrow" in lower) 2 else 1)
        }
        // Timer
        if (Regex("""\btimer\b""").containsMatchIn(lower)) {
            val s = seconds(lower) ?: return null
            val label = Regex("""(?i)\bfor\s+(?!\d)(.+)$""").find(text)?.groupValues?.get(1)?.trim()?.take(40) ?: "Timer"
            return ToolCall.Timer(s.coerceIn(5, 86_400), label)
        }
        // Reminder
        if (Regex("""\bremind me\b""").containsMatchIn(lower)) {
            val inSeconds = Regex("""\bin\s+(\d+(?:\.\d+)?\s*(?:seconds?|secs?|minutes?|mins?|hours?|hrs?))""").find(lower)?.groupValues?.get(1)?.let { seconds(it) }
            val clock = parseClock(lower)
            val at: Long = when {
                inSeconds != null -> now.timeInMillis + inSeconds * 1000L
                clock != null -> nextTime(clock.first, clock.second, hasMeridiem(lower), now, dayOffset(lower, now))
                else -> return null
            }
            var title = Regex("""(?i)remind me\s*(?:to\s+)?(.*)""").find(text)?.groupValues?.get(1) ?: return null
            title = title.replace(Regex("""(?i)\b(?:in\s+\d+(?:\.\d+)?\s*\w+|(?:at|by)\s+\d{1,2}(?:[:.]\d{2})?\s*(?:a\.?m\.?|p\.?m\.?)?|tomorrow|today|tonight)\b"""), "")
                .replace(Regex("""\s+"""), " ").trim().trimEnd('.', ',').replace(Regex("""(?i)^to\s+"""), "")
            if (title.isEmpty()) title = "Reminder"
            return ToolCall.Reminder(title.replaceFirstChar { it.uppercase() }, at)
        }
        // Alarm
        if (Regex("""\balarm\b""").containsMatchIn(lower) || Regex("""\bwake me( up)?\b""").containsMatchIn(lower)) {
            val clock = parseClock(lower) ?: return null
            val label = Regex("""(?i)\b(?:called|named|labell?ed)\s+(.+)$""").find(text)?.groupValues?.get(1)?.trim()?.take(40) ?: "NOVA alarm"
            return ToolCall.Alarm(nextTime(clock.first, clock.second, hasMeridiem(lower), now, dayOffset(lower, now)), label)
        }
        // Calendar event
        if (Regex("""\b(add|create|schedule|book|put)\b""").containsMatchIn(lower) &&
            Regex("""\b(meeting|event|appointment|call|lunch|dinner|class)\b""").containsMatchIn(lower)) {
            val clock = parseClock(lower) ?: return null
            val minutes = Regex("""(?i)\bfor\s+(\d+(?:\.\d+)?\s*(?:minutes?|mins?|hours?|hrs?))""").find(lower)?.groupValues?.get(1)?.let { seconds(it) }?.div(60) ?: 60
            val start = nextTime(clock.first, clock.second, hasMeridiem(lower), now, dayOffset(lower, now))
            var title = Regex("""(?i)\b(?:add|create|schedule|book|put)\s+(?:an?\s+|the\s+)?(?:event|meeting|appointment)?\s*(?:called|named|for|with)?\s*(.*)""").find(text)?.groupValues?.get(1) ?: text
            title = title.replace(Regex("""(?i)\b(?:on my calendar|to my calendar|in my calendar|tomorrow|today|tonight|(?:on\s+)?(?:${days.joinToString("|")})|(?:at|by)\s+\d{1,2}(?:[:.]\d{2})?\s*(?:a\.?m\.?|p\.?m\.?)?|for\s+\d+(?:\.\d+)?\s*\w+)\b"""), "")
                .replace(Regex("""\s+"""), " ").trim().trimEnd('.', ',')
            if (title.isEmpty() || title.equals("meeting", true)) title = "Event"
            return ToolCall.Event(title.replaceFirstChar { it.uppercase() }, start, minutes.coerceIn(5, 1440), null)
        }
        return null
    }
}

class PhoneTools(private val context: Context) {
    private val shortTime = SimpleDateFormat("EEE d MMM, h:mm a", Locale.getDefault())

    fun permissionsFor(call: ToolCall): List<String> = when (call) {
        is ToolCall.Event -> listOf(Manifest.permission.WRITE_CALENDAR, Manifest.permission.READ_CALENDAR)
        is ToolCall.Schedule -> listOf(Manifest.permission.READ_CALENDAR)
        else -> emptyList()
    }

    fun missing(call: ToolCall): List<String> =
        permissionsFor(call).filter { ContextCompat.checkSelfPermission(context, it) != PackageManager.PERMISSION_GRANTED }

    fun run(call: ToolCall): ToolResult = try {
        when (call) {
            is ToolCall.Alarm -> setAlarm(call.at, call.label, if (call.label == "NOVA alarm") "Alarm" else "Alarm “${call.label}”")
            is ToolCall.Reminder -> setAlarm(call.at, "Reminder: ${call.title}", "Reminder “${call.title}”")
            is ToolCall.Timer -> {
                val intent = Intent(AlarmClock.ACTION_SET_TIMER).putExtra(AlarmClock.EXTRA_LENGTH, call.seconds)
                    .putExtra(AlarmClock.EXTRA_MESSAGE, call.label).putExtra(AlarmClock.EXTRA_SKIP_UI, true).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                context.startActivity(intent)
                val length = if (call.seconds >= 3600) "%.1f hours".format(call.seconds / 3600.0) else if (call.seconds >= 60) "${call.seconds / 60} min" else "${call.seconds} sec"
                ToolResult("Timer started for $length.", if (call.label == "Timer") "Timer for $length" else "Timer “${call.label}” for $length")
            }
            is ToolCall.Event -> addEvent(call)
            is ToolCall.Schedule -> readSchedule(call.days)
        }
    } catch (e: Exception) {
        ToolResult("That did not work: ${e.message ?: "unknown error"}.", "")
    }

    private fun setAlarm(at: Long, label: String, log: String): ToolResult {
        val c = Calendar.getInstance().apply { timeInMillis = at }
        val intent = Intent(AlarmClock.ACTION_SET_ALARM)
            .putExtra(AlarmClock.EXTRA_HOUR, c.get(Calendar.HOUR_OF_DAY)).putExtra(AlarmClock.EXTRA_MINUTES, c.get(Calendar.MINUTE))
            .putExtra(AlarmClock.EXTRA_MESSAGE, label).putExtra(AlarmClock.EXTRA_SKIP_UI, true).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        context.startActivity(intent)
        val when_ = shortTime.format(Date(at))
        return ToolResult("Done. $log is set for $when_. You can see it in the Clock app.", "$log set for $when_")
    }

    private fun addEvent(call: ToolCall.Event): ToolResult {
        val resolver = context.contentResolver
        val calendarId = resolver.query(CalendarContract.Calendars.CONTENT_URI, arrayOf(CalendarContract.Calendars._ID),
            "${CalendarContract.Calendars.CALENDAR_ACCESS_LEVEL} >= ? AND ${CalendarContract.Calendars.VISIBLE} = 1",
            arrayOf(CalendarContract.Calendars.CAL_ACCESS_CONTRIBUTOR.toString()), "${CalendarContract.Calendars.IS_PRIMARY} DESC")
            ?.use { if (it.moveToFirst()) it.getLong(0) else null }
            ?: return ToolResult("No calendar that can be written to was found on this phone.", "")
        val values = ContentValues().apply {
            put(CalendarContract.Events.CALENDAR_ID, calendarId)
            put(CalendarContract.Events.TITLE, call.title)
            put(CalendarContract.Events.DTSTART, call.start)
            put(CalendarContract.Events.DTEND, call.start + call.minutes * 60_000L)
            put(CalendarContract.Events.EVENT_TIMEZONE, TimeZone.getDefault().id)
            call.place?.let { put(CalendarContract.Events.EVENT_LOCATION, it) }
            put(CalendarContract.Events.HAS_ALARM, 1)
        }
        val uri = resolver.insert(CalendarContract.Events.CONTENT_URI, values) ?: return ToolResult("The calendar did not accept the event.", "")
        resolver.insert(CalendarContract.Reminders.CONTENT_URI, ContentValues().apply {
            put(CalendarContract.Reminders.EVENT_ID, ContentUris.parseId(uri)); put(CalendarContract.Reminders.MINUTES, 10)
            put(CalendarContract.Reminders.METHOD, CalendarContract.Reminders.METHOD_ALERT)
        })
        val when_ = shortTime.format(Date(call.start))
        return ToolResult("Added “${call.title}” to your calendar for $when_.", "Event “${call.title}” on $when_")
    }

    private fun readSchedule(days: Int): ToolResult {
        val start = System.currentTimeMillis()
        val end = start + days.coerceIn(1, 14) * 86_400_000L
        val lines = mutableListOf<String>()
        CalendarContract.Instances.query(context.contentResolver, arrayOf(CalendarContract.Instances.TITLE, CalendarContract.Instances.BEGIN), start, end)
            ?.use { while (it.moveToNext() && lines.size < 10) lines += "• ${it.getString(0) ?: "Untitled"} — ${shortTime.format(Date(it.getLong(1)))}" }
        val text = if (lines.isEmpty()) "Nothing is on your calendar for the next ${if (days == 1) "day" else "$days days"}." else lines.joinToString("\n")
        return ToolResult(text, "Checked your calendar for the next ${if (days == 1) "day" else "$days days"}")
    }
}
