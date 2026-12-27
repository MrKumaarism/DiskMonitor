# DiskMonitor 💽

A small Windows bar that shows how full your drives are. Free.

![Platform](https://img.shields.io/badge/Platform-Windows-blue)
![Framework](https://img.shields.io/badge/.NET_Framework-4.8-purple)
![Release](https://img.shields.io/badge/Version-1.0.8_release_candidate-orange)

> **Release candidate.** 1.0.8 is still waiting for final acceptance: start after a real Windows sign-in, and real Shutdown, Sleep and Hibernate. Save your work before you use the power timer. All changes are in the [changelog](Release_Docs/CHANGELOG.txt).

## Features

- A slim bar at the top centre of the screen shows the used space of your fixed drives. USB sticks and network drives are not shown.
- Clicks go through the bar to the window underneath, so browser tabs below it still work. The bar also fades while the pointer is over it. You can switch off both in the menu under "Bar".
- Rest the pointer on the bar for a moment and a small tab appears at its edge. While it is there, the bar and the tab belong to DiskMonitor: click either for details, drag to move the bar, right-click for the menu. Move the pointer away and clicks go through again. The icon beside the clock does the same at any time: click it for details, right-click it for the menu.
- "Button Appears After" in the menu sets the delay. Choose a longer one if you often rest the pointer on a browser tab before you click it. "Also Open with a Double-Click" is off at first, because closing several browser tabs quickly also looks like a double-click.
- The bar hides while a full-screen video, game or presentation is in front of it, and comes back afterwards. The power timer keeps running.
- Dark and light themes follow Windows. You can also choose one under "Theme". High contrast is supported.
- The bar remembers where you put it. If that monitor is gone, it goes back to the top centre. "Reset Position" does the same.
- The bar shows up to four drives and "+3" for three more. Drives that are at least 90% full are always among the four, so a full one is not hidden. The details card lists all drives. With more than four, scroll the list with the wheel, the touchpad, Page Up and Page Down, or the line at its right edge. Below the list you see which drives are almost full.
- Blue and lavender only tell the drives apart. Amber means at least 80% used, red at least 90%.
- The details card closes after 8 seconds or when you press Esc. It stays open while you use it. Tab, the arrow keys and Enter work in the card. The sliders at its top open the same menu as a right-click. If you want a shortcut to open it, switch on Ctrl+Alt+D in the menu under "Bar".
- The power timer shuts down, sleeps or hibernates the PC after 15, 30, 45, 60 or your own number of minutes. The bar shows the countdown beside the drives.
- A 30-second warning with "Cancel" and "Proceed now" always comes first. If you could not see it, because the PC was locked, asleep or taken over by a full-screen game, nothing happens and DiskMonitor tells you.
- "Start with Windows" works for the portable and the installed version. It uses one normal startup entry, which you can also switch off in Task Manager. If you move or rename the portable file, start it once and the entry follows.

The program is about 170 KB and has no third-party libraries.

## Download and installation

| Package | Size | What it does |
|---|---|---|
| Portable: [DiskMonitor.exe](https://github.com/MrKumaarism/DiskMonitor/raw/main/Portable/DiskMonitor.exe) or [ZIP](https://github.com/MrKumaarism/DiskMonitor/raw/main/Portable/DiskMonitor-Portable-v1.0.8.zip) | about 170 KB | Runs from any folder without installation. |
| Installer: [DiskMonitor-Setup-v1.0.8.exe](https://github.com/MrKumaarism/DiskMonitor/raw/main/Installer/DiskMonitor-Setup-v1.0.8.exe) | about 2.1 MB | Installs for your user account, without administrator rights. Adds a Start menu entry and an uninstaller. |

You need Windows 10 or 11 with .NET Framework 4.8, which current versions already include. DiskMonitor has only been tested on Windows 11 so far.

The files are not digitally signed yet, so Windows may show a SmartScreen warning. To check a download, compare the result of this command with [SHA256SUMS.txt](SHA256SUMS.txt):

```powershell
Get-FileHash .\DiskMonitor-Setup-v1.0.8.exe
```

More: [installation, update and removal](Release_Docs/INSTALL.txt) · [privacy](Release_Docs/PRIVACY.txt) · [support](Release_Docs/SUPPORT.txt)

## Building from source

You need the .NET SDK and, for the installer, Inno Setup 6.

```powershell
.\Build.bat            # DiskMonitor.exe, the portable ZIP and the installer, in bin
.\Build.bat preview    # a separate test app that never performs a real power action
dotnet run --project tests        # timer, startup, position and window tests
.\tests\run_setup_tests.ps1        # installs, updates and removes a copy with test names
```

The version number is set in `DiskMonitor.csproj` only.

## 📄 License
DgLogiQ © 2026. All rights reserved.
