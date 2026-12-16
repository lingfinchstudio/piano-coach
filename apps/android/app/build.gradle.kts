import java.net.URI

plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.android)
    alias(libs.plugins.kotlin.compose)
}

// Verovio (LGPL-3.0) is built from its pinned source release into its own libverovio.so.
val verovioVersion = "6.4.1"
val verovioRoot = rootProject.layout.projectDirectory.dir(".verovio")
val verovioSrc = verovioRoot.dir("verovio-version-$verovioVersion")

val fetchVerovio by tasks.registering {
    description = "Downloads and unpacks the Verovio $verovioVersion source release."
    val marker = verovioSrc.file("cmake/CMakeLists.txt").asFile
    outputs.file(marker)
    onlyIf { !marker.exists() }
    doLast {
        val archive = verovioRoot.file("verovio-$verovioVersion.tar.gz").asFile
        archive.parentFile.mkdirs()
        URI("https://github.com/rism-digital/verovio/archive/refs/tags/version-$verovioVersion.tar.gz")
            .toURL()
            .openStream()
            .use { input -> archive.outputStream().use { input.copyTo(it) } }
        project.copy {
            from(project.tarTree(project.resources.gzip(archive)))
            into(verovioRoot)
            exclude("*/bindings/**", "*/emscripten/**", "*/doc/**", "*/fonts/**", "*/test-suite/**")
        }
    }
}

val generatedAssets = layout.buildDirectory.dir("generated/pianocoach-assets")
val generatedVerovioAssets = layout.buildDirectory.dir("generated/verovio-assets")

// Bundles the shared example scores, the Android-only long ones (AN15), the three PDMX pieces
// from fixtures/complex (AN17; names and attribution in BundledScores.kt) and the library catalog
// with its pieces (D12; file paths mapped to asset names in LibraryAssets.kt), as assets.
val syncAssets by tasks.registering(Sync::class) {
    from(rootProject.file("../../fixtures/scores")) {
        include("*.musicxml")
        into("scores")
    }
    from(rootProject.file("../../fixtures/library/scores")) {
        include("*.musicxml")
        into("scores")
    }
    from(rootProject.file("../../fixtures/library")) {
        include("catalog.json")
        into("library")
    }
    from(rootProject.file("scores")) {
        include("*.musicxml")
        into("scores")
    }
    from(rootProject.file("../../fixtures/complex/scores")) {
        include("fur-elise.musicxml", "chopin-nocturne-op9-no2.musicxml", "satie-gymnopedie-1.musicxml")
        // fixtures/scores already has the project's own short Für Elise arrangement.
        rename("fur-elise.musicxml", "fur-elise-woo59.musicxml")
        into("scores")
    }
    into(generatedAssets)
}

// Debug builds only: the shared fixture performances the fake piano can play.
val generatedFakePianoAssets = layout.buildDirectory.dir("generated/fakepiano-assets")
val syncFakePianoAssets by tasks.registering(Sync::class) {
    from(rootProject.file("../../fixtures")) {
        include("practice/*.json")
        into("fakepiano")
    }
    into(generatedFakePianoAssets)
}

// Instrumented tests only: every shared complex score (R8); only the three PDMX pieces are bundled (AN17).
val generatedComplexAssets = layout.buildDirectory.dir("generated/complex-assets")
val syncComplexAssets by tasks.registering(Sync::class) {
    from(rootProject.file("../../fixtures/complex/scores")) {
        include("*.musicxml")
        into("complex")
    }
    into(generatedComplexAssets)
}

// Robolectric journeys write screenshots here (FakePianoRig.screenshotDir); declaring it as an
// output lets a build-cache hit restore them, so CI always has them to upload.
tasks.withType<Test>().matching { it.name == "testDebugUnitTest" }.configureEach {
    outputs.dir(layout.buildDirectory.dir("outputs/fake-piano-screenshots"))
}

// Verovio resource data as one zip (unpacked once on first launch). Only the fonts Verovio
// loads at start-up are kept: Bravura (glyph table), Leipzig (default) and the text fonts.
val zipVerovioData by tasks.registering(Zip::class) {
    dependsOn(fetchVerovio)
    from(verovioSrc.dir("data")) {
        include("**/*.xml", "**/*.svg", "**/*.css", "**/*.json")
        exclude("Gootville*/**", "Gootville*", "Leland*/**", "Leland*", "Petaluma*/**", "Petaluma*")
    }
    archiveFileName.set("verovio-data.zip")
    destinationDirectory.set(generatedVerovioAssets)
    isPreserveFileTimestamps = false
    isReproducibleFileOrder = true
}

// License texts and notices shipped inside the APK (assets/licenses/), as LGPL-3.0 section 4 and
// the other licenses require; the CI artifact carries the same folder next to the APK.
val generatedLicenseAssets = layout.buildDirectory.dir("generated/license-assets")
val licenseAssets by tasks.registering(Sync::class) {
    from(rootProject.file("licenses"))
    from(rootProject.file("THIRD_PARTY.md"))
    into(generatedLicenseAssets.map { it.dir("licenses") })
}

// AddressSanitizer build for hunting native memory errors (A1; android-sanitizer workflow): -Ppianocoach.asan=true.
// The debug APK becomes x86_64 only (the CI emulator), with the NDK's ASan runtime and the wrap.sh that preloads it,
// as https://developer.android.com/ndk/guides/asan describes. Never for a shipped build.
val asan =
    providers
        .gradleProperty("pianocoach.asan")
        .map { it.toBoolean() }
        .getOrElse(false)
val asanAbi = "x86_64"
val generatedAsanJniLibs = layout.buildDirectory.dir("generated/asan-jnilibs")
val generatedAsanResources = layout.buildDirectory.dir("generated/asan-resources")
val asanRuntime by tasks.registering(Sync::class) {
    val runtime = "toolchains/llvm/prebuilt/*/lib/clang/*/lib/linux/libclang_rt.asan-$asanAbi-android.so"
    // sdkComponents.ndkDirectory has no value yet when the task graph is built; the pinned NDK is in the SDK.
    from(androidComponents.sdkComponents.sdkDirectory.map { sdk -> fileTree(sdk.dir("ndk/${android.ndkVersion}")) { include(runtime) } })
    eachFile { path = "$asanAbi/$name" }
    includeEmptyDirs = false
    into(generatedAsanJniLibs)
    doLast {
        val lib = generatedAsanJniLibs.get().file("$asanAbi/libclang_rt.asan-$asanAbi-android.so")
        check(lib.asFile.exists()) { "The NDK has no ASan runtime for $asanAbi" }
    }
}
val asanWrapScript by tasks.registering(Sync::class) {
    from(file("src/asan/wrap.sh"))
    into(generatedAsanResources.map { it.dir("lib/$asanAbi") })
}

android {
    namespace = "io.github.lingshf.pianocoach"
    compileSdk = 35
    ndkVersion = "27.2.12479018"

    defaultConfig {
        applicationId = "io.github.lingshf.pianocoach"
        minSdk = 29
        targetSdk = 35
        versionCode = 1
        versionName = "0.1.0"
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
        ndk { abiFilters += if (asan) listOf(asanAbi) else listOf("arm64-v8a", "x86_64") }
        externalNativeBuild {
            cmake {
                arguments +=
                    listOf(
                        "-DANDROID_STL=c++_shared",
                        "-DVEROVIO_SRC=${verovioSrc.asFile.absolutePath.replace('\\', '/')}",
                        "-DPIANOCOACH_ASAN=${if (asan) "ON" else "OFF"}",
                    )
            }
        }
    }

    buildTypes {
        // The simulated piano (developer panel and benchmark): in debug and sideload builds, never in release.
        getByName("debug") { buildConfigField("boolean", "FAKE_PIANO", "true") }
        getByName("release") { buildConfigField("boolean", "FAKE_PIANO", "false") }
        // The build to install by sideloading: the debug build's key and fake-piano assets, but not
        // debuggable, so ART optimises the Kotlin and Compose code as for an installed app. A debuggable
        // build runs it several times slower; the performance benchmark measures this one.
        create("sideload") {
            initWith(getByName("debug"))
            buildConfigField("boolean", "FAKE_PIANO", "true")
            isDebuggable = false
            isJniDebuggable = false
            isProfileable = true
            matchingFallbacks += listOf("debug")
        }
    }

    // The performance benchmark runs against the sideload build (-Ppianocoach.testBuildType=sideload).
    testBuildType = providers.gradleProperty("pianocoach.testBuildType").getOrElse("debug")

    externalNativeBuild {
        cmake {
            path = file("src/main/cpp/CMakeLists.txt")
            version = "3.22.1"
        }
    }

    sourceSets["main"].assets.srcDirs(generatedAssets, generatedVerovioAssets, generatedLicenseAssets)
    sourceSets["debug"].assets.srcDirs(generatedFakePianoAssets)
    sourceSets["sideload"].assets.srcDirs(generatedFakePianoAssets)
    sourceSets["androidTest"].assets.srcDirs(generatedComplexAssets)
    // A1: the DOM reading of the MEI that parseMei replaced, so the device test compares the two on every piece.
    sourceSets["androidTest"].java.srcDir(rootProject.file("core/score/src/meiReference/kotlin"))
    if (asan) {
        sourceSets["debug"].jniLibs.srcDirs(generatedAsanJniLibs)
        sourceSets["debug"].resources.srcDirs(generatedAsanResources)
        // The main manifest keeps the libraries in the APK (extractNativeLibs="false"); wrap.sh needs them extracted.
        sourceSets["debug"].manifest.srcFile("src/asan/AndroidManifest.xml")
    }

    buildFeatures {
        compose = true
        prefab = true
        buildConfig = true
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    testOptions {
        unitTests.isIncludeAndroidResources = true
    }

    lint {
        // Android lint gate in CI (:app:lintDebug): errors fail the build; no baseline.
        abortOnError = true
        checkDependencies = false
        xmlReport = true
        htmlReport = true
    }

    packaging {
        // wrap.sh runs only with the libraries extracted on install.
        jniLibs { useLegacyPackaging = asan }
    }
}

androidComponents {
    // The ASan runtime and wrap.sh are packaged into the debug variant only; any other variant would get
    // sanitized libraries that cannot load, so with -Ppianocoach.asan=true it is not built (#426).
    beforeVariants { variant ->
        if (asan && variant.buildType != "debug") variant.enable = false
    }
}

kotlin { jvmToolchain(17) }

tasks.named("preBuild") {
    dependsOn(syncAssets, zipVerovioData, licenseAssets, syncFakePianoAssets, syncComplexAssets)
    if (asan) dependsOn(asanRuntime, asanWrapScript)
}
tasks.configureEach {
    if (name.startsWith("configureCMake") || name.startsWith("buildCMake")) dependsOn(fetchVerovio)
}

dependencies {
    implementation(project(":core:score"))
    implementation(project(":core:input"))
    implementation(project(":core:practice"))
    implementation(libs.kotlinx.serialization.json)
    implementation(libs.kotlinx.coroutines.android)
    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.lifecycle.viewmodel.compose)
    implementation(libs.androidx.lifecycle.runtime.compose)
    implementation(platform(libs.compose.bom))
    implementation(libs.compose.ui)
    implementation(libs.compose.ui.tooling.preview)
    implementation(libs.compose.material3)
    implementation(libs.oboe)
    implementation(libs.androidsvg)

    testImplementation(libs.junit)
    testImplementation(libs.kotlinx.coroutines.test)
    testImplementation(libs.robolectric)
    testImplementation(libs.androidx.test.junit)
    testImplementation(platform(libs.compose.bom))
    testImplementation(libs.compose.ui.test.junit4)
    debugImplementation(libs.compose.ui.test.manifest)

    // AN13: instrumented journeys on an emulator (connectedDebugAndroidTest).
    androidTestImplementation(libs.androidx.test.runner)
    androidTestImplementation(libs.androidx.test.junit)
    androidTestImplementation(platform(libs.compose.bom))
    androidTestImplementation(libs.compose.ui.test.junit4)
}
