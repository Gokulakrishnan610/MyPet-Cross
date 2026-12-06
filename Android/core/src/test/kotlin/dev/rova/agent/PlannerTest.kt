package dev.rova.agent

import java.io.File
import java.nio.file.Files
import java.util.Calendar
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class PlannerTest {
    private fun expect(request: String, vararg wanted: Pair<Skill, String?>) {
        val steps = TaskPlanner.split(Credentials.redact(request)).map(TaskPlanner::classify)
        assertEquals(wanted.size, steps.size, "steps for “$request”: $steps")
        steps.zip(wanted).forEach { (step, want) ->
            assertNotNull(step, "no rule for a part of “$request”")
            assertEquals(want.first, step.skill, "skill for “$request”")
            want.second?.let { assertEquals(it.lowercase(), step.input.lowercase(), "input for “$request”") }
        }
    }

    @Test fun youtube() { expect("play believer on youtube", Skill.youtube to "believer"); expect("youtube la believer song podu", Skill.youtube to "believer") }
    @Test fun multiPart() = expect("play believer on youtube and then tell me the price of airpods pro on amazon", Skill.youtube to "believer", Skill.shop to "airpods pro")
    @Test fun spokenFillers() = expect("a open whatsapp and open youtube in the chrome", Skill.openApp to "whatsapp", Skill.openURL to "https://www.youtube.com")
    @Test fun shop() = expect("amazon la boat airdopes 141 rate sollu", Skill.shop to "boat airdopes 141")
    @Test fun openThings() { expect("open youtube", Skill.openURL to "https://www.youtube.com"); expect("open whatsapp", Skill.openApp to "whatsapp") }
    @Test fun webAndChat() { expect("look up the latest news about the Chennai metro", Skill.webAnswer to null); expect("what is the capital of australia?", Skill.chat to null) }
    @Test fun memoryAndReminders() {
        expect("remember that my favourite editor is VS Code", Skill.remember to "my favourite editor is VS Code")
        expect("remind me to drink water in 20 minutes", Skill.reminder to "drink water")
        expect("every day at 8am, tell me the weather in Chennai", Skill.schedule to "tell me the weather in Chennai")
    }
    @Test fun phoneControls() {
        expect("set volume to 40", Skill.system to "volume 40"); expect("turn on the flashlight", Skill.system to "torch on")
        expect("what's my battery?", Skill.system to "battery"); expect("what time is it and what's today's date?", Skill.system to "now")
    }
    @Test fun everyday() {
        expect("morning briefing", Skill.briefing to null); expect("tell me when the price of iphone 16 drops below 60000", Skill.watch to null)
        expect("weekly summary", Skill.weekly to null); expect("translate this to tamil", Skill.clipboard to "translate to tamil")
        expect("save that as a skill called price-check", Skill.saveSkill to "price-check")
    }
    @Test fun passwordsAreHidden() {
        val redacted = Credentials.redact("log in with username gokul and password is Hunter2024 then open the dashboard")
        assertFalse("Hunter2024" in redacted)
        assertTrue(Credentials.containsSecret("the OTP: 482913"))
        assertFalse(Credentials.containsSecret("set a timer for 10 minutes"))
    }
    @Test fun refusals() {
        assertTrue(isRefusal("I'm sorry, but I can't help with that request."))
        assertTrue(isRefusal("I understand that you have requested a track. However, I must inform you that I am not programmed to do that."))
        assertFalse(isRefusal("Here is a Python function that reverses a list."))
    }
}

class EverydayTest {
    private val folder: File = Files.createTempDirectory("rova").toFile()
    private val now = Calendar.getInstance().apply { set(2027, Calendar.JANUARY, 15, 10, 0, 0) }

    @Test fun times() {
        for ((text, repeats) in listOf("in 10 minutes" to false, "at 18:30" to false, "6pm" to false, "tomorrow at 9am" to false,
            "on friday at 10:30" to false, "every 2 hours" to true, "every day at 8:00" to true, "daily 7am" to true)) {
            val w = TimeParser.parse(text, now)
            assertNotNull(w, text)
            assertTrue(w.next > now.timeInMillis, text)
            assertEquals(repeats, w.every != null, text)
        }
        assertNull(TimeParser.parse("whenever", now)); assertNull(TimeParser.parse("every 10 seconds", now))
    }

    @Test fun watches() {
        val (target, interval) = Watchers.parse("tell me when airpods pro on flipkart drops below 20k")!!
        assertEquals("airpods pro", target.product?.lowercase())
        assertEquals("flipkart.com", target.store)
        assertEquals(20_000.0, target.below)
        assertEquals("every 6 hours", interval)
        assertNull(Watchers.parse("open youtube.com and watch the video"))
    }

    @Test fun schedules() {
        val store = ScheduleStore(folder)
        store.add("remind", "stretch", "in 1 minute")
        store.add("task", "news", "every 2 hours")
        assertTrue(store.takeDue().isEmpty())
        assertEquals(2, store.takeDue(System.currentTimeMillis() + 3 * 3_600_000).size)
        assertEquals(1, store.load().size)
    }

    @Test fun memoryAndSkills() {
        val memory = LongMemory(folder)
        assertFailsWith<IllegalArgumentException> { memory.remember("my password is Hunter2024") }
        memory.remember("favourite colour is teal")
        assertTrue(memory.search("teal").isNotEmpty())
        assertTrue("teal" in memory.digest())
        assertEquals(1, memory.forget("teal"))
        assertEquals("greeting-card", memory.saveSkill("greeting-card", "make a greeting card for today with the date", listOf("Answer")))
        assertNotNull(memory.matchingSkill("please make me a greeting card for today"))
        memory.log("what is 2+2", "4")
        assertTrue(memory.weeklySummary().contains("1 request"))
    }

    @Test fun passages() {
        val text = "Project Falcon deadline is 20 March. Owner: Priya.\n" + "unrelated filler text\n".repeat(200)
        assertTrue("Priya" in Passages.rank(listOf("notes.txt" to text), "who owns project falcon")[0].text)
    }
}

class WakeWordsTest {
    @Test fun heardVariants() {
        assertEquals("", WakeWords.command("Hey Rova"))
        assertEquals("open notes", WakeWords.command("He rover open notes"))
        assertEquals("play believer on YouTube", WakeWords.command("Hereover, play believer on YouTube"))
        assertEquals("what time is it", WakeWords.command("Rova what time is it"))
        assertEquals("open notes", WakeWords.command(listOf("hero of open notes", "hey Rova open notes")))
        assertNull(WakeWords.command("However, play believer on YouTube"))
        assertNull(WakeWords.command("Rovers won the match"))
        assertTrue(WakeWords.endsSession("Stop listening.")); assertFalse(WakeWords.endsSession("close chrome"))
        assertTrue(WakeWords.isNoise(" Thank you.")); assertFalse(WakeWords.isNoise("open notes"))
    }
}
