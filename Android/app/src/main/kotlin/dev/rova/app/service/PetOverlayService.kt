package dev.rova.app.service

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.graphics.PixelFormat
import android.graphics.drawable.BitmapDrawable
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.provider.Settings
import android.view.GestureDetector
import android.view.Gravity
import android.view.MotionEvent
import android.view.WindowManager
import android.widget.ImageView
import androidx.compose.ui.graphics.asAndroidBitmap
import androidx.core.app.NotificationCompat
import dev.rova.app.MainActivity
import dev.rova.app.PhoneAssistant
import dev.rova.app.R
import dev.rova.app.ui.PetFrames
import dev.rova.app.ui.PetMode
import kotlin.random.Random

/** The pet floating over other apps. Tap to jump, double-tap to wander or rest, drag it anywhere. */
class PetOverlayService : Service() {
    private lateinit var windows: WindowManager
    private lateinit var view: ImageView
    private lateinit var params: WindowManager.LayoutParams
    private val handler = Handler(Looper.getMainLooper())
    private var mode = PetMode.Idle
    private var frame = 0
    private var wiggleUntil = 0L
    private var roaming = false
    private var dragging = false
    private lateinit var assistant: PhoneAssistant

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == "stop") { PhoneAssistant.get(this).prefs.putFloatingPet(false); stopSelf(); return START_NOT_STICKY }
        if (!Settings.canDrawOverlays(this)) { stopSelf(); return START_NOT_STICKY }
        startForegroundCompat()
        if (!::view.isInitialized) setup()
        return START_STICKY
    }

    private fun startForegroundCompat() {
        val nm = getSystemService(NotificationManager::class.java)
        if (Build.VERSION.SDK_INT >= 26) nm.createNotificationChannel(NotificationChannel(CHANNEL, "Rova pet", NotificationManager.IMPORTANCE_MIN))
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val stop = PendingIntent.getService(this, 2, Intent(this, PetOverlayService::class.java).setAction("stop"), PendingIntent.FLAG_IMMUTABLE)
        val n: Notification = NotificationCompat.Builder(this, CHANNEL).setSmallIcon(R.mipmap.ic_launcher).setContentTitle("Rova pet is on screen")
            .setContentText("Tap to open Rova.").setOngoing(true).setContentIntent(open).addAction(0, "Hide pet", stop).build()
        if (Build.VERSION.SDK_INT >= 34) startForeground(ID, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE) else startForeground(ID, n)
    }

    private fun setup() {
        assistant = PhoneAssistant.get(this)
        windows = getSystemService(WINDOW_SERVICE) as WindowManager
        val size = (resources.displayMetrics.density * 84).toInt()
        view = ImageView(this)
        params = WindowManager.LayoutParams(size, size, WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS, PixelFormat.TRANSLUCENT)
            .apply { gravity = Gravity.TOP or Gravity.START; x = resources.displayMetrics.widthPixels - size - 24; y = resources.displayMetrics.heightPixels / 2 }
        val detector = GestureDetector(this, object : GestureDetector.SimpleOnGestureListener() {
            override fun onSingleTapConfirmed(e: MotionEvent): Boolean { mode = PetMode.Hop; frame = 0; return true }
            override fun onDoubleTap(e: MotionEvent): Boolean { roaming = !roaming; return true }
        })
        var startX = 0; var startY = 0; var touchX = 0f; var touchY = 0f
        view.setOnTouchListener { _, event ->
            detector.onTouchEvent(event)
            when (event.action) {
                MotionEvent.ACTION_DOWN -> { startX = params.x; startY = params.y; touchX = event.rawX; touchY = event.rawY; dragging = false }
                MotionEvent.ACTION_MOVE -> {
                    if (kotlin.math.abs(event.rawX - touchX) > 12 || kotlin.math.abs(event.rawY - touchY) > 12) dragging = true
                    if (dragging) { params.x = startX + (event.rawX - touchX).toInt(); params.y = startY + (event.rawY - touchY).toInt(); windows.updateViewLayout(view, params) }
                }
                MotionEvent.ACTION_UP -> dragging = false
            }
            true
        }
        windows.addView(view, params)
        // Inside Rova the in-app pet is shown, so the floating one steps aside while the app is open.
        androidx.lifecycle.ProcessLifecycleOwner.get().lifecycle.addObserver(foregroundObserver)
        handler.post(ticker)
        handler.postDelayed(wander, 2500)
    }

    private val foregroundObserver = androidx.lifecycle.LifecycleEventObserver { _, event ->
        when (event) {
            androidx.lifecycle.Lifecycle.Event.ON_START -> if (::view.isInitialized) view.visibility = android.view.View.GONE
            androidx.lifecycle.Lifecycle.Event.ON_STOP -> if (::view.isInitialized) view.visibility = android.view.View.VISIBLE
            else -> Unit
        }
    }

    private val ticker = object : Runnable {
        override fun run() {
            val pet = assistant.prefs.pet
            val next = when {
                mode == PetMode.Hop -> PetMode.Hop
                assistant.generating -> PetMode.Type
                roaming && !dragging -> PetMode.Walk
                else -> PetMode.Idle
            }
            if (next != mode && mode != PetMode.Hop) { mode = next; frame = 0 }
            val bitmap = PetFrames.frame(this@PetOverlayService, pet, mode, frame).asAndroidBitmap()
            view.setImageDrawable(BitmapDrawable(resources, bitmap))
            frame++
            if (mode == PetMode.Hop && frame >= mode.frames) { mode = PetMode.Idle; frame = 0 }
            handler.postDelayed(this, 66)
        }
    }

    private val wander = object : Runnable {
        override fun run() {
            if (roaming && !dragging) {
                val metrics = resources.displayMetrics
                val tx = Random.nextInt(0, (metrics.widthPixels - params.width).coerceAtLeast(1))
                val ty = Random.nextInt((metrics.heightPixels * 0.15).toInt(), (metrics.heightPixels * 0.7).toInt())
                android.animation.ValueAnimator.ofFloat(0f, 1f).apply {
                    duration = 1600
                    val sx = params.x; val sy = params.y
                    addUpdateListener { a -> val f = a.animatedValue as Float; params.x = (sx + (tx - sx) * f).toInt(); params.y = (sy + (ty - sy) * f).toInt()
                        runCatching { windows.updateViewLayout(view, params) } }
                    start()
                }
            }
            handler.postDelayed(this, Random.nextLong(3000, 6500))
        }
    }

    override fun onDestroy() {
        handler.removeCallbacksAndMessages(null)
        androidx.lifecycle.ProcessLifecycleOwner.get().lifecycle.removeObserver(foregroundObserver)
        if (::view.isInitialized) runCatching { windows.removeView(view) }
        super.onDestroy()
    }

    companion object {
        private const val ID = 4202
        private const val CHANNEL = "rova_pet"
        fun start(context: Context) { androidx.core.content.ContextCompat.startForegroundService(context, Intent(context, PetOverlayService::class.java)) }
        fun stop(context: Context) { context.stopService(Intent(context, PetOverlayService::class.java)) }
    }
}
