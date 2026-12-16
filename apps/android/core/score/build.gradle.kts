plugins {
    alias(libs.plugins.kotlin.jvm)
}

kotlin {
    jvmToolchain(17)
    // A1: the DOM reading of the MEI that parseMei replaced, kept only to test the streamed one against.
    sourceSets["test"].kotlin.srcDir("src/meiReference/kotlin")
}

dependencies {
    implementation(libs.kotlinx.serialization.json)
    testImplementation(libs.junit)
}
