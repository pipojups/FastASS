# FastASS (Fast Air Speed Send)

**English** · [Русский](README.ru.md)

Send text, photos and files between a Windows PC and an Android phone over your local network.
No cloud, no accounts, no confirmations: you press Send and it is already on the other device.

<p>
  <img src="docs/images/windows-en.png" alt="FastASS on Windows" height="480">
  <img src="docs/images/android-en.png" alt="FastASS on Android" height="480">
</p>

- **Windows 10/11.** Lives in the hidden tray icons. Open it with a click or Ctrl+Alt+F.
- **Android 13–17.** The app itself, the Share menu, the selected-text menu and a “Clipboard to PC” quick settings tile.
- **English and Russian.** Follows the system language, can be changed in the settings.

## Themes

Liquid Glass, Black, White, Transparent or your own photo, with five button colors.

<img src="docs/images/themes.png" alt="Settings and the Black, White and My photo themes">

## Install

Download the files from the [latest release](https://github.com/pipojups/FastASS/releases/latest).

1. On the PC run `FastASS-Setup.exe`. Windows asks for administrator permission: it is only needed for the firewall rule.
2. On the phone install `FastASS.apk`.
3. Connect both to the same network. On the PC press “Link a phone”, on the phone tap “Link to PC” and scan the code. You do this once.

Windows and Android may warn about an unknown source: the app has no paid certificate and is not distributed through a store.

## How it works

- Received items stay in a cache of 5; the sixth pushes out the oldest. Save, copy or delete each one.
- Saved items go to `Downloads/FastASS`. Choose another folder in the settings; the folder button next to the gear opens it.
- History keeps the last 10 entries, in memory only.
- Everything goes over HTTPS directly between your devices. Certificates are pinned when you link them, other devices are refused. Details (in Russian): [docs/PROTOCOL.md](docs/PROTOCOL.md).

## If something does not work

- **“is offline”.** Check that both are on the same Wi-Fi. Guest networks often hide devices from each other.
- **The phone cannot see the PC.** Android 17 needs the “Nearby devices” permission. On the PC the firewall must allow FastASS.
- **The phone stops receiving when the screen is off.** Allow receiving in the background in the FastASS settings.

## Build

You need Windows. The tools are downloaded to `.tools` and are not installed into the system.

```powershell
powershell -ExecutionPolicy Bypass -File scripts\setup-tools.ps1
powershell -ExecutionPolicy Bypass -File scripts\build-windows.ps1
powershell -ExecutionPolicy Bypass -File scripts\build-android.ps1
```

Running the first script means you accept the Android SDK license. With `-Emulators` it also downloads test emulators. Results appear in `dist`.

The first APK build creates a signing key in `keys`. Back it up and never publish it: without it you cannot release updates that install over the old version.

## License

[GPL-3.0](LICENSE) with an additional attribution term, see [NOTICE.md](NOTICE.md).
You may use, change and share the code. Changed versions that you share must stay open source under the same license and credit FastASS by pipojups.