# Auto RAM Optimizer for Windows

Auto RAM Optimizer is a per-user Windows desktop app. It has a RAM-themed app and notification-area icon, a manual cleanup button, and a configurable cleanup interval.

## Install

1. Open `AutoRamOptimizer.exe`. If it is not present, double-click `run.bat`; it will build the app if possible and then launch it.
2. In the app window, leave **Start in background when I sign in** checked if you want automatic startup.
3. Click **Install to this PC**. The app copies itself to:

   `%LOCALAPPDATA%\Programs\AutoRamOptimizer`

   It also creates a Start menu shortcut. Installation is for the current Windows user and does not require administrator access.
4. The app is registered in Windows Installed apps and remains in the notification area (system tray). If the icon is hidden, use the notification area's **Show hidden icons** arrow.

## Use

- **Open settings:** double-click the tray icon, or right-click it and select **Open Auto RAM Optimizer**.
- **About:** select **About** in the tray menu or click **About** in the settings window to see the app version and author.
- **Automatic cleanup:** the app checks memory pressure every 15 seconds and only starts a cleanup pass when RAM usage reaches the selected threshold. The default threshold is 85%. To avoid repeatedly trimming processes, it waits at least the selected cleanup interval (30 minutes by default) between passes.
- **Set cleanup options:** choose an interval from 5 to 1440 minutes and a threshold from 70% to 95%, then click **Save settings**. The tray icon offers quick interval and threshold choices too.
- **Clean immediately:** click **Clean RAM now** in the window or choose **Clean RAM now** from the tray menu. `run.bat clean` also performs a one-time cleanup.
- **Start with Windows:** check or uncheck **Start in background when I sign in** in settings, or toggle **Start with Windows** in the tray menu. When enabled, the app starts in the notification area after you sign in.
- **Keep it running:** closing the settings window hides it in the tray. Choose **Exit** from the tray menu to stop the app.
- **Dark mode:** the settings window follows the Windows app theme setting and updates when you change it. The theme is read from Windows **Settings > Personalization > Colors > Choose your mode** (or the Apps mode option on Windows versions that show it).
- **Cleanup report:** the app reports successful trims, small processes skipped, access-denied processes, processes that exited during scanning, other errors, and the change in system-available RAM during the cleanup pass. The RAM change is informational and is not necessarily caused by the cleanup.

## Uninstall from Windows Settings

1. Open **Windows Settings > Apps > Installed apps** (on some Windows versions: **Apps & features**).
2. Find **Auto RAM Optimizer**, select its menu, and choose **Uninstall**.
3. Confirm the prompt. If the tray app is still running, exit it from the notification area and click **Retry**.

The uninstaller removes the app, its Start menu shortcut, Windows startup entry, and saved preferences for the current Windows user. No registry commands or administrator access are needed.

## Build from source

Run `Build.ps1` on Windows with the .NET Framework 4.x C# compiler available. It builds `AutoRamOptimizer.exe` and embeds `AutoRamOptimizer.ico` as the executable's icon. Keep `Uninstall.ps1` beside the executable when installing so the installer can register Windows' **Installed apps** entry. `run.bat` builds the executable automatically if it is missing.

## Important notes

- The app checks processes visible to Windows and trims eligible processes with working sets of at least 32 MiB. It uses only the process permissions needed for working-set trimming. Protected, elevated, and other users' processes may still deny access; the report separates these from other failures. It does not install a system service or request administrator access.
- Working-set trimming is not the same as freeing memory permanently. Windows manages memory automatically; aggressive trimming may make apps reload data and temporarily reduce performance. This app deliberately avoids forcibly purging system caches or modifying system processes.
