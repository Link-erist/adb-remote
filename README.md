# <img src="logo/icon.svg" width="32" alt=""> ADB Remote

Android and Windows apps for controlling Developer options. The Android app provides a single on/off switch on the phone. The Windows app also provides remote phone controls over Wi-Fi.

## Android · Developer Options Switch

<p align="center">
  <img src="docs/mobile-on.png" width="250" alt="Developer Options Switch on Android with Developer options turned on">
  <img src="docs/mobile-off.png" width="250" alt="Developer Options Switch on Android with Developer options turned off">
</p>

### Features

- One switch to turn the Developer options master setting on and off
- Changes apply immediately without restarting the phone
- One-time pairing on the same phone using Android's Wireless debugging dialog
- Standalone APK with no Shizuku, LADB, root, or second device required
- After setup, the switch works with Wireless debugging off

### Requirements and setup

Android 11 or newer, Wi-Fi for initial pairing, and split-screen support to keep the app and Android's pairing dialog open together.

1. Install and open Developer Options Switch. Enable **Developer options > Wireless debugging** in Android Settings.
2. Enter the port from the main Wireless debugging page in the app's **Wireless debugging port** field.
3. Open the app and Settings in split screen. In Settings, tap **Pair device with pairing code**.
4. Enter the dialog's port and six-digit code in the app, then tap **Pair and grant permission** while the dialog stays open.
5. Once the switch appears, use it to turn Developer options on or off. You can turn Wireless debugging off after setup.

Setup grants the app `WRITE_SECURE_SETTINGS` once. Some manufacturers require **USB debugging (Security settings)** to grant this permission. Managed devices may restrict Developer options.

Verified on an Android 16 NX789J phone with same-phone pairing and an On → Off → On cycle during the same boot. Pairing and toggling with Wireless debugging off were also verified on an Android 17 emulator.

### Build the APK

Use JDK 17, Gradle 9.8.1, and Android SDK 36. From the `android` directory, run:

```sh
gradle :app:testDebugUnitTest :app:assembleDebug
```

The signed debug APK is created at `android/app/build/outputs/apk/debug/app-debug.apk`. See the [Android setup and build guide](android/README.md) for details.

## Windows · ADB Remote

A small Windows app that controls an Android phone over Wi-Fi with buttons instead of ADB commands.

<p align="center">
  <img src="docs/screenshot.png" width="720" alt="ADB Remote's connect screen and control screen">
</p>

### Features

- Finds phones with Wireless debugging on, then pairs and connects
- Navigation, volume, media, swipe, power and typing controls
- Developer mode on/off without restarting the phone
- Screenshot, APK install, open web link, reboot and more
- Single `.exe`, no installer

### Requirements

- Windows 10 or 11
- Android 11 or newer, on the same network as the PC

### Build

Install [Android SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools) in `%LOCALAPPDATA%\Android\Sdk\platform-tools`, then run:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This creates `ADB Remote.exe` using the C# compiler included with Windows. A copy of adb is packed inside, for PCs that don't have it. Google's SDK license limits redistributing it, so don't share your built `.exe`.

### Use

1. On the phone, open **Developer options > Wireless debugging**. To unlock Developer options, tap **Build number** 7 times in **About phone**.
2. Open the app. The first time, click **Pair a new phone** and enter the code from **Pair device with pairing code**.
3. Select the phone and click **Connect**.

If the phone isn't listed, enter its IP:port in the app.

### Notes

- Some phones need **USB debugging (Security settings)** turned on before taps, typing or the developer mode switch work.
- Text input supports plain English characters only.
- Screenshots are saved to `Pictures\ADB Remote`.

## License

[MIT](LICENSE) covers this project's code. The Android app uses LibADB Android, Conscrypt, and Bouncy Castle under their respective licenses. Google's adb has its own license.
