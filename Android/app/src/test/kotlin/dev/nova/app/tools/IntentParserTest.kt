package dev.nova.app.tools

import java.util.Calendar
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertIs
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class IntentParserTest {
    // Tuesday 10 November 2026, 10:00
    private val now = Calendar.getInstance().apply { set(2026, Calendar.NOVEMBER, 10, 10, 0, 0); set(Calendar.MILLISECOND, 0) }
    private fun cal(ms: Long) = Calendar.getInstance().apply { timeInMillis = ms }

    @Test fun alarmWithMeridiem() {
        val call = assertIs<ToolCall.Alarm>(assertNotNull(IntentParser.parse("Set an alarm for 6:30 am", now)))
        val c = cal(call.at); assertEquals(6, c.get(Calendar.HOUR_OF_DAY)); assertEquals(30, c.get(Calendar.MINUTE)); assertEquals(11, c.get(Calendar.DAY_OF_MONTH))
    }

    @Test fun bareHourPicksSoonest() {
        val call = assertIs<ToolCall.Alarm>(assertNotNull(IntentParser.parse("wake me up at 6", now)))
        assertEquals(18, cal(call.at).get(Calendar.HOUR_OF_DAY)) // 6 pm is sooner than tomorrow 6 am
        assertEquals(10, cal(call.at).get(Calendar.DAY_OF_MONTH))
    }

    @Test fun tomorrowAlarm() {
        val call = assertIs<ToolCall.Alarm>(assertNotNull(IntentParser.parse("set an alarm for 7 am tomorrow", now)))
        assertEquals(11, cal(call.at).get(Calendar.DAY_OF_MONTH)); assertEquals(7, cal(call.at).get(Calendar.HOUR_OF_DAY))
    }

    @Test fun timers() {
        assertEquals(120, assertIs<ToolCall.Timer>(assertNotNull(IntentParser.parse("timer for 2 minutes", now))).seconds)
        assertEquals(1800, assertIs<ToolCall.Timer>(assertNotNull(IntentParser.parse("Start a 30 minute timer", now))).seconds)
        assertEquals(5400, assertIs<ToolCall.Timer>(assertNotNull(IntentParser.parse("set a timer for 1.5 hours", now))).seconds)
    }

    @Test fun reminders() {
        val a = assertIs<ToolCall.Reminder>(assertNotNull(IntentParser.parse("Remind me to call Amma at 5 pm today", now)))
        assertEquals("Call Amma", a.title); assertEquals(17, cal(a.at).get(Calendar.HOUR_OF_DAY))
        val b = assertIs<ToolCall.Reminder>(assertNotNull(IntentParser.parse("remind me in 20 minutes to drink water", now)))
        assertEquals("Drink water", b.title); assertEquals(now.timeInMillis + 20 * 60_000, b.at)
    }

    @Test fun events() {
        val e = assertIs<ToolCall.Event>(assertNotNull(IntentParser.parse("Add a meeting with Ravi tomorrow at 3 pm for 30 minutes", now)))
        assertEquals(30, e.minutes); assertEquals(15, cal(e.start).get(Calendar.HOUR_OF_DAY)); assertEquals(11, cal(e.start).get(Calendar.DAY_OF_MONTH))
        assertTrue(e.title.contains("Ravi"), e.title)
    }

    @Test fun schedule() {
        assertEquals(3, assertIs<ToolCall.Schedule>(assertNotNull(IntentParser.parse("What's on my schedule for the next 3 days?", now))).days)
        assertEquals(1, assertIs<ToolCall.Schedule>(assertNotNull(IntentParser.parse("what is on my calendar", now))).days)
    }

    @Test fun ordinaryChatIsLeftAlone() {
        assertNull(IntentParser.parse("What is the capital of France?", now))
        assertNull(IntentParser.parse("Tell me about alarm clocks in history", now))
        assertNull(IntentParser.parse("Set an alarm", now)) // no time given: ask instead of guessing
    }
}
