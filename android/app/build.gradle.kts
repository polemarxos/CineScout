plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}

val appVersion = "1.14.3"
val appVersionCode = 11403

android {
    namespace = "com.polemarxos.cinescout"
    compileSdk = 36
    defaultConfig {
        applicationId = "com.polemarxos.cinescout"
        minSdk = 26
        targetSdk = 36
        versionCode = appVersionCode
        versionName = appVersion
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
        // 64 and 32 bit phones and TV boxes. Emulators would only make the APK bigger.
        // With -Pabi=armeabi-v7a the small one for 32 bit devices is made.
        ndk { abiFilters += (findProperty("abi") as String?)?.let { listOf(it) } ?: listOf("arm64-v8a", "armeabi-v7a") }
    }
    // The signing key is never in the repository. Without these variables the release APK stays unsigned.
    val ks = System.getenv("CINESCOUT_KEYSTORE")
    signingConfigs {
        if (!ks.isNullOrEmpty()) create("release") {
            storeFile = file(ks)
            storePassword = System.getenv("CINESCOUT_KEYSTORE_PASSWORD")
            keyAlias = "cinescout"
            keyPassword = System.getenv("CINESCOUT_KEYSTORE_PASSWORD")
        }
    }
    buildTypes {
        // The emulator of the automatic check is x86_64.
        debug { ndk { abiFilters += "x86_64"; abiFilters += "x86" } }
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            signingConfig = signingConfigs.findByName("release")
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }
    packaging { jniLibs { useLegacyPackaging = true; keepDebugSymbols += "**/libcinescoutnet.so" } }
    buildFeatures { compose = true }
    androidResources { generateLocaleConfig = true }
    testOptions {
        unitTests.isIncludeAndroidResources = true
        unitTests.all {
            it.systemProperty("engine", rootProject.projectDir.resolve("../net/build/cinescout-net").absolutePath)
            it.systemProperty("syncPeer", System.getenv("CINESCOUT_SYNC_PEER") ?: "")
            it.systemProperty("shots", System.getenv("CINESCOUT_SHOTS") ?: "")
            it.systemProperty("fixtures", rootProject.projectDir.resolve("../windows/tests/data").absolutePath)
        }
    }
}

dependencies {
    implementation(platform("androidx.compose:compose-bom:2025.06.00"))
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.material:material-icons-extended")
    implementation("androidx.activity:activity-compose:1.10.1")
    implementation("androidx.core:core-ktx:1.16.0")
    implementation("androidx.lifecycle:lifecycle-viewmodel-compose:2.9.1")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.10.2")
    implementation("androidx.work:work-runtime-ktx:2.10.1")
    implementation("io.coil-kt:coil-compose:2.7.0")
    implementation("org.videolan.android:libvlc-all:3.7.8")
    implementation("com.journeyapps:zxing-android-embedded:4.3.0")
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.robolectric:robolectric:4.15.1")
    testImplementation("androidx.test.ext:junit:1.2.1")
    testImplementation(platform("androidx.compose:compose-bom:2025.06.00"))
    testImplementation("androidx.compose.ui:ui-test-junit4")
    androidTestImplementation("androidx.test.ext:junit:1.2.1")
    androidTestImplementation("androidx.test:runner:1.6.2")
    androidTestImplementation("androidx.test:core:1.6.1")
    debugImplementation("androidx.compose.ui:ui-test-manifest")
}
