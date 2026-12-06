package dev.rova.link

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json

const val ROVALINK_VERSION = 3
const val SERVICE_TYPE = "_rovalink._tcp"
val SUPPORTED_APPS = listOf("Calendar", "Reminders", "Notes", "Calculator", "Mail", "Safari")

@Serializable
enum class Action {
    @SerialName("chat") Chat,
    @SerialName("search") Search,
    @SerialName("openApp") OpenApp,
    @SerialName("automate") Automate,
}

@Serializable
enum class JobState {
    @SerialName("queued") Queued,
    @SerialName("awaitingApproval") AwaitingApproval,
    @SerialName("running") Running,
    @SerialName("complete") Complete,
    @SerialName("failed") Failed,
    @SerialName("cancelled") Cancelled,
}

@Serializable
enum class Operation {
    @SerialName("status") Status,
    @SerialName("submit") Submit,
    @SerialName("cancel") Cancel,
    @SerialName("snapshot") Snapshot,
    @SerialName("models") Models,
    @SerialName("pullModel") PullModel,
    @SerialName("cancelModel") CancelModel,
    @SerialName("deleteModel") DeleteModel,
    @SerialName("clearJobs") ClearJobs,
    @SerialName("removeJob") RemoveJob,
}

@Serializable
data class Job(
    val id: String,
    val action: Action,
    val prompt: String,
    val state: JobState = JobState.Queued,
    val result: String = "",
) {
    val active: Boolean
        get() = state == JobState.Queued || state == JobState.AwaitingApproval || state == JobState.Running
}

@Serializable
data class ModelInfo(
    val name: String,
    val role: String = "",
    val installed: Boolean = false,
    val bytes: Long = 0,
    val progress: Double? = null,
    val busy: String? = null,
    val error: String? = null,
    val details: String? = null,
    val modified: String? = null,
    val digest: String? = null,
    val builtIn: Boolean? = null,
    val fit: String? = null,
    val fitNote: String? = null,
    val custom: Boolean? = null,
)

@Serializable
data class RuntimeInfo(
    val macName: String = "",
    val version: String = "",
    val running: Boolean = false,
    val endpoint: String = "",
    val modelsPath: String = "",
    val modelsBytes: Long = 0,
    val freeBytes: Long = 0,
    val note: String = "",
)

@Serializable
data class Request(
    val token: String,
    val operation: Operation,
    val version: Int = ROVALINK_VERSION,
    val id: String? = null,
    val action: Action? = null,
    val prompt: String? = null,
)

@Serializable
data class Reply(
    val revision: Int = 0,
    val jobs: List<Job> = emptyList(),
    val error: String? = null,
    val snapshot: String? = null,
    val models: List<ModelInfo>? = null,
    val runtime: RuntimeInfo? = null,
    val allowsControl: Boolean? = null,
    /** What the computer can do. Null on older hosts, which means "assume everything". */
    val capabilities: List<String>? = null,
)

/** Matches Swift's Codable output: optional fields are left out instead of being null. */
val RovaJson = Json {
    ignoreUnknownKeys = true
    explicitNulls = false
    encodeDefaults = true
}
