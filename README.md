# Battery Level Notification for Windows

**Platform: Windows 10 and 11 laptops only.** It does not run on macOS or Linux.

A small Windows tray app that alerts you when your laptop battery is low, or charged enough to unplug. Alerts open full screen with a sound you choose, so they are hard to miss.

![Full-screen low battery alert](docs/alert-low.png)

## Features

- **Battery percentage in the tray**, coloured by level
- **Low battery alert** when running on battery (default: 20% or below)
- **Charged alert** when plugged in (default: 80% or above)
- **Full-screen alert**, or a small corner popup if you prefer
- **Separate sounds** for low and charged: built-in tones, Windows sounds or your own `.wav` file
- **Volume slider** that affects only this app
- **Repeat reminders** every few minutes until you act
- **Pause alerts for 1 hour**, for meetings and presentations
- **Optional start with Windows**
- Single `.exe` with no installer. The app makes no network connections.

## Requirements

- Windows 10 or 11
- .NET Framework 4 or later (included in Windows 10 and 11)

## Install

1. Download [`BatteryLevelNotification.zip`](dist/BatteryLevelNotification.zip) and extract it to a permanent folder.
2. Open `BatteryLevelNotification.exe`. The app is not code-signed, so Windows may show an "unknown publisher" warning. To continue, choose **More info → Run anyway**, or [build it yourself](#build-from-source).
3. Adjust the settings, click **Test alert**, then click **Save**.

The tray icon may be hidden under the **^** arrow next to the clock. Drag it out to keep it visible.

## Use

| Action | How |
|---|---|
| Open settings | Double-click the tray icon, or open the `.exe` again |
| Dismiss a full-screen alert | Click anywhere, or press Esc |
| Pause, test or exit | Right-click the tray icon |

A full-screen alert also closes by itself, within about 10 seconds, once you plug in (low) or unplug (charged) the charger.

## Settings

![Settings window](docs/settings.png)

| Setting | Default | Notes |
|---|---|---|
| Low battery alert | 20% | Only while on battery |
| Charged alert | 80% | Only while plugged in |
| Repeat every | 5 min | 0 = alert once |
| Show alerts full screen | On | Off = corner popup that closes after 20 seconds |
| Low battery sound | Alarm | PCM `.wav` files only; MP3 is not supported |
| Charged sound | Chime | Same as above |
| Volume | 70% | Windows' own volume still applies |
| Start with Windows | On | Takes effect when you click **Save** |

Settings are stored in `%APPDATA%\BatteryLevelNotification\settings.ini`.

The screenshots were taken under Mono on Linux, so buttons and fonts look slightly different on Windows.

## Build from source

No Visual Studio needed. Run [`source/build.bat`](source/build.bat), which uses the C# compiler included in 64-bit Windows and creates `BatteryLevelNotification.exe` in the `source` folder.

To try the alerts without draining your battery, exit the running app and start it with a simulated reading:

```bat
BatteryLevelNotification.exe --demo=15,battery
BatteryLevelNotification.exe --demo=85,plugged
```

## Uninstall

1. In settings, untick **Start automatically with Windows** and click **Save**.
2. Right-click the tray icon and choose **Exit**.
3. Delete the app folder and `%APPDATA%\BatteryLevelNotification`.

## Project structure

```
dist/      Ready-to-run download
docs/      Screenshots
source/    C# source, icon and build script
```

## License

[MIT](LICENSE)
