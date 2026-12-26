# Darts-Master: project plan

Last updated: 2026-12-26

## Goal

An application that supports playing darts: keep score, offer training and show progress. It runs on Windows, Linux and Android, and several devices can share their data.

| Document | Content |
|---|---|
| [DECISIONS.md](DECISIONS.md) | what has been decided and why |
| [ARCHITECTURE.md](ARCHITECTURE.md) | operating modes, projects, processes |
| [DATA-MODEL.md](DATA-MODEL.md) | tables, versioning, deletion rules |
| [MODES-AND-STATISTICS.md](MODES-AND-STATISTICS.md) | modes, rules, metrics |

## Start and main menu

On start, the app opens the profile last used on this device. If there is none, it shows the profile selection, where a new profile can be created. The active profile is always visible in the menu.

The user interface is available in Arabic, Chinese, English, French, German, Hindi, Italian, Japanese, Portuguese and Spanish. The language is selected by flag and name in the main menu and the profile selection.

| Menu item | Leads to |
|---|---|
| Play | set up a match, resume a match in progress |
| Training with a board | selection of board exercises |
| Training without a board | selection of mental exercises |
| Statistics | evaluation of the active profile |
| Settings | app, database, host and sync |
| Switch profile | select, create, rename, delete |
| Exit | close the app (not on Android) |

## Implementation status

All milestones and the simulated opponent (D-16) are implemented. All automated tests pass on Linux. The Android app was tried in an emulator: pairing by QR code, syncing a mental training to a host and live operation. Still open:

- The Android app has not been tried on a real phone.
- A signed Android package needs a signing key in the GitHub secrets, see [ARCHITECTURE.md](ARCHITECTURE.md#signing-key-for-android).
- Syncing and live operation have only been tried between instances on the same computer, not between two real devices in a home network.

## Milestones

Every milestone ends with a usable app and passing tests on Linux and Windows.

| | Content | Done when |
|---|---|---|
| **M0 Scaffold** | solution, projects, Avalonia window, GitHub Actions, CodeQL, Dependabot, architecture test | an empty main menu starts on Linux and Windows and CI is green on both |
| **M1 Profiles and database** | migration runner, backup, profiles, settings, last profile | profiles survive a restart, identical names work |
| **M2 Training without a board** | work out the remaining score, find a checkout, first simple statistics | both exercises are playable, time and errors are stored and shown |
| **M3 Play (X01)** | rules, dart entry, undo, resume, several profiles, guests | the default format can be played through with a profile and a guest, and resumed after a crash |
| **M4 Statistics** | complete view with filters and trends | all defined metrics match the sample matches |
| **M5 Training with a board** | singles, doubles, scoring, checkout | exercises are playable and visible in the statistics |
| **M6 Host and sync** | syncing two databases, encrypted server, handshake, pairing by code, merging profiles, dedicated server | two desktop devices used separately hold the same data after a sync, incompatible versions are rejected with a clear message |
| **M7 Android** | app with its own file and sync, pairing by QR code | mental training on the go shows up in the desktop statistics at home |
| **M8 Live operation** | client mode, SignalR | two devices show and control the same match in progress |

M2 comes before M3 because the mental exercises are small and try out storage, the mode interface and statistics end to end. Since M3, GitHub Actions can build finished packages for Windows and Linux as a release.

Sync comes before Android because it is easier to develop and test between two desktop devices. Live operation was planned last because it is not needed for training on the go, but was built before Android.

## Later

- **Further ideas:** cricket and other games, access from the internet, automatic dart detection by camera, entering only the visit total, training plans and goals, export.

## Clarified on 2026-12-26

- "3 sets of 3 legs each" comes from the PDC World Championship. It refers to sets and legs to win, so first to 3 is the default.
- Guests leave no data behind. Only a player's own darts are stored, in their own profile.
- "Alone" means a single player without an opponent.
- Devices must be usable without a connection and sync later (D-14).
- Communication is encrypted without anyone having to install certificates (D-17). A handshake checks whether the versions are compatible (D-18).
- The project is open source on GitHub and uses GitHub Actions (D-19).

## Open questions

The assumption applies until answered. Q-1, Q-2, Q-3 and Q-6 have been clarified.

| No. | Question | Assumption | Needed by |
|---|---|---|---|
| Q-4 | Are metrics such as checkout attempt and triple-less visit wanted in this form? | as defined and implemented | can be changed at any time |
| Q-5 | Should profiles on a shared server be protected by a PIN? | no, only devices are paired; implemented this way | before strangers use it |
| Q-7 | Should a paired device receive all profiles or only selected ones? | all, implemented this way | before strangers use it |
