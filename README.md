<div align="center">

# 🎯 Darts-Master

**Play, practise and see your darts improve – on Windows, Linux and Android, with all your data on your own device.**

[![CI](https://github.com/prinz7/Darts-Master/actions/workflows/ci.yml/badge.svg)](https://github.com/prinz7/Darts-Master/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-0b6b3a.svg)](LICENSE)
![.NET 10](https://img.shields.io/badge/.NET-10-512bd4.svg)
![Platforms](https://img.shields.io/badge/Platforms-Windows%20%7C%20Linux%20%7C%20Android-555.svg)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/match-dark.png">
  <img src="docs/images/match.png" width="820" alt="Match between Anna and Ben with remaining scores, checkout suggestion, dart entry pad and list of visits">
</picture>

</div>

> [!NOTE]
> The app is available in ten languages. The screenshots show invented players.

## Contents

- [Features at a glance](#features-at-a-glance)
- [Getting started](#getting-started)
- [Play](#play)
- [Training with a board](#training-with-a-board)
- [Training without a board](#training-without-a-board)
- [Statistics](#statistics)
- [Profiles and guests](#profiles-and-guests)
- [Languages](#languages)
- [Several devices](#several-devices)
- [Your data](#your-data)
- [Development](#development)

## Features at a glance

| | |
|---|---|
| 🎯 **Play** | X01 alone, against other profiles, guests or the computer, with sets, legs and checkout suggestions |
| 🏋️ **Training with a board** | singles, doubles, scoring, checkout practice and +10/−1 |
| 🧠 **Training without a board** | work out remaining scores and find checkout routes against the clock |
| 📈 **Statistics** | averages, checkout rate, hit patterns and more, with filters, comparisons and trends |
| 🌍 **Ten languages** | with a language selection in the main menu, including right-to-left layout for Arabic |
| 🔄 **Several devices** | encrypted sync in your home network, paired by QR code, or one match shown and controlled on several devices |
| 🔒 **Private** | one local database file, no account, no cloud |

<div align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/menu-dark.png">
  <img src="docs/images/menu.png" width="700" alt="Main menu with play, training with and without a board, statistics, settings and switching profiles">
</picture>
</div>

The app follows the light or dark theme of your system, or the one you choose in the settings.

## Getting started

Download the package for your system from the [releases page](https://github.com/prinz7/Darts-Master/releases). Extract the packages for Windows and Linux; nothing has to be installed there.

| System | Package | Start |
|---|---|---|
| Windows | `darts-master-<version>-win-x64.zip` | double-click `darts-master.exe` |
| Linux | `darts-master-<version>-linux-x64.tar.gz` | run `./darts-master` in the extracted folder |
| Android 9 or later | `darts-master-<version>-android.apk` | open the file on the phone and install it |

Windows may show a warning because the program is not signed. "More info" and then "Run anyway" starts it. Android asks once whether your browser or file manager may install apps. You do not need the packages named `darts-master-dedicated-server` to play: they contain the optional [dedicated server](#dedicated-server) for syncing several devices.

On the first start you create a profile. After that, the app always opens the profile you used last.

### Run from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
git clone https://github.com/prinz7/Darts-Master.git
```

```bash
cd Darts-Master
```

```bash
dotnet run --project src/DartsMaster.Desktop
```

## Play

*Menu: Play*

- **Any X01 format:** 301, 501, 701 or any start score, straight or double in, single, double or master out, sets and legs as "first to" or "best of".
- **World Championship preset:** pick a round of the PDC World Championship and the format is filled in for you.
- **1 to 8 players:** profiles, guests, the computer or just you.
- **Computer opponent:** you choose its average and its checkout rate. It throws dart by dart like everyone else.
- **Scoreboard like on television:** the goal in sets and legs, the score of every player, and all visits of the leg in a table.
- **Every dart counts:** each dart is entered individually, by mouse, touch or keyboard.
- **Checkout suggestions** as soon as the score can be finished with the darts left.
- **Mistakes are easy to fix:** undo dart by dart, even the winning one until you end the match.
- **Nothing gets lost:** every dart is saved immediately. You can interrupt a match and resume it later, even after a crash.

<div align="center">
<img src="docs/images/match-setup.png" width="700" alt="Setting up a match with format, World Championship preset and players">
</div>

### Keyboard

| Key | Effect |
|---|---|
| <kbd>D</kbd> or <kbd>T</kbd> | next dart is a double or triple |
| number, then <kbd>Enter</kbd> | enter the dart, e.g. <kbd>T</kbd> <kbd>2</kbd> <kbd>0</kbd> <kbd>Enter</kbd> for T20 |
| <kbd>B</kbd> | bull |
| <kbd>0</kbd> | miss |
| <kbd>Backspace</kbd> | undo |
| <kbd>Enter</kbd> without a number | during singles, doubles and scoring training: target hit |

## Training with a board

*Menu: Training with a board*

| Exercise | What you do |
|---|---|
| **Singles in order** | hit 1 to 20, optionally followed by bull; doubles and triples can count as well |
| **Doubles in order** | hit D1 to D20, optionally followed by bull |
| **Scoring** | throw a fixed number of visits at a target of your choice, such as T20 |
| **Checkout practice** | finish random scores from a range you choose |
| **+10/−1** | start at 21 with three darts per score: a checkout raises the next one by 10, a miss lowers it by 1 |

For singles and doubles you decide whether to stay on a target until you hit it or to throw exactly three darts at each. Exercises can be interrupted and resumed, just like matches.

<div align="center">
<img src="docs/images/board-training.png" width="700" alt="Doubles training with target D6, progress bar and hit rate">
</div>

## Training without a board

*Menu: Training without a board*

- **Work out the remaining score**: you see a score and three darts and enter the sum, the new score or both.
- **Find the checkout**: you see a score and enter a route. Every valid route counts, and the app then shows a recommended one.

You choose the score range and either a number of tasks or a time limit. The app measures your time and your errors, and the pause button stops the clock.

| Work out the remaining score | Find the checkout |
|---|---|
| ![Task showing a score and three darts, with a field for the new score](docs/images/mental-remaining.png) | ![Task showing the score 96 with T20 already entered](docs/images/mental-checkout.png) |

## Statistics

*Menu: Statistics*

<div align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/statistics-dark.png">
  <img src="docs/images/statistics.png" width="820" alt="Match statistics for the last 30 days compared with the previous period">
</picture>
</div>

- **Matches:** 3-dart average, first 9 average, checkout rate with hits and attempts such as 3/4, visits without a triple, high finish, highest visit, 60+/100+/140+/180, win rate, separately against the computer, and best legs.
- **Board training:** hit rate overall and per target, where your misses land most often, darts per run and scoring average.
- **Mental training:** share correct at the first attempt, errors and time per task, results by score range and the tasks you get wrong most often.
- **Filters** for the period or the last 10 to 100 sessions, start score, exercise, and playing alone or against others.
- **Comparison** of every metric with the period before, plus trends over time, by day or session by session.
- **History** of all sessions, including your own darts from matches and board training. Entries you do not want to count, for example because you only tried something out, can be deleted here one by one.

| Trends | History |
|---|---|
| ![Trend of the 3-dart average and the checkout rate over 90 days](docs/images/statistics-trend.png) | ![History listing training sessions and matches](docs/images/history.png) |

All metrics are calculated from the individual darts. [Modes and statistics](docs/MODES-AND-STATISTICS.md) explains exactly how each one is defined.

## Profiles and guests

- Create as many **profiles** as you like. Names may be changed and may even be identical.
- **Merge** two profiles if they belong to the same person. This can be undone.
- **Deleted** profiles can be restored until you delete them permanently.
- **Guests** can join any match. Their names and darts are removed as soon as the match ends; only the fact that you played against a guest and the result remain.

## Languages

The app starts in the language of your system, or in English if it does not support that language. You can change it at the top right of the main menu and the profile selection. The change takes effect immediately, applies to this device and also adjusts number and date formats.

Available are Arabic (العربية), Chinese (简体中文), English, French (Français), German (Deutsch), Hindi (हिन्दी), Italian (Italiano), Japanese (日本語), Portuguese (Português) and Spanish (Español). The fonts needed for them are included.

> [!NOTE]
> The translations have not been checked by native speakers yet. Corrections are very welcome.

<div align="center">
<img src="docs/images/languages.png" width="700" alt="Main menu with the open language selection showing the flags and names of the ten languages">
</div>

## Several devices

Each device has its own complete database and works offline. When the devices see each other, they exchange what is missing.

1. On one device, open the settings and switch on **Host for other devices**.
2. Choose **Add device**. The host shows its address and a one-time code.
3. Enter both on the other device under **Sync with a host**. On a phone, choose **Scan QR code** instead, which is also offered on the first start.

From then on, the devices sync automatically at startup and after every session. All connections are encrypted, and there are no certificates to install. An Android device cannot be the host itself.

<div align="center">
<img src="docs/images/host.png" width="700" alt="Host settings with pairing code, QR code and a paired laptop">
</div>

You can also import the data from another `darts.db` file, for example from a USB stick.

### One match on several devices

A paired device can also work directly on the host: open the settings and choose **Work directly on the host**. All devices then show the same match, and darts can be entered or undone on any of them. If the connection drops, the app restores it and catches up. **Use this device’s data again** switches back.

> [!IMPORTANT]
> Syncing is intended for your home network. Do not make the host reachable from the internet.

### Dedicated server

A computer that is always on can act as the host without a user interface. Extract the package `darts-master-dedicated-server` from the [releases page](https://github.com/prinz7/Darts-Master/releases) and start it:

```bash
./darts-master-dedicated-server --pair
```

From source, use `dotnet run --project src/DartsMaster.Server.Host -- --pair`.

| Option | Meaning |
|---|---|
| `--data-dir <folder>` | folder for database and key |
| `--port <number>` | port, 47180 by default |
| `--name <name>` | name shown to other devices |
| `--pair` | show a pairing code right at startup |

The console texts follow the language of the system. While the server is running, `pair` shows a new code, `devices` lists the paired devices, `remove <number>` revokes access and `quit` stops the server. Use the same user account or `--data-dir` only for one instance at a time, because a database can only be opened once.

## Your data

Everything is stored in a single SQLite file:

| System | Database | Configuration |
|---|---|---|
| Linux | `~/.local/share/DartsMaster/darts.db` | `~/.config/DartsMaster/` |
| Windows | `%LOCALAPPDATA%\DartsMaster\darts.db` | `%APPDATA%\DartsMaster\` |

- The settings show the path and create a **backup** at the push of a button. The app also makes one before every change to the database format.
- On Android, the data is in the private folder of the app and is deleted when you uninstall it. Pair the phone with another device to keep a copy.
- With `--data-dir <folder>` or the environment variable `DARTSMASTER_DATA_DIR`, both locations move to a folder of your choice.

## Development

Built with C#, .NET 10, [Avalonia](https://avaloniaui.net/) and SQLite.

```bash
dotnet test
```

| Folder | Content |
|---|---|
| `src/DartsMaster.Domain` | rules, game modes and statistics formulas as pure functions |
| `src/DartsMaster.Application` | use cases and interfaces |
| `src/DartsMaster.Storage` | SQLite, migrations, sync |
| `src/DartsMaster.UI`, `src/DartsMaster.Desktop` | user interface and desktop app |
| `src/DartsMaster.Android` | Android app |
| `src/DartsMaster.Server`, `src/DartsMaster.Server.Host`, `src/DartsMaster.RemoteClient` | encrypted sync, live operation and dedicated server |
| `tests` | tests for rules, storage, network and user interface |

The Android app is built separately. It needs the Android SDK, JDK 21 and `dotnet workload install android`:

```bash
dotnet build src/DartsMaster.Android -c Release -p:AndroidSdkDirectory="$ANDROID_HOME" -p:JavaSdkDirectory="$JAVA_HOME"
```

The screenshots on this page are created from invented data by a test:

```bash
DARTS_README_IMAGES="$PWD/docs/images" dotnet test tests/DartsMaster.UI.Tests --filter ReadmeScreenshots
```

**Adding a language:** copy `src/DartsMaster.UI/Resources/Strings.resx` to `Strings.xx.resx` and translate it, add the language to `Language.cs` and `SatelliteResourceLanguages` in `Directory.Build.props`, and draw its flag in `FlagIcon.cs`. Scripts that are not Latin also need a font, see `tools/build-fonts.py`. Run this script again after changing Chinese or Japanese texts. The server has its own texts in `src/DartsMaster.Server.Host/Resources`. Tests check that every language of the app is complete and that the fonts contain all characters.

More background:

- [Project plan and status](docs/PLAN.md)
- [Architecture](docs/ARCHITECTURE.md)
- [Data model](docs/DATA-MODEL.md)
- [Design decisions](docs/DECISIONS.md)

**Status:** All features on this page are implemented and covered by automated tests on Linux. The app has not been tested on a real Windows computer or a real phone yet; the Android app was tried in an emulator.

## License

[MIT](LICENSE). The bundled Noto fonts are licensed under the [SIL Open Font License](src/DartsMaster.UI/Assets/Fonts/OFL.txt). The Android app uses [ZXing.Net](https://github.com/micjahn/ZXing.Net) under the [Apache License 2.0](https://www.apache.org/licenses/LICENSE-2.0).
