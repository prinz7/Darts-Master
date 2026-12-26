-- Darts-Master, schema version 1.
-- The migration runner executes this script in one transaction, records it in
-- schema_migration and sets PRAGMA user_version = 1.
-- Conventions: IDs = GUIDv7 as lower-case text, times = Unix milliseconds UTC.
-- updated_at/updated_by (device ID) decide which revision wins during a sync.
-- updated_at increases with every change: max(now, previous value + 1).

PRAGMA application_id = 1146246227; -- "DRTS"

CREATE TABLE schema_migration (
    version      INTEGER PRIMARY KEY,
    name         TEXT    NOT NULL,
    checksum     TEXT    NOT NULL,
    app_version  TEXT    NOT NULL,
    applied_at   INTEGER NOT NULL
) STRICT;

CREATE TABLE profile (
    id          TEXT    PRIMARY KEY,
    name        TEXT    NOT NULL CHECK (length(trim(name)) > 0), -- deliberately not unique
    created_at  INTEGER NOT NULL,
    updated_at  INTEGER NOT NULL,
    updated_by  TEXT    NOT NULL,
    deleted_at  INTEGER,                        -- trash, can be restored
    merged_into_id  TEXT REFERENCES profile(id) ON DELETE SET NULL, -- merged with another profile
    CHECK (merged_into_id IS NULL OR merged_into_id <> id)
) STRICT;

CREATE TABLE device (
    id               TEXT    PRIMARY KEY,
    name             TEXT    NOT NULL,
    platform         TEXT    NOT NULL,          -- 'linux', 'windows', 'android', ...
    last_profile_id  TEXT    REFERENCES profile(id) ON DELETE SET NULL,
    token_hash       TEXT,                      -- paired clients only
    created_at       INTEGER NOT NULL,
    last_seen_at     INTEGER NOT NULL,
    last_sync_at     INTEGER                    -- last complete sync with this device
) STRICT;

CREATE TABLE setting (
    scope       TEXT    NOT NULL CHECK (scope IN ('global', 'profile', 'device')),
    scope_id    TEXT    NOT NULL DEFAULT '',    -- profile or device ID, empty for 'global'
    key         TEXT    NOT NULL,
    value_json  TEXT    NOT NULL CHECK (json_valid(value_json)),
    updated_at  INTEGER NOT NULL,
    updated_by  TEXT    NOT NULL,
    PRIMARY KEY (scope, scope_id, key),
    CHECK ((scope = 'global') = (scope_id = ''))
) STRICT, WITHOUT ROWID;

-- A session is one run in any mode: match, board training or mental training.
CREATE TABLE session (
    id            TEXT    PRIMARY KEY,
    category      TEXT    NOT NULL CHECK (category IN ('mental', 'board_training', 'match')),
    mode_key      TEXT    NOT NULL,             -- e.g. 'play.x01', never renamed
    mode_version  INTEGER NOT NULL,
    config_json   TEXT    NOT NULL CHECK (json_valid(config_json)),
    status        TEXT    NOT NULL CHECK (status IN ('active', 'finished', 'aborted')),
    device_id     TEXT    REFERENCES device(id) ON DELETE SET NULL,
    started_at    INTEGER NOT NULL,
    finished_at   INTEGER,
    updated_at    INTEGER NOT NULL,
    updated_by    TEXT    NOT NULL,
    CHECK ((status = 'active') = (finished_at IS NULL))
) STRICT;
CREATE INDEX ix_session_mode ON session(mode_key, started_at);

CREATE TABLE participant (
    id          TEXT    PRIMARY KEY,
    session_id  TEXT    NOT NULL REFERENCES session(id) ON DELETE CASCADE,
    seat        INTEGER NOT NULL CHECK (seat >= 1),
    kind        TEXT    NOT NULL CHECK (kind IN ('profile', 'guest', 'bot')), -- 'bot' = simulated opponent
    profile_id  TEXT    REFERENCES profile(id),
    guest_name  TEXT,                           -- cleared when the session is closed
    placement   INTEGER,                        -- 1 = won
    UNIQUE (session_id, seat),
    CHECK ((kind = 'profile') = (profile_id IS NOT NULL)),
    CHECK (kind = 'guest' OR guest_name IS NULL)
) STRICT;
CREATE INDEX ix_participant_profile ON participant(profile_id);

-- Board modes: leg > visit > dart. Training without legs has exactly one leg.
CREATE TABLE leg (
    id                      TEXT    PRIMARY KEY,
    session_id              TEXT    NOT NULL REFERENCES session(id) ON DELETE CASCADE,
    set_no                  INTEGER NOT NULL CHECK (set_no >= 1),
    leg_no                  INTEGER NOT NULL CHECK (leg_no >= 1),
    starter_participant_id  TEXT    NOT NULL REFERENCES participant(id),
    winner_participant_id   TEXT    REFERENCES participant(id),
    started_at              INTEGER NOT NULL,
    finished_at             INTEGER,
    UNIQUE (session_id, set_no, leg_no)
) STRICT;

CREATE TABLE visit (
    id              TEXT    PRIMARY KEY,
    leg_id          TEXT    NOT NULL REFERENCES leg(id) ON DELETE CASCADE,
    participant_id  TEXT    NOT NULL REFERENCES participant(id) ON DELETE CASCADE,
    visit_no        INTEGER NOT NULL CHECK (visit_no >= 1), -- per participant and leg
    score_before    INTEGER,                    -- remaining score, NULL in modes without one
    score_after     INTEGER,
    points          INTEGER NOT NULL DEFAULT 0, -- points scored, 0 on a bust
    is_bust         INTEGER NOT NULL DEFAULT 0 CHECK (is_bust IN (0, 1)),
    started_at      INTEGER NOT NULL,
    completed_at    INTEGER,                    -- NULL = visit in progress
    UNIQUE (leg_id, participant_id, visit_no)
) STRICT;
CREATE INDEX ix_visit_participant ON visit(participant_id);

CREATE TABLE dart (
    visit_id           TEXT    NOT NULL REFERENCES visit(id) ON DELETE CASCADE,
    dart_no            INTEGER NOT NULL CHECK (dart_no BETWEEN 1 AND 3),
    segment            INTEGER NOT NULL,        -- 0 = miss, 1-20, 25 = bull
    multiplier         INTEGER NOT NULL,        -- 0 = miss, 1, 2, 3
    target_segment     INTEGER,                 -- target in training
    target_multiplier  INTEGER,                 -- NULL = every ring counts
    checkout_attempt   INTEGER CHECK (checkout_attempt IN (0, 1)), -- NULL = derive automatically
    thrown_at          INTEGER NOT NULL,
    value              INTEGER GENERATED ALWAYS AS (segment * multiplier) VIRTUAL,
    PRIMARY KEY (visit_id, dart_no),
    CHECK ((segment = 0 AND multiplier = 0)
        OR (segment BETWEEN 1 AND 20 AND multiplier BETWEEN 1 AND 3)
        OR (segment = 25 AND multiplier BETWEEN 1 AND 2))
) STRICT, WITHOUT ROWID;

-- Mental training: one task, any number of answers until it is solved.
CREATE TABLE task (
    id              TEXT    PRIMARY KEY,
    session_id      TEXT    NOT NULL REFERENCES session(id) ON DELETE CASCADE,
    participant_id  TEXT    NOT NULL REFERENCES participant(id) ON DELETE CASCADE,
    task_no         INTEGER NOT NULL CHECK (task_no >= 1),
    prompt_json     TEXT    NOT NULL CHECK (json_valid(prompt_json)),
    outcome         TEXT    CHECK (outcome IN ('solved', 'skipped', 'timeout')), -- NULL = open
    shown_at        INTEGER NOT NULL,
    duration_ms     INTEGER,                    -- active time until the outcome, excluding pauses
    UNIQUE (participant_id, task_no)
) STRICT;
CREATE INDEX ix_task_session ON task(session_id);

CREATE TABLE task_answer (
    task_id      TEXT    NOT NULL REFERENCES task(id) ON DELETE CASCADE,
    answer_no    INTEGER NOT NULL CHECK (answer_no >= 1),
    answer_json  TEXT    NOT NULL CHECK (json_valid(answer_json)),
    is_correct   INTEGER NOT NULL CHECK (is_correct IN (0, 1)),
    elapsed_ms   INTEGER NOT NULL,              -- active time since the task was shown
    PRIMARY KEY (task_id, answer_no)
) STRICT, WITHOUT ROWID;

-- Permanently deleted records. Prevents a sync from bringing them back.
CREATE TABLE tombstone (
    entity      TEXT    NOT NULL CHECK (entity IN ('profile', 'session')),
    entity_id   TEXT    NOT NULL,
    deleted_at  INTEGER NOT NULL,
    deleted_by  TEXT    NOT NULL,
    PRIMARY KEY (entity, entity_id)
) STRICT, WITHOUT ROWID;

-- Participants with the profile their values are attributed to (takes merges into account).
CREATE VIEW v_participant AS
SELECT pa.*, coalesce(pr.merged_into_id, pr.id) AS effective_profile_id
FROM participant pa LEFT JOIN profile pr ON pr.id = pa.profile_id;
