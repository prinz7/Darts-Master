# Architecture

Last updated: 2026-12-26. The reasons are given in [DECISIONS.md](DECISIONS.md) (D numbers).

## Operating modes

The user interface always talks to the same application interfaces. The operating mode decides which implementation is behind them.

| Mode | User interface | Database file | Network | Use |
|---|---|---|---|---|
| **Local** (default) | yes | local | only to sync with a host | one device, also on the go |
| **Host** | yes | local | accepts connections | desktop app syncs data with other devices |
| **Client** | yes | that of the host; the own file stays unused | connects to the host | shared match in progress on several devices |
| **Server** | no | local | accepts connections | always on, e.g. on a home server |

```
Local / Host                                Client
┌──────────────────────────────┐            ┌──────────────────┐
│ UI (Avalonia)                │            │ UI (Avalonia)    │
│   │ application interfaces   │            │   │ same         │
│   ▼                          │            │   ▼ interfaces   │
│ Application ◄── Server ◄─────┼── HTTPS /──┼─ RemoteClient    │
│   │   │       (host only)    │  SignalR   └──────────────────┘
│   │   └─► Domain (rules)     │
│   ▼                          │
│ Storage ──► darts.db         │
└──────────────────────────────┘
```

Only one process opens the database file: the local one, the host or the server. Clients never access the file directly, not even over a network share.

## Projects

| Project | Content | May use |
|---|---|---|
| `DartsMaster.Domain` | darts rules, game modes, checkout calculation, statistics formulas. No I/O, no clock, no randomness unless passed in. | nothing |
| `DartsMaster.Application` | use cases, interfaces and data transfer objects (DTOs) | Domain |
| `DartsMaster.Storage` | SQLite access, migrations, backup, sync, storage of `client.json` and the host key | Application, Domain |
| `DartsMaster.Server` | HTTPS endpoints, certificate, pairing, calls from clients and SignalR, as a library | Application |
| `DartsMaster.Server.Host` | startup program without a user interface | Server, Storage |
| `DartsMaster.RemoteClient` | sync and the application interfaces over HTTPS | Application |
| `DartsMaster.UI` | Avalonia views and view models for all devices | Application, Domain |
| `DartsMaster.Desktop` | startup program for Windows/Linux, wires everything together | everything except Server.Host |
| `DartsMaster.Android` | startup program for Android with the QR code scanner, not part of the solution because it needs the Android SDK | UI, RemoteClient, Storage |

`src/Shared/Composition.cs` wires the parts together. The desktop and Android programs both compile it in.

Two rules make client mode possible without the UI knowing about it:

1. `DartsMaster.UI` references neither `Storage` nor `Server`. An architecture test checks this.
2. Application interfaces are asynchronous and only exchange serialisable DTOs, not domain objects with behaviour.

**Android:** ASP.NET Core does not run there. An Android device therefore works locally with its own file and syncs it with a host. It can also be a client, but never a host. The user interface is the same; below a width of 600 the views switch to a narrow layout (`Styles.axaml`). `PhoneTests` checks that every page fits a phone in all languages.

## Game modes as building blocks

Every mode has a permanent key, a version, a configuration and a pure function for the course of the game:

```csharp
public interface IGameMode<TConfig, TState, TInput>
{
    string Key { get; }          // e.g. "play.x01", never renamed
    int Version { get; }         // increases when rules or JSON format change
    TState Start(TConfig config, int seatCount);
    TState Apply(TState state, TInput input);
}
```

- The game state always results from the configuration and the stored inputs. Resuming after a crash means replaying the inputs. Undo means deleting the last input and replaying the rest.
- The winning dart does not close a match yet. Only "Spiel beenden" (end match) does; until then even the last dart can be undone. The same applies to board exercises.
- A new mode needs a mode class, a configuration view, a play view, a statistics definition and an entry in the list of modes. The database normally does not have to change.
- Modes are compiled in. A plug-in system with loadable DLLs is not planned.

## What happens to a dart

1. The UI sends "dart T20" with the expected sequence number to the application layer.
2. The application layer checks the number and applies the domain rules.
3. The dart is stored immediately in a transaction.
4. The UI receives the new game state. In live operation, the other connected devices receive it as well.

The sequence number prevents a repeated call from entering the same dart twice.

## Client mode and live operation

A paired device can work directly with the data of its host. "Direkt auf dem Host arbeiten" (work directly on the host) in the settings switches it on, and the choice is remembered for the next start (D-20).

- **Calls:** `POST /api/v2/call/{service}/{method}` with the arguments as a JSON array. Only the interfaces listed in `RemoteCall` can be called: matches, board and mental training, statistics, profiles and settings. Database maintenance, host control and syncing cannot. Expected errors come back with their code, so the UI shows the same message as locally.
- **Live:** The host announces every change of a match over SignalR (`/api/v2/live`). Each game state carries an increasing revision, so a late message never replaces a newer state. It also announces that sessions have been closed, deleted or received by a sync, so that open statistics reload on every device, including the host itself. Clients cannot send anything over this connection.
- **Two devices at once:** The sequence number decides. The slower one gets a conflict and then shows the current state.
- **Simulated opponent:** Its turn is requested by every device showing the match, but the sequence number makes sure that each dart is thrown only once.
- **Interruption:** The app shows it, keeps trying to reconnect and then loads the current state. If the host is not reachable at startup, the app works with its own data and says so.
- **Own data:** The own file is synced before switching to the host and after switching back. Theme, language and the last profile stay separate for each device.
- **Removed devices** lose their connection immediately.

## Syncing between devices

Every device has a complete file of its own and works without a connection. A sync merges records; the file itself is never overwritten.

```
Phone: darts.db ◄── sync ──► Host: darts.db ◄── sync ──► Laptop: darts.db
```

1. The handshake determines whether both versions work together (see [Handshake](#handshake)). If not, nothing is transferred.
2. Both sides exchange overviews: ID, `updated_at` and `updated_by` for every record, plus the list of deletions.
3. Only what the other side lacks or holds in an older revision is transferred. A session is always transferred as a whole, with all darts or tasks, in one transaction.

If the connection drops, everything already transferred remains valid and the next sync continues. Syncing twice changes nothing. The host distributes the data: what the phone delivers, the laptop receives with its next sync.

| Data | Behaviour |
|---|---|
| finished and aborted sessions | are combined, conflicts practically never occur |
| sessions in progress | stay on the device until they are closed |
| profiles, profile settings | the most recent change wins |
| permanently deleted data | stays deleted, even if another device still has it |
| global and device settings, last profile, tokens | are not transferred |

**Trigger:** automatically at startup and after every session if the host is reachable, otherwise via "Jetzt abgleichen" (sync now). The app shows the time of the last sync.

**Same person, two profiles:** After pairing, the app shows the profiles of both sides. A profile created on the go can be merged with an existing one there. This never happens automatically, not even if the names are identical.

**Clock:** If the clocks of both devices differ by more than five minutes, the app warns before syncing, because the wrong change could win otherwise.

**Without a network:** The same function can read a second `darts.db` from a storage device. A file with an older schema is migrated as a copy, one with a newer schema is rejected. Sharing an open file via Syncthing, Dropbox or similar is not supported and can corrupt data.

## Network

- HTTPS with JSON under `/api/v<protocol version>`; SignalR over the same encrypted connection for live game states.
- The server is off by default. When it is switched on for the first time, the host's firewall may ask for permission. This cannot be avoided.
- It is intended for the home network. Access from the internet is not part of the plan, despite the encryption.
- Only client mode needs a permanent connection. Anyone who wants to work offline uses local mode with syncing (D-14).

### Establishing a connection

Every connection is encrypted with TLS. There is no unencrypted mode. Nobody has to install certificates (D-17).

```
Device                                            Host
  │ 1. TLS connection ─────────────────────────────► │  self-generated certificate
  │ 2. check fingerprint, abort if it differs        │
  │ 3. handshake: exchange versions ◄──────────────► │  otherwise abort with a message
  │ 4. first time only: pair ◄─────────────────────► │  one-time code for device token
  │ 5. sign in with device token, then sync ◄──────► │
```

### Pairing

1. When the server is switched on for the first time, the host creates a key and a self-signed certificate.
2. "Gerät hinzufügen" (add device) shows the host's address, a 20-character pairing code and the same content as a QR code. On a PC, address and code are typed in once. The Android app scans the QR code. It contains a link (`dartsmaster://pair?host=…&port=…&code=…`), which the app also opens from other apps, but then only pairs after confirmation.
3. The code contains 16 characters (80 bits) of the host key's fingerprint and 4 characters (20 bits) of one-time secret.
4. The device first compares the fingerprint with the key from the TLS connection. Only if it matches does it send the one-time secret. A foreign computer in the same network therefore cannot pose as the host.
5. The host issues a device token and stores only its hash. The device remembers the token and the full fingerprint.

The code is valid once, for at most ten minutes and at most five failed attempts. All later connections work without user action. Paired devices can be removed individually on the host.

If the host later presents a different key, the device aborts and explains that it has to be paired again, for example after a reinstallation. There is no "connect anyway". If only the host's IP address changes, the device currently has to be paired again as well, because the app offers no way to edit the address.

### Handshake

It runs on the first and on every later connection, because either side may have been updated in between. The address `/api/handshake` carries no version, and its format is only ever extended, never changed. Even very different versions therefore understand each other at least at this point.

```jsonc
// sent by both sides
{ "product": "darts-master", "appVersion": "1.4.0",
  "protocolMin": 2, "protocolMax": 3, "schemaVersion": 7, "time": 1798300000000 }
```

| Result | Behaviour |
|---|---|
| the ranges `protocolMin` to `protocolMax` overlap | the highest common protocol version is used |
| device is too old | request to update the app on this device, with both app versions |
| host is too old | request to update the app on the host, with both app versions |
| not a Darts-Master host | abort with a suitable message |

- Only the **protocol version** decides. App and schema versions are for display and troubleshooting. Phone and PC therefore do not have to be updated on the same day.
- Version 2 added client mode. Devices with version 1 can still sync.
- The protocol version increases when the transfer format changes incompatibly or an older side would lose data. The aim is to keep supporting at least the previous version.
- Unknown game modes of a newer app are stored and passed on unchanged, but not evaluated.
- Before sign-in, the host only reveals the fields shown, no profiles or names.

## Files on the device

| File | Linux | Windows | Content |
|---|---|---|---|
| `darts.db` | `~/.local/share/DartsMaster/` | `%LOCALAPPDATA%\DartsMaster\` | all user data |
| `backups/` | as above | as above | automatic copies before migrations and manual backups |
| `client.json` | `~/.config/DartsMaster/` | `%APPDATA%\DartsMaster\` | database path, language, device ID and name, host settings, address, token and fingerprint of the paired host |
| `host.key` | same as `client.json` | same as `client.json` | host only: private key and certificate, on Linux readable only by the user |

On Android, `darts.db`, `backups/` and `client.json` are in the private folder of the app, which other apps cannot read. Uninstalling the app deletes them. They are excluded from Google's cloud backup (D-21).

`client.json` and `host.key` are the only exceptions to "everything in one file". `client.json` tells the app *where* the data is. `host.key` is kept out of the database so that the private key does not travel along when the file is copied or passed on. If both are lost, no game data is affected; the devices only have to be paired again.

## Tests

| Level | What is checked |
|---|---|
| Domain | rules, busts, checkout routes, statistics formulas with fixed sample matches |
| Storage | migration, backup, resuming, guest data, deletion; from schema version 2 on, also migrations from every published version |
| Sync | two databases in both directions: repetition, interruption, conflicts, deletions, merging |
| Connection | wrong fingerprint, expired or used code, removed device, other side too old or too new |
| UI | important workflows with Avalonia Headless, against the real database |
| Interfaces | the same steps against the local and the HTTPS implementation, live updates between two devices |

## CI and releases

The code is public on GitHub under the MIT licence (`prinz7/Darts-Master`), and CI runs on GitHub Actions.

| Workflow | Trigger | Task | Since |
|---|---|---|---|
| `ci.yml` | pull request, push to `main` | formatting check (Linux), build with warnings as errors and all tests on Linux and Windows. Test results are stored as an artifact. | M0 |
| `codeql.yml` | pull request, `main`, weekly | security analysis of the C# code | M0 |
| Dependabot | weekly | pull requests for NuGet packages and actions, related ones grouped | M0 |
| `release.yml` | tag `v*` | tests, packages for Windows and Linux that need no .NET installation, checksums, provenance attestation, draft GitHub release | M3 |
| `ci.yml`, job `android` | as above | builds the Android app and checks its formatting | M7 |
| `release.yml`, job `android` | tag `v*` | signed Android package, skipped without a signing key | M7 |

- **Same commands locally and in CI:** `dotnet format --verify-no-changes`, `dotnet build`, `dotnet test`. `global.json` determines the SDK version, `Directory.Packages.props` the package versions.
- **`main` stays runnable:** Changes should arrive as pull requests that are only merged once CI is green. This rule has to be enabled once in the GitHub settings.
- **Minimal permissions:** By default, workflows may only read. Only the release workflow may create releases. Third-party actions are pinned to a commit and kept up to date by Dependabot.
- **Secrets** such as the Android signing key are only stored in GitHub secrets. Pull requests from forks do not receive them, and `pull_request_target` is not used.
- **No personal data in the repository:** `darts.db`, `client.json` and `host.key` are listed in `.gitignore`. Test data only contains invented profiles.
- **Simple packages:** `tools/package/package.sh` builds them, locally as well. Each contains a single compressed program file, a README and the licenses. Unused parts of .NET are left out, which makes the program about 80 % smaller (`src/Package.targets`). The app's own code and libraries that use reflection, such as Dapper, stay complete. Native libraries are unpacked to a cache folder of the user on first start.
- **Publishing remains manual:** The workflow creates a draft, which is released by hand. The version comes from the Git tag and is the same one shown by the handshake.

### Signing key for Android

Android only installs signed packages, and updates only if they are signed with the same key. Darts-Master has its own key, which is created once and kept outside the repository:

```bash
keytool -genkeypair -keystore darts-master.keystore -alias darts-master -keyalg RSA -keysize 4096 -validity 10000 -dname "CN=Darts-Master"
```

`tools/package/android.sh <version>` builds two packages with it:

| Package | For | Signature on the phone |
|---|---|---|
| `.apk` | direct installation, attached to the GitHub release | this key. If it is lost, no more updates are possible. |
| `.aab` | upload to Google Play | a key that Google creates and keeps. The own key only proves who uploads (upload key) and can be reset in the Play Console. |

Because the signatures differ, a phone cannot switch between the two sources without uninstalling the app, which deletes its data. Sync with a host first.

The release workflow expects two GitHub secrets: `ANDROID_KEYSTORE_BASE64` (output of `base64 -w0 darts-master.keystore`) and `ANDROID_KEYSTORE_PASSWORD`. The app bundle is an artifact of the workflow run and not part of the release.

Google Play accepts every version number only once. `0.8.0` becomes 800, so every upload needs a new version.
