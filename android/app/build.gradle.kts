import java.util.Properties

plugins {
    id("com.android.application")
}

// Ключ подписи лежит вне git: keys/keystore.properties
val keys = Properties().apply {
    val f = rootProject.file("../keys/keystore.properties")
    if (f.exists()) f.inputStream().use { load(it) }
}

android {
    namespace = "app.fastass"
    compileSdk = 37

    defaultConfig {
        applicationId = "app.fastass"
        minSdk = 33 // Android 13
        targetSdk = 37 // Android 17
        versionCode = 1
        versionName = "0.1.0"
    }
    signingConfigs {
        if (keys.isNotEmpty()) create("release") {
            storeFile = rootProject.file("../keys/fastass.jks")
            storePassword = keys.getProperty("password")
            keyAlias = "fastass"
            keyPassword = keys.getProperty("password")
        }
    }
    buildTypes {
        debug { buildConfigField("boolean", "QR_EXTRA", "true") }
        release {
            buildConfigField("boolean", "QR_EXTRA", "false")
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"))
            signingConfig = signingConfigs.findByName("release")
        }
        // Тот же сжатый код, что в release, но код сопряжения можно передать через adb. Только для проверки.
        create("check") {
            initWith(getByName("release"))
            matchingFallbacks += "release"
            buildConfigField("boolean", "QR_EXTRA", "true")
        }
    }
    androidResources { localeFilters += listOf("en", "ru") } // лишние переводы библиотек не нужны
    buildFeatures { buildConfig = true }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

dependencies {
    implementation("com.journeyapps:zxing-android-embedded:4.3.0") // сканер QR, работает без сервисов Google
    implementation("androidx.core:core:1.13.1") // нужна сканеру, но сам он её не подключает
}
