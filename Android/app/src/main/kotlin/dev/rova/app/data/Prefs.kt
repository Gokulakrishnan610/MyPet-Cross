package dev.rova.app.data

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue

/** Settings kept on this phone. Observable, so screens update the moment a value changes. */
class Prefs private constructor(context: Context) {
    private val store = context.applicationContext.getSharedPreferences("rova", 0)

    var pet by mutableStateOf(store.getString("pet", "ember") ?: "ember")
        private set
    var petShown by mutableStateOf(store.getBoolean("petShown", true)); private set
    var autoRead by mutableStateOf(store.getBoolean("autoRead", false)); private set
    var voiceId by mutableStateOf(store.getString("voiceId", "") ?: ""); private set
    var creativity by mutableStateOf(store.getFloat("creativity", 0.35f)); private set
    var memory by mutableStateOf(store.getString("memory", "") ?: ""); private set
    /** -1 = do not save chats, 0 = never delete, otherwise days to keep. */
    var historyDays by mutableStateOf(store.getInt("historyDays", 3)); private set
    var activeModel by mutableStateOf(store.getString("activeModel", "") ?: ""); private set
    var wake by mutableStateOf(store.getBoolean("wake", false)); private set
    var floatingPet by mutableStateOf(store.getBoolean("floatingPet", false)); private set

    fun putPet(v: String) { pet = v; store.edit().putString("pet", v).apply() }
    fun putPetShown(v: Boolean) { petShown = v; store.edit().putBoolean("petShown", v).apply() }
    fun putAutoRead(v: Boolean) { autoRead = v; store.edit().putBoolean("autoRead", v).apply() }
    fun putVoiceId(v: String) { voiceId = v; store.edit().putString("voiceId", v).apply() }
    fun putCreativity(v: Float) { creativity = v; store.edit().putFloat("creativity", v).apply() }
    fun putMemory(v: String) { memory = v.take(500); store.edit().putString("memory", memory).apply() }
    fun putHistoryDays(v: Int) { historyDays = v; store.edit().putInt("historyDays", v).apply() }
    fun putActiveModel(v: String) { activeModel = v; store.edit().putString("activeModel", v).apply() }
    fun putWake(v: Boolean) { wake = v; store.edit().putBoolean("wake", v).apply() }
    fun putFloatingPet(v: Boolean) { floatingPet = v; store.edit().putBoolean("floatingPet", v).apply() }

    companion object {
        @Volatile private var instance: Prefs? = null
        fun get(context: Context): Prefs = instance ?: synchronized(this) { instance ?: Prefs(context).also { instance = it } }
    }
}
