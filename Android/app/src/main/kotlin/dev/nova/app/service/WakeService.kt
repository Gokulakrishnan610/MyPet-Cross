package dev.nova.app.service

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.speech.RecognitionListener
import android.speech.RecognizerIntent
import android.speech.SpeechRecognizer
import androidx.core.app.NotificationCompat
import dev.nova.app.MainActivity
import dev.nova.app.PhoneAssistant
import dev.nova.app.R
import dev.nova.app.Speaker
import java.util.Locale

/**
 * Listens for "Hey Nova" in the background. Android shows a notification while it listens, with a Stop button,
 * and the orange microphone indicator is shown by the system.
 */
class WakeService : Service() {
    private val handler = Handler(Looper.getMainLooper())
    private var recognizer: SpeechRecognizer? = null
    private var speaker: Speaker? = null
    private var awaitingCommand = false
    private var stopped = false
    private lateinit var assistant: PhoneAssistant

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) { assistant = PhoneAssistant.get(this); assistant.prefs.putWake(false); shutdown(); return START_NOT_STICKY }
        assistant = PhoneAssistant.get(this)
        stopped = false
        startForegroundCompat(notification("Listening for “Hey Nova”", "Say “Hey Nova”, then your request."))
        if (speaker == null) speaker = Speaker(this, assistant.prefs.voiceId).also { it.onDone = { handler.postDelayed({ listen() }, 400) } }
        listen()
        return START_STICKY
    }

    private fun startForegroundCompat(n: Notification) {
        if (Build.VERSION.SDK_INT >= 29) startForeground(ID, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE) else startForeground(ID, n)
    }

    private fun notification(title: String, text: String): Notification {
        val nm = getSystemService(NotificationManager::class.java)
        if (Build.VERSION.SDK_INT >= 26) nm.createNotificationChannel(NotificationChannel(CHANNEL, "NOVA listening", NotificationManager.IMPORTANCE_LOW))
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
        if (!SpeechRecognizer.isRecognitionAvailable(this)) { status("Speech recognition unavailable", "This phone cannot listen for “Hey Nova”."); return }
        recognizer?.destroy()
        val r = SpeechRecognizer.createSpeechRecognizer(this)
        recognizer = r
        r.setRecognitionListener(object : RecognitionListener {
            override fun onResults(results: Bundle?) {
                val text = results?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION)?.firstOrNull().orEmpty()
                handle(text)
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
            .putExtra(RecognizerIntent.EXTRA_LANGUAGE, Locale.US.toLanguageTag()).putExtra(RecognizerIntent.EXTRA_PREFER_OFFLINE, true))
    }

    private val phrase = Regex("""(?i)(?:\b(?:hey|hi|okay|ok)[\s,]+nova\b|^\s*nova\b)[\s,.!?:]*""")

    private fun handle(text: String) {
        val match = phrase.findAll(text).lastOrNull()
        val command = when {
            match != null -> text.substring(match.range.last + 1).trim()
            awaitingCommand -> text.trim()
            else -> null
        }
        when {
            command == null -> listen()
            command.isEmpty() -> { awaitingCommand = true; status("Listening…", "Go ahead."); handler.postDelayed({ awaitingCommand = false }, 8000); listen() }
            else -> {
                awaitingCommand = false
                status("Working on your request", command.take(60))
                assistant.send(command, fromVoice = true) { reply, _ ->
                    status("Listening for “Hey Nova”", "Say “Hey Nova”, then your request.")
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
        private const val CHANNEL = "nova_listening"
        const val ACTION_STOP = "dev.nova.app.STOP_WAKE"
        fun start(context: Context) { androidx.core.content.ContextCompat.startForegroundService(context, Intent(context, WakeService::class.java)) }
        fun stop(context: Context) { context.stopService(Intent(context, WakeService::class.java)) }
    }
}
