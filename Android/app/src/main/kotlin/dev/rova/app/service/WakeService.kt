package dev.rova.app.service

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.media.AudioManager
import android.media.ToneGenerator
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.speech.RecognitionListener
import android.speech.RecognizerIntent
import android.speech.SpeechRecognizer
import androidx.core.app.NotificationCompat
import dev.rova.app.MainActivity
import dev.rova.app.PhoneAssistant
import dev.rova.app.R
import dev.rova.app.Speaker
import dev.rova.agent.WakeWords
import java.util.Locale

/**
 * Listens for "Hey Rova" in the background. Android shows a notification while it listens, with a Stop button,
 * and the orange microphone indicator is shown by the system.
 */
class WakeService : Service() {
    private val handler = Handler(Looper.getMainLooper())
    private var recognizer: SpeechRecognizer? = null
    private var speaker: Speaker? = null
    // After "Hey Rova", or after Rova answers, the next thing said is a request even without the name.
    private var followUntil = 0L
    private var stopped = false
    private lateinit var assistant: PhoneAssistant

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) { assistant = PhoneAssistant.get(this); assistant.prefs.putWake(false); shutdown(); return START_NOT_STICKY }
        assistant = PhoneAssistant.get(this)
        stopped = false
        startForegroundCompat(notification("Listening for “Hey Rova”", "Say “Hey Rova”, then your request."))
        if (speaker == null) speaker = Speaker(this, assistant.prefs.voiceId).also { it.onDone = {
            // The follow-up window starts when Rova finishes speaking, not when the reply arrived.
            if (followUntil > 0) followUntil = System.currentTimeMillis() + 12_000
            handler.postDelayed({ listen() }, 400)
        } }
        listen()
        return START_STICKY
    }

    private fun startForegroundCompat(n: Notification) {
        if (Build.VERSION.SDK_INT >= 29) startForeground(ID, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE) else startForeground(ID, n)
    }

    private fun notification(title: String, text: String): Notification {
        val nm = getSystemService(NotificationManager::class.java)
        if (Build.VERSION.SDK_INT >= 26) nm.createNotificationChannel(NotificationChannel(CHANNEL, "Rova listening", NotificationManager.IMPORTANCE_LOW))
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val stop = PendingIntent.getService(this, 1, Intent(this, WakeService::class.java).setAction(ACTION_STOP), PendingIntent.FLAG_IMMUTABLE)
        return NotificationCompat.Builder(this, CHANNEL).setSmallIcon(R.mipmap.ic_launcher).setContentTitle(title).setContentText(text)
            .setOngoing(true).setContentIntent(open).addAction(0, "Stop", stop).setOnlyAlertOnce(true).build()
    }

    private fun status(title: String, text: String) {
        getSystemService(NotificationManager::class.java).notify(ID, notification(title, text))
    }

    private fun listen() {
        if (stopped || assistant.generating || speaker?.speaking == true) { if (!stopped) handler.postDelayed({ listen() }, 800); return }
        if (!SpeechRecognizer.isRecognitionAvailable(this)) { status("Speech recognition unavailable", "This phone cannot listen for “Hey Rova”."); return }
        recognizer?.destroy()
        val r = SpeechRecognizer.createSpeechRecognizer(this)
        recognizer = r
        r.setRecognitionListener(object : RecognitionListener {
            override fun onResults(results: Bundle?) {
                handle(results?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION).orEmpty())
            }
            override fun onError(error: Int) { handler.postDelayed({ listen() }, if (error == SpeechRecognizer.ERROR_RECOGNIZER_BUSY) 1500 else 600) }
            override fun onReadyForSpeech(params: Bundle?) {}
            override fun onBeginningOfSpeech() {}
            override fun onRmsChanged(rmsdB: Float) {}
            override fun onBufferReceived(buffer: ByteArray?) {}
            override fun onEndOfSpeech() {}
            override fun onPartialResults(partialResults: Bundle?) {}
            override fun onEvent(eventType: Int, params: Bundle?) {}
        })
        r.startListening(Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
            .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
            .putExtra(RecognizerIntent.EXTRA_LANGUAGE, Locale.US.toLanguageTag()).putExtra(RecognizerIntent.EXTRA_PREFER_OFFLINE, true)
            .putExtra(RecognizerIntent.EXTRA_MAX_RESULTS, 5)
            .apply { if (Build.VERSION.SDK_INT >= 33) putStringArrayListExtra(RecognizerIntent.EXTRA_BIASING_STRINGS, WakeWords.hints) })
    }

    private fun following() = System.currentTimeMillis() < followUntil

    private fun handle(guesses: List<String>) {
        val woke = WakeWords.command(guesses)
        val command = woke ?: guesses.firstOrNull()?.trim()?.takeIf { following() }
        when {
            command == null || (woke == null && WakeWords.isNoise(command)) -> listen()
            WakeWords.endsSession(command) -> { followUntil = 0; status("Listening for “Hey Rova”", "Say “Hey Rova”, then your request."); listen() }
            command.isEmpty() -> {
                if (!following()) runCatching { ToneGenerator(AudioManager.STREAM_NOTIFICATION, 60).startTone(ToneGenerator.TONE_PROP_ACK, 150) }
                followUntil = System.currentTimeMillis() + 10_000
                status("Listening…", "Go ahead.")
                handler.postDelayed({ listen() }, 250)
            }
            else -> {
                followUntil = 0
                status("Working on your request", command.take(60))
                assistant.send(command, fromVoice = true) { reply, _ ->
                    followUntil = System.currentTimeMillis() + 12_000
                    status("Listening…", "Ask a follow-up, or say “stop listening”.")
                    speaker?.speak(reply) ?: listen()
                }
                if (!assistant.generating && assistant.permissionRequest.isEmpty()) handler.postDelayed({ if (speaker?.speaking != true) listen() }, 1200)
            }
        }
    }

    private fun shutdown() {
        stopped = true
        handler.removeCallbacksAndMessages(null)
        recognizer?.destroy(); recognizer = null
        speaker?.shutdown(); speaker = null
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    override fun onDestroy() { stopped = true; handler.removeCallbacksAndMessages(null); recognizer?.destroy(); speaker?.shutdown(); super.onDestroy() }

    companion object {
        private const val ID = 4201
        private const val CHANNEL = "rova_listening"
        const val ACTION_STOP = "dev.rova.app.STOP_WAKE"
        fun start(context: Context) { androidx.core.content.ContextCompat.startForegroundService(context, Intent(context, WakeService::class.java)) }
        fun stop(context: Context) { context.stopService(Intent(context, WakeService::class.java)) }
    }
}
