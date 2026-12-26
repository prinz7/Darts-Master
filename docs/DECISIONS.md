# Design decisions

Every decision keeps its number. If one is replaced, it stays here and refers to the new one.
Status: **fixed** = given by the requirements, **proposal** = applies unless someone objects, **replaced** = no longer applies.

## D-01 .NET 10 and C# (proposal)

.NET/C# is given, version 10 is the proposal. .NET 10 is the LTS version. .NET 11 is newer, but according to Microsoft support for both ends on 2028-11-14, so version 11 would not be supported any longer.

## D-02 Avalonia 12 for the user interface (proposal)

One shared user interface for Windows, Linux and Android, with MVVM via `CommunityToolkit.Mvvm`.

- **MAUI** is ruled out because it does not officially support Linux.
- **Uno Platform** would be possible but offers no clear advantage here.
- **Blazor/web UI** would be practical for many devices but would need a browser shell on the desktop.

Consequence: views must be able to handle touch and different widths from the start.

## D-03 SQLite as the embedded database (proposal)

SQLite runs inside the application's process and stores everything in one file. MySQL needs a server process of its own and therefore does not meet the requirement.

The journal mode is `DELETE`, not `WAL`. WAL creates two additional files while running, and anyone who then copies only the `.db` may lose data. With `DELETE`, a journal file only exists briefly during a transaction. The write load is so low that the speed advantage of WAL does not matter.

## D-04 Hand-written SQL migrations, access with Dapper (proposal)

The database file is the longest-lived part of the project. Its schema is therefore kept in readable, numbered SQL scripts and not generated from C# classes. EF Core would shorten the storage of simple objects but make migrations and queries harder to follow.

## D-05 Store darts, calculate statistics (proposal)

Every single dart and every answer is stored, not the finished average. Future statistics can thus be calculated for old matches as well, and errors in formulas can be fixed retroactively. If evaluations ever become too slow, a cache will be added that can be recalculated at any time.

## D-06 GUIDs as keys (fixed)

Profiles are identified by a GUID; names may occur more than once and may change. The same applies to sessions, devices and all other independent records. GUID version 7 is used, which can be sorted by time and created on any device without coordination. If names are identical, the profile selection also shows the creation date.

## D-07 "Last opened profile" is per device (proposal)

Otherwise switching profiles on the tablet would determine what the PC starts with. If no profile exists yet or the last one was deleted, the profile selection appears.

## D-08 Local mode without HTTP (proposal)

In local mode the UI calls the application layer directly. A permanently running local web server would be more uniform but would bring port conflicts, firewall prompts and longer startup times, and would not be possible on Android. A shared test runs the same steps on both paths to ensure that they behave the same.

## D-09 No offline sync in the first network version (replaced by D-14)

Two devices that continue separately and sync later cause a lot of effort for conflicts. Initially there is exactly one leading file. GUIDs, change counters and deletion marks on profiles prepare for syncing.

## D-10 Guests leave no data behind (fixed, confirmed on 2026-12-26)

During a match in progress, guest darts have to be in the file, otherwise neither undo nor resume would be possible. When the match is finished or aborted, the guest's name and darts are deleted in the same transaction. An unnamed "guest" seat remains so that the player's own profile knows it won or lost against someone. If only guests took part, the entire session is deleted.

Consequence: the history later only shows the player's own visits, not those of the guest.

## D-11 Fixed columns for shared data, JSON for mode-specific data (proposal)

Anything evaluated across modes gets columns: darts, times, hits, points. Anything only one mode understands, such as its configuration or task, is stored next to it as JSON. The format of the JSON belongs to `mode_key` and `mode_version`.

## D-12 Texts in several languages

The user interface is available in Arabic, Chinese, English, French, German, Hindi, Italian, Japanese, Portuguese and Spanish. Its texts are kept in resource files; English is the fallback for everything else.

- **Per device:** The language is stored in `client.json`, not in the database. It is therefore already known when the database cannot be opened, and is not synced to other devices.
- **Without a choice** the language of the system applies.
- **Switching** is possible in the main menu and the profile selection. Both pages have no unsaved state and are simply built again; all other pages are created anew when opened.
- **Flags are drawn**, because Windows does not show flag emojis. Where a language is spoken in many countries, the flag matches the variant used: Portugal for Portuguese, China for simplified characters. Arabic has no flag of its own and shows that of the United Arab Emirates, whose number and date formats are used.
- **Fonts are bundled** for Arabic, Hindi, Chinese and Japanese (Noto, SIL Open Font License), because Linux systems often lack them. The Chinese and Japanese ones only contain the characters used in the texts, which saves about 40 MB. Other characters, for example in names, come from the system.
- **Arabic runs from right to left**, including the layout. The dart pad, the order of the darts and the charts stay left to right. So does the header, so that the language selection does not jump away when it is used.
- **The dedicated server** follows the language of the system.

Code, comments, tables, keys and project documentation are in English.

## D-13 Own trend chart instead of a library

So far exactly one kind of chart is needed: the trend of a metric over time. A small control of our own (`TrendChart`) is enough for that. LiveCharts2 and ScottPlot would be a large dependency whose compatibility with Avalonia 12 has not been verified. If more chart types are needed later, this is worth another look.

## D-14 Every device has its own file, records are synced (sync fixed, implementation proposal)

Requirement: train on the phone while out and sync the data with the desktop later.

- **Copying the file** is ruled out. If both devices were used, one side would be lost.
- **Record-based sync** is a good fit because almost all data consists of closed sessions. They are created on exactly one device, have a GUID and hardly change afterwards.
- **Overviews instead of bookmarks:** Both sides compare IDs and revisions every time. A remembered "transferred up to here" position would be more economical but would become wrong after restoring a backup. For a few thousand sessions the overview is small enough.

`updated_at` and `updated_by` replace the change counter planned earlier. If the same profile name is changed on two devices, the later change wins and the earlier one is lost. That is acceptable here.

## D-15 Merged profiles remain as a reference (proposal)

When merging, the abandoned profile receives `merged_into_id`. Sessions are not rewritten. Sessions of the old profile that arrive later are therefore attributed correctly as well, and the merge can be reverted. References always point directly to the final profile. If a sync results in a cycle, the profile with the smaller GUID survives.

## D-16 Simulated opponent (requested)

The computer plays with an adjustable average (20 to 120) and an adjustable checkout rate (5 to 100 %). `participant.kind` is `bot`, and its settings are stored in `session.config_json`. It throws individual darts and goes through the same rules as a human.

- **Average:** The darts scatter around the target. How far is determined before the match by simulated practice legs, so that the average fits the chosen format.
- **Checkout rate** decides separately whether a dart at a finishing double hits.
- **History:** It has no profile, but unlike those of guests, its darts remain in the history. Wins against the computer are shown separately from the win rate.
- **Undo** also takes back its darts, up to the last dart of a human.
- At least one human has to take part.

## D-17 Encryption with an automatically generated certificate (encryption fixed, implementation proposal)

The host generates its certificate itself. The devices trust exactly this key, which they learn during pairing through the code or QR code. This works without installing anything in the operating system, because our own app runs on both sides and performs the check itself. Only a browser would show a warning.

- **A public certificate (Let's Encrypt)** needs a domain and does not suit a computer in a home network.
- **An own certificate authority** would have to be installed on every device.
- **Trusting blindly the first time** would be more convenient but would let a foreign computer in at exactly that moment.

The public key is checked, not the certificate. The certificate can therefore be renewed without pairing again. Only TLS 1.2 or later and the cryptography of .NET are used, nothing home-made. The custom check applies exclusively to connections to the paired host.

Implemented and tested on Linux, including against a foreign host with a different key. CI checks Windows. On Android it was tried in an emulator.

## D-18 Version check on every connection (handshake fixed, implementation proposal)

Both sides state the range of protocol versions they support and use the highest one in common. Comparing app versions would be simpler but would force all devices to update with every small release. The database schemas may differ because a separate transfer format is used and no tables are copied.

## D-19 GitHub Actions for CI (fixed, implementation proposal)

The repository is public, so the standard GitHub runners are free. Development happens on Linux, which makes the Windows run in CI especially important: it is the only regular check there. It does not replace looking at the user interface on a real Windows computer before a release.

The Windows packages are not signed for now because a certificate costs money. Windows will therefore probably show a warning on first start.

## D-20 Client mode calls the application interfaces directly (implementation proposal)

Two devices should show and control the same match. The host therefore offers the existing application interfaces over the network instead of a second, hand-written set of endpoints. New functions become available in client mode automatically, and only methods of the listed interfaces can be called.

- **SignalR** only announces changes. It restores interrupted connections by itself and is part of ASP.NET Core; the client needs one additional package from Microsoft.
- **Not a second database:** While working on the host, the own file is not changed. Otherwise the same match would exist twice.
- **Interruptions** are not bridged with offline entries. Anyone who wants to play without a connection uses the own data and syncs later (D-14).

## D-21 Android app (implementation proposal)

- **Scanner:** The app reads the camera itself and decodes the QR code with ZXing.Net. Google's ready-made scanner would be less code but needs Google Play services, which not every device has. Pictures are neither stored nor sent.
- **Android 9 (API 28) or later**, which covers almost all devices in use.
- **No cloud backup:** Android would otherwise upload the database to the user's Google account. That contradicts "no cloud", and restored access data would let two devices appear as the same one. The data is safe on the host after a sync.
- **Two ways to install:** The APK is offered with the other downloads. For Google Play there is an app bundle, signed on delivery with a key that belongs only to this app and is kept by Google.
