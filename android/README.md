# Developer Options Switch

A standalone Android 11+ app with one switch for the Developer options master setting. It uses Android's Wireless debugging pairing on the same phone to grant `WRITE_SECURE_SETTINGS` once. After setup, the switch works with Wireless debugging off and applies immediately.

## Set up on the phone

1. Install the APK and open Developer Options Switch. In Android Settings, enable **Developer options** if needed by tapping **Build number** seven times, then turn on **Wireless debugging** while connected to Wi-Fi.
2. Read the port after the colon on the main Wireless debugging page. Android labels the row **IP address & port** or **Device addresses & Port**, depending on the version. Enter the number as the **Wireless debugging port** in the app.
3. Keep the app and Settings visible in split screen. In Wireless debugging, tap **Pair device with pairing code**. Enter the port from the pairing dialog and its six-digit code in the app, then tap **Pair and grant permission** while the dialog is still open.
4. Once the switch appears, return to full screen. You can turn Wireless debugging off. The pairing key was held in memory for setup and is discarded when the connection closes.

If a code expires, open a fresh pairing dialog and use its new port and code. Some Android builds, including some Xiaomi builds, require the separate **USB debugging (Security settings)** switch for granting the permission. Managed Android devices can restrict changes to Developer options.

## Build from source

Use JDK 17, Gradle 9.8.1 and Android SDK 36. Open this directory in Android Studio or run:

```sh
gradle :app:testDebugUnitTest :app:assembleDebug
```

The signed debug APK is at `app/build/outputs/apk/debug/app-debug.apk`. The setup uses [LibADB Android](https://github.com/MuntashirAkon/libadb-android), Conscrypt and Bouncy Castle. The embedded ADB client connects to `127.0.0.1` using the two ports you enter. The app sends one fixed permission grant command for its own package.
