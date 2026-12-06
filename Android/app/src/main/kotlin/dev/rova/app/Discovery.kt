package dev.rova.app

import android.content.Context
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import android.net.wifi.WifiManager
import android.os.Build
import dev.rova.link.SERVICE_TYPE
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import java.net.Inet4Address

data class FoundComputer(val name: String, val host: String, val port: Int)

/** Finds computers running Rova on the same Wi-Fi through DNS-SD (the same service Bonjour uses). */
class Discovery(context: Context) {
    private val nsd = context.getSystemService(Context.NSD_SERVICE) as NsdManager
    private val wifi = context.applicationContext.getSystemService(Context.WIFI_SERVICE) as WifiManager
    private var lock: WifiManager.MulticastLock? = null
    private var listener: NsdManager.DiscoveryListener? = null
    private val pending = ArrayDeque<NsdServiceInfo>()
    private var resolving = false
    private val found = LinkedHashMap<String, FoundComputer>()
    private val _computers = MutableStateFlow<List<FoundComputer>>(emptyList())
    val computers: StateFlow<List<FoundComputer>> = _computers
    private val _error = MutableStateFlow("")
    val error: StateFlow<String> = _error

    fun start() {
        if (listener != null) return
        lock = wifi.createMulticastLock("rova-nsd").apply { setReferenceCounted(false); acquire() }
        val discovery = object : NsdManager.DiscoveryListener {
            override fun onDiscoveryStarted(serviceType: String) { _error.value = "" }
            override fun onServiceFound(info: NsdServiceInfo) { synchronized(this@Discovery) { pending.add(info) }; resolveNext() }
            override fun onServiceLost(info: NsdServiceInfo) {
                synchronized(this@Discovery) { found.remove(info.serviceName); publish() }
            }
            override fun onDiscoveryStopped(serviceType: String) {}
            override fun onStartDiscoveryFailed(serviceType: String, errorCode: Int) { _error.value = "Discovery failed ($errorCode)"; listener = null }
            override fun onStopDiscoveryFailed(serviceType: String, errorCode: Int) {}
        }
        listener = discovery
        nsd.discoverServices("$SERVICE_TYPE.", NsdManager.PROTOCOL_DNS_SD, discovery)
    }

    fun stop() {
        listener?.let { runCatching { nsd.stopServiceDiscovery(it) } }
        listener = null
        lock?.let { if (it.isHeld) it.release() }
        lock = null
        synchronized(this) { found.clear(); pending.clear(); resolving = false; publish() }
    }

    private fun publish() { _computers.value = found.values.toList() }

    private fun resolveNext() {
        val next = synchronized(this) {
            if (resolving) return
            val item = pending.removeFirstOrNull() ?: return
            resolving = true
            item
        }
        @Suppress("DEPRECATION")
        nsd.resolveService(next, object : NsdManager.ResolveListener {
            override fun onResolveFailed(info: NsdServiceInfo, errorCode: Int) { done() }
            override fun onServiceResolved(info: NsdServiceInfo) {
                val address = if (Build.VERSION.SDK_INT >= 34) {
                    info.hostAddresses.let { list -> list.firstOrNull { it is Inet4Address } ?: list.firstOrNull() }
                } else {
                    @Suppress("DEPRECATION") info.host
                }
                if (address != null) {
                    synchronized(this@Discovery) {
                        found[info.serviceName] = FoundComputer(info.serviceName, address.hostAddress ?: "", info.port)
                        publish()
                    }
                }
                done()
            }
            private fun done() { synchronized(this@Discovery) { resolving = false }; resolveNext() }
        })
    }
}
