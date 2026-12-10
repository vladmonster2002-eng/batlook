# BatLook

**English** · [Русский](README.ru.md)

A tiny Windows 11 app that shows the battery level of your wireless mice, headsets and keyboards right on the taskbar — next to the tray "^" arrow.

Supported: **Attack Shark X11** (tested), **HyperX Cloud III S Wireless** (tested), **Logitech** devices (HID++ 2.0: Unifying, Bolt, Lightspeed receivers and cable), wireless **Razer** mice and keyboards (model list in `src/Vendors.cs`), any **Bluetooth** device that reports its battery to Windows, and your own devices via the setup wizard.

The interface is available in English, Ukrainian and Russian (Settings → "Interface language"; "Auto" follows the Windows language).

## The window

Click the taskbar indicator → **"Open BatLook"**: a dark interface with warm orange neon.

- **Devices** — tiles with level, bar and status; "⋯" or right-click for device settings (name, icon, show on taskbar, order, calibration, "Is the level right?", **Delete device** — removes it from BatLook completely; Settings → "Restore all" brings deleted devices back); double-click opens the history.
- **Battery history** — chart per device and period, average drain, estimated time left.
- **Notifications**, **Settings**, **For developers**, **About**.

The indicator menu, the wizard and the message viewer use the same style.

## Features

- minimal device icons filled to the battery level, with the percentage next to them
- ≤ 20% turns red, charging is green with a bolt
- adapts to the light/dark Windows taskbar
- hides instantly in fullscreen games and videos
- after closing Start with the mouse, gives focus back to the previous window so the taskbar doesn't cover the indicator
- drag the indicator left/right with the mouse — the position is remembered
- popup notifications: low, critically low, fully charged, connected/disconnected (held back during fullscreen apps)
- battery history and drain statistics
- calibration of devices whose raw scale isn't exactly 0–100%

## Install

1. Download **BatLook.zip** from the [latest release](https://github.com/vladmonster2002-eng/batlook/releases/latest).
2. Unpack it to any folder (e.g. `D:\BatLook`) and run `BatLook.exe`.

The exe isn't code-signed, so Windows SmartScreen may say "Windows protected your PC" on the first start: click **More info → Run anyway**. After that, updates install from inside the app.

## Build from source

Nothing to install — BatLook is compiled by the C# compiler that ships with Windows (.NET Framework 4).

1. Download the repository to any folder (e.g. `D:\BatLook`).
2. Run `build.bat` — it builds `BatLook.exe` and starts it.

On first start BatLook enables autostart with Windows (can be turned off in Settings).

## Updates

BatLook checks GitHub for a new version on start and every 3 hours (or manually in Settings / the indicator menu).
When a newer version exists, the update button downloads the sources of the `main` branch, compiles them with the built-in Windows compiler, swaps the exe and restarts. If the build fails, the old version keeps running and shows the error.

## Uninstall

Settings → "Uninstall BatLook" or `uninstall.bat`. Removes the autostart entry, the settings in `%APPDATA%\BatLook` and **the whole program folder**.

## How devices are read

### Device profiles

For generic dongles the app doesn't know models — it knows protocol types and takes the model details from a profile.
Profiles come from `devices.ini` (shipped with updates) and `%APPDATA%\BatLook\profiles.ini` (your own; the same `[id]` overrides). All fields are described at the top of `devices.ini`. Protocol types:

- `push` — the dongle sends battery reports by itself (Attack Shark X11);
- `request` — BatLook periodically sends **only a battery read query** and parses the answer. Profiles only contain safe read queries; commands that change settings are never stored there.

Known profiles: Attack Shark X11 (tested), HyperX Cloud III S Wireless (tested; protocol from [cloud3s-web-control](https://github.com/Tomlacko/cloud3s-web-control)), HyperX Cloud II Wireless, HyperX Cloud Alpha 2 Wireless, SteelSeries Arctis Nova 7 / 7X / Gen 2 — the last ones are based on public protocol descriptions (HeadsetControl) and haven't been tested on real devices yet. If you own one, please tell us in Issues whether it works.

### Logitech and Razer

Built-in drivers — no profile needed, devices are found automatically.

- **Logitech (HID++ 2.0)** — Unifying / Bolt / Lightspeed receivers (up to 6 devices per receiver) and devices on a cable. BatLook asks the device for the index of its battery feature (`0x1004` Unified Battery, `0x1000` Battery Status or `0x1001` Battery Voltage) and reads the level every 30 seconds, plus the name and type (`0x0005`). Answers meant for vendor software (G HUB, Options+) are filtered out by software id.
- **Razer** — 90-byte feature report: class `07` command `80` = level (0–255), `84` = charging. Polled once a minute, and only for models known to have a battery (list based on OpenRazer's device descriptions) — other Razer devices (lighting, cases, controllers) are never touched.

Both send **read commands only**. Protocol facts come from the public descriptions in Solaar and OpenRazer; no code from those projects is used. Not yet tested on real devices — if you have Logitech or Razer gear, please report in Issues. To turn them off: `vendor_drivers = 0` in `settings.ini`.

### Budget gaming mice: Xenta and CompX platforms

Many inexpensive wireless mice of different brands are built on the same two platforms, so one driver covers dozens of models:

- **Xenta / Beken BK3633** (`1D57:*`) — Attack Shark X11 and other models on this platform. The dongle reports the battery by itself (`03 <model> 40 <state> <percent>`), BatLook only listens. Facts: [attack-shark-x11-driver](https://github.com/HarukaYamamoto0/attack-shark-x11-driver) docs.
- **CompX** (`3554:*`, `373B:*`) — ATK / VXE (R1 series and others), Kysona, Pulsar and many more. Every 30 s BatLook sends two read-only "get" commands — `03` (is the mouse reachable) and `04` (battery %, charging) — the same ones the Linux kernel drivers `hid-kysona` and `hid-pulsar` use.

Not every model has been tested — please use "Report how it works…" on the device tile.

### More budget mice and keyboards (from HaloBattery, MIT)

- **Xenta / BK3633 receivers** (`1D57`): besides the X11 — Attack Shark X3 Max, R1 / X6 (the level comes in tens, shown as "~"), Inphic In9 Pro, Delux M900 Pro. While charging these keep the level from before the cable, as their vendor apps do.
- **DriverCore receivers** (`373E`): Attack Shark R5 Ultra, Arbiter Studio Akitsu — one read-only feature request.
- **Attack Shark X66** keyboard (`0C45:FEFE`) — one read-only request on its receiver.
- **CompX**: known names for Attack Shark R11 Ultra, IO Aurora, LAMZU Thorn, Kysona M600, ATK VXE R1 SE+.

### How readings are handled

- An impossible value (above 100%, a voltage that can't be a battery) is never shown — no icon is better than a wrong 0%.
- Logitech devices are read every 10 minutes (retry after 30 s when asleep) and also announce battery changes by themselves; frequent requests would keep a mouse from sleeping.
- When you come back to the computer after 2+ idle minutes, all devices are asked right away (a sleeping mouse wakes up when moved).
- "~" before the level: the device reports only rough steps (10% or more). "No fresh data since …" on a tile: no fresh reading for much longer than usual.
- "Lasts about": the drain rate per **hour of use** since the last charge (a least-squares line, from 30 minutes of use and a 3-point drop).

### Bluetooth

Picked up automatically: the level comes from the same source as Windows "Settings → Bluetooth" (device property `{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2`, connection `{83DA6326-97A6-4088-9453-A1923F573B29} 15`). Polled every 30 seconds; the icon is guessed from the name.

### Cable and dongle at the same time

BatLook listens to **all** matching channels of a device at once: the dongle and the device itself on its USB cable (often a separate USB device with its own PID). For `push` profiles with `usage_page`, `input_len` and a `match` signature (≥ 2 bytes), BatLook can recognise the device under a new PID of the same vendor: such a channel is only listened to, and once a report with the same signature arrives the PID is remembered (`dev.<id>.pids` in `settings.ini`). Nothing is sent.

### Jumps when the charger is connected

Many inexpensive devices (including the Attack Shark X11) compute the level from battery voltage: on the charger the voltage is higher, so the level jumps up (e.g. 76 → 93) and sags again after unplugging. While charging, BatLook shows the level rising no faster than `max_charge_rate` (1.5%/min by default) from the level before the charger was connected; after unplugging it waits 3 seconds and double-checks sudden jumps up.

### Stuck at 100%

Some mice (e.g. Attack Shark X11) keep reporting 100% for days after a full charge — even in their vendor app. When a device has reported 100% without charging for 8 hours of use, BatLook shows an estimate instead, marked "≈": 100% minus the device's usual drain rate (learned from its history) × hours of use. Real values replace the estimate as soon as the device reports anything else or starts charging. Settings → "Estimate a stuck level" turns it off.

### Calibration

A full charge shows which raw value really means 100%: the device reports "full" (`full_values` in the profile), or the value rose during charging and then stayed flat for 30 minutes.

- Wizard profiles (`calibrate = auto`) calibrate **themselves** at the first full charge.
- Any device can be calibrated manually: device tile → **"Fully charged now (calibrate)"** (and "Reset calibration").

## Anonymous reports (opt-in)

On the first start BatLook asks whether to help improve device support (Settings → "Help improve device support" changes it later). When allowed, BatLook sends to its receiver (`worker/`, a Cloudflare Worker that stores reports in a private repository):

- **once a week** — the list of plugged-in HID devices (USB ids, product names, channel layout; microphones, lighting and similar devices are left out) and which profile or driver BatLook used;
- **when the self-check notices a problem** — e.g. the level rises but no charging is seen, the level drops while charging, jumps by tens of percent or doesn't change for two days — a diagnostic report with the device's profile and its last raw messages (at most once per device and problem per week). The tile shows an amber "!" and "What's wrong with the device?" in its menu;
- **your answer** to "Is the level right?" in the tile menu.

Never sent: user or computer name, files, names you gave your devices; the receiver doesn't store IP addresses.

BatLook also refreshes `devices.ini` from GitHub once a day, so new and fixed profiles arrive without an app update (they apply at the next start).

## Setup wizard ("Find a new device")

1. Pick the dongle in the list, enter a name and type.
2. Go through 4 recording steps: quiet 15 s → on charger → unplugged → power off/on.
3. Enter the percentage shown by the vendor's app.
4. The wizard looks for a byte that looks like the battery level and a charging bit, and shows the candidates.
5. The chosen option is saved to `%APPDATA%\BatLook\profiles.ini`. "Share on GitHub" opens an issue with the ready profile and sample messages.

The recording only listens. Devices that report the battery **only when asked** (many headsets) send nothing during the recording: for them the wizard offers the battery read queries of already verified profiles of the same vendor (e.g. HyperX, SteelSeries). It shows exactly which bytes it will send and sends them only after you agree — one query at a time, never guessed commands. If the device answers, the profile is saved for your model.

### Report how a device works

Device tile → "⋯" → **"Report how it works…"**: answer whether the shown level is correct, and BatLook opens a GitHub issue with the model, USB ids, profile and the related log lines. This is how untested models (Logitech, Razer, SteelSeries…) get confirmed or fixed. Recording logs are in `%APPDATA%\BatLook\wizard\`.

## For developers

- **Device message viewer** — HID devices, a live hex stream of the chosen device (with channel and time), hide repeats, read feature reports (GET only), copy and save. Sends nothing to the device.
- **Data folder** — `%APPDATA%\BatLook` (settings, profiles, history, wizard logs).
- `tools/` — diagnostic scripts used to work out protocols (read-only HID); `docs/protocols.md` — protocol notes.

## Project structure

| Path | What it is |
|---|---|
| `src/` | source code split by area (devices, Bluetooth, Logitech/Razer drivers, indicator, window, wizard, updater…) |
| `src/Ui/` | main window: theme, custom controls, pages |
| `src/Lang.cs` | interface translations |
| `files.txt` | files the built-in updater downloads; every `src/*.cs` is compiled |
| `BatLook.cs` | bridge for updating from old versions (≤ 2.3.0); not needed for your own build |
| `devices.ini` | device profiles |
| `BatLook.ico`, `BatLook.manifest` | app icon and exe manifest |
| `build.bat` / `uninstall.bat` | build and run / full removal |

## Contributing

Every push to `main` is a release: users' apps pick it up as an update. Before pushing, bump the version **in two places**:

- `version.txt`
- `Updater.Current` in `src/Updater.cs`

New source or data files must be added to `files.txt`, otherwise the built-in updater won't download them.

UI strings are written in Russian inside `L.T("...")`; English and Ukrainian translations live in the tables in `src/Lang.cs` (the Russian string is the key). A string missing from the tables is shown in Russian.
