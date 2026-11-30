plugins {
    kotlin("jvm")
    kotlin("plugin.serialization")
}

kotlin { jvmToolchain(17) }

dependencies {
    implementation("org.jetbrains.kotlinx:kotlinx-serialization-json:1.8.1")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-core:1.10.2")
    testImplementation(kotlin("test"))
    testImplementation("org.jetbrains.kotlinx:kotlinx-coroutines-test:1.10.2")
}

tasks.test {
    useJUnitPlatform()
    // Interop tests find the Swift reference host through this variable (see ../../tools/run-mac-host.sh).
    environment("NOVA_MAC_HOST", System.getenv("NOVA_MAC_HOST") ?: "")
    testLogging { events("passed", "skipped", "failed"); showStandardStreams = true }
}
