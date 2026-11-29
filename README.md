# <img src="logo/icon.svg" width="32" alt=""> ADB Remote

A small Windows app that controls an Android phone over Wi-Fi with buttons instead of ADB commands.

<p align="center">
  <img src="docs/screenshot.png" width="720" alt="ADB Remote's connect screen and control screen">
</p>

## Features

- Finds phones with Wireless debugging on, then pairs and connects
- Navigation, volume, media, swipe, power and typing controls
- Developer mode on/off without restarting the phone
- Screenshot, APK install, open web link, reboot and more
- Single `.exe`, no installer

## Requirements

- Windows 10 or 11
- Android 11 or newer, on the same network as the PC

## Build

Install [Android SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools) in `%LOCALAPPDATA%\Android\Sdk\platform-tools`, then run:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This creates `ADB Remote.exe` using the C# compiler included with Windows. A copy of adb is packed inside, for PCs that don't have it. Google's SDK license limits redistributing it, so don't share your built `.exe`.

## Use

1. On the phone, open **Developer options > Wireless debugging**. To unlock Developer options, tap **Build number** 7 times in **About phone**.
2. Open the app. The first time, click **Pair a new phone** and enter the code from **Pair device with pairing code**.
3. Select the phone and click **Connect**.

If the phone isn't listed, enter its IP:port in the app.

## Notes

- Some phones need **USB debugging (Security settings)** turned on before taps, typing or the developer mode switch work.
- Text input supports plain English characters only.
- Screenshots are saved to `Pictures\ADB Remote`.

## License

[MIT](LICENSE). It covers this project's code, not Google's adb.
