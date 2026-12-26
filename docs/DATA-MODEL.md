# Data model

The authoritative source is the script [0001_initial.sql](../src/DartsMaster.Storage/Migrations/0001_initial.sql), the first migration. This document explains the structure.

```
profile ◄── participant ──► session ◄── device
                │              │
                │              ├── leg ── visit ── dart        (with a board)
                │              └── task ── task_answer         (without a board)
                └── visit, task (who threw/answered)

tombstone          permanently deleted records
setting            global, per profile or per device
schema_migration   applied schema versions
```

## Tables

| Table | Content |
|---|---|
| `profile` | GUID, name (not unique), timestamps, deletion mark, reference if merged |
| `device` | known devices with the profile last opened |
| `setting` | key/value as JSON |
| `session` | one run in any mode, with its configuration |
| `participant` | who took part: a profile, a guest or the computer (`bot`) |
| `leg` | leg with set number, starter and winner. Training has exactly one leg. |
| `visit` | visit of up to three darts, score before and after, bust |
| `dart` | a single dart, with its target in training |
| `task`, `task_answer` | mental task and every answer given to it, with times |
| `tombstone` | IDs of permanently deleted profiles and sessions, for syncing |
| `v_participant` (view) | participants with the profile their values are attributed to. Basis of all statistics. |

Sets have no table of their own; their result follows from the legs.

## Examples of JSON content

```jsonc
// session.config_json for play.x01
{ "startScore": 501, "in": "straight", "out": "double",
  "sets": { "type": "firstTo", "count": 3 }, "legs": { "type": "firstTo", "count": 3 },
  "finalSet": { "winBy": 1 },
  "bots": { "2": { "average": 60, "checkoutPercent": 30 } } }   // seat 2 is the computer

// task.prompt_json and task_answer.answer_json for mental.remaining
{ "scoreBefore": 341, "darts": ["T20", "S5", "T19"] }
{ "sum": 122, "remaining": 219 }

// the same for mental.checkout
{ "score": 96, "maxDarts": 3, "out": "double" }
{ "darts": ["T20", "D18"] }
```

## Evolving the schema

1. Every change is a new script `NNNN_name.sql`. Published scripts are never changed again; a checksum monitors this. It covers comments as well.
2. `PRAGMA user_version` contains the current version, `application_id` marks the file as a Darts-Master database.
3. Before every migration the app creates a copy in `backups/`. The script, the entry in `schema_migration` and the new version run in one transaction.
4. If the file is newer than the app, it is not opened and the user is asked to update.
5. Changes to a JSON format increase `mode_version`. The mode must be able to read all earlier versions.
6. Keys such as `play.x01` are never renamed or reused.

## Access rules

- For every connection: `foreign_keys = ON`, `journal_mode = DELETE`, `synchronous = FULL`, `secure_delete = ON`.
- A lock file (`darts.db.lock`) prevents two instances from opening the same file. It is left in place and does no harm after a crash, because the operating system releases the lock.
- Every dart and every answer is stored immediately.
- Every change to a profile, setting or session including its content sets `updated_at` and `updated_by`. Otherwise the sync would miss it.
- Statistics read via `v_participant`, not directly via `participant.profile_id`.
- Backups while running are created with SQLite's backup function, not by copying the file.

## Deletion

- **Deleting a profile** initially only sets `deleted_at`. The profile disappears from the selection and can be restored.
- **Deleting permanently** removes the profile's settings, darts and answers. In shared matches its seat becomes an unnamed guest so that the other players keep their matches. Sessions without another profile are deleted entirely. Both are recorded in `tombstone`. If a session of this profile arrives later, it is anonymised or discarded in the same way when it is imported.
- **Deleting a single entry of the history** removes the whole session for everyone who took part and records it in `tombstone`. Only closed sessions can be deleted. A sync passes the deletion on to the other devices.
- **Guests** are treated the same way when the match ends (D-10).

## Verified

`DartsMaster.Storage.Tests` checks migration, backup, resuming after a crash, removal of guest data, evaluations over 1001 matches and syncing. The sync tests include conflicts, merge cycles and sessions that arrive after a profile has been permanently deleted.
