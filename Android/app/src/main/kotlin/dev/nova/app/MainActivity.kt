package dev.nova.app

import android.content.Intent
import android.os.Bundle
import androidx.activity.enableEdgeToEdge
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.activity.viewModels
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import dev.nova.app.service.PetOverlayService
import dev.nova.app.service.WakeService
import dev.nova.app.ui.AgentScreen
import dev.nova.app.ui.ChatScreen
import dev.nova.app.ui.ComputerModelsScreen
import dev.nova.app.ui.ConnectionScreen
import dev.nova.app.ui.HomeScreen
import dev.nova.app.ui.NovaTheme
import dev.nova.app.ui.PhoneChatScreen
import dev.nova.app.ui.PhoneModelsScreen
import dev.nova.app.ui.ScreenScreen
import dev.nova.app.ui.SearchScreen
import dev.nova.app.ui.SettingsScreen
import dev.nova.app.ui.TasksScreen

class MainActivity : ComponentActivity() {
    private val link: LinkViewModel by viewModels()

    private var startRoute by mutableStateOf<Route?>(null)

    private fun handle(intent: Intent?) {
        intent ?: return
        intent.getStringExtra("route")?.let { name -> Route.values().firstOrNull { it.name == name }?.let { startRoute = it } }
        if (intent.action == Intent.ACTION_SEND) {
            intent.getStringExtra(Intent.EXTRA_TEXT)?.let { PhoneAssistant.get(this).incoming = it.take(1500); startRoute = Route.OnPhone }
        }
    }

    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); handle(intent) }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        handle(intent)
        val prefs = PhoneAssistant.get(this).prefs
        // Bring back the background features the user left on.
        if (prefs.wake && checkSelfPermission(android.Manifest.permission.RECORD_AUDIO) == android.content.pm.PackageManager.PERMISSION_GRANTED) WakeService.start(this)
        if (prefs.floatingPet && android.provider.Settings.canDrawOverlays(this)) PetOverlayService.start(this)
        setContent { NovaTheme { Root(link, startRoute) { startRoute = null } } }
    }
}

enum class Route { Home, OnPhone, PhoneModels, Connection, Chat, Search, Agent, Screen, Tasks, Models, Settings }

@Composable
fun Root(link: LinkViewModel, requested: Route?, consumed: () -> Unit) {
    var route by rememberSaveable { mutableStateOf(Route.Home) }
    androidx.compose.runtime.LaunchedEffect(requested) { if (requested != null) { route = requested; consumed() } }
    BackHandler(enabled = route != Route.Home) {
        route = when (route) {
            Route.Chat, Route.Search, Route.Agent, Route.Screen, Route.Tasks, Route.Models -> if (link.connected) Route.Connection else Route.Home
            Route.PhoneModels -> Route.OnPhone
            else -> Route.Home
        }
    }
    when (route) {
        Route.Home -> HomeScreen(link, go = { route = it })
        Route.OnPhone -> PhoneChatScreen(go = { route = it }, back = { route = Route.Home })
        Route.PhoneModels -> PhoneModelsScreen(back = { route = Route.OnPhone })
        Route.Connection -> ConnectionScreen(link, go = { route = it }, back = { route = Route.Home })
        Route.Chat -> ChatScreen(link, back = { route = Route.Connection })
        Route.Search -> SearchScreen(link, back = { route = Route.Connection })
        Route.Agent -> AgentScreen(link, back = { route = Route.Connection })
        Route.Screen -> ScreenScreen(link, back = { route = Route.Connection })
        Route.Tasks -> TasksScreen(link, back = { route = Route.Connection })
        Route.Models -> ComputerModelsScreen(link, back = { route = Route.Connection })
        Route.Settings -> SettingsScreen(link, go = { route = it }, back = { route = Route.Home })
    }
}
