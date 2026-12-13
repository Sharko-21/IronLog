CREATE TABLE settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
CREATE TABLE exercises(
 id TEXT PRIMARY KEY, name TEXT NOT NULL, en TEXT NOT NULL DEFAULT '', muscle TEXT NOT NULL DEFAULT '',
 secondary TEXT NOT NULL DEFAULT '', equipment TEXT NOT NULL DEFAULT '', basis TEXT NOT NULL DEFAULT 'unknown',
 implements INTEGER CHECK(implements IN(1,2)), rep_basis TEXT NOT NULL DEFAULT 'unknown',
 technique TEXT NOT NULL DEFAULT '', mistakes TEXT NOT NULL DEFAULT '', alternatives TEXT NOT NULL DEFAULT '',
 archived INTEGER NOT NULL DEFAULT 0 CHECK(archived IN(0,1)));
CREATE TABLE aliases(name_key TEXT PRIMARY KEY, exercise_id TEXT NOT NULL REFERENCES exercises(id), original TEXT NOT NULL);
CREATE TABLE sources(id TEXT PRIMARY KEY, name TEXT NOT NULL, imported TEXT NOT NULL, original BLOB NOT NULL);
CREATE TABLE plans(id TEXT PRIMARY KEY, current_revision INTEGER NOT NULL, archived INTEGER NOT NULL DEFAULT 0);
CREATE TABLE plan_versions(plan_id TEXT NOT NULL REFERENCES plans(id),revision INTEGER NOT NULL,
 title TEXT NOT NULL, data TEXT NOT NULL, digest TEXT NOT NULL, created TEXT NOT NULL, PRIMARY KEY(plan_id,revision));
CREATE TABLE schedule(id TEXT PRIMARY KEY, plan_id TEXT NOT NULL, revision INTEGER NOT NULL, external_id TEXT NOT NULL,
 day TEXT NOT NULL, title TEXT NOT NULL, data TEXT NOT NULL, UNIQUE(plan_id,revision,external_id),
 FOREIGN KEY(plan_id,revision) REFERENCES plan_versions(plan_id,revision));
CREATE TABLE workouts(id TEXT PRIMARY KEY, day TEXT, title TEXT NOT NULL, state TEXT NOT NULL CHECK(state IN('history','active','done')),
 schedule_id TEXT UNIQUE REFERENCES schedule(id), started TEXT, finished TEXT, rest_until TEXT,
 notes TEXT NOT NULL DEFAULT '', feeling TEXT NOT NULL DEFAULT '', difficulty INTEGER CHECK(difficulty BETWEEN 1 AND 10),
 source_id TEXT REFERENCES sources(id), source_slot TEXT UNIQUE, source_digest TEXT);
CREATE UNIQUE INDEX one_active ON workouts(state) WHERE state='active';
CREATE INDEX workouts_day ON workouts(day);
CREATE TABLE items(id TEXT PRIMARY KEY, workout_id TEXT NOT NULL REFERENCES workouts(id) ON DELETE CASCADE,
 pos INTEGER NOT NULL, exercise_id TEXT REFERENCES exercises(id), label TEXT NOT NULL DEFAULT '', notes TEXT NOT NULL DEFAULT '',
 raw_result TEXT NOT NULL DEFAULT '', source_line INTEGER, duration_min REAL, target TEXT, skipped INTEGER NOT NULL DEFAULT 0,
 UNIQUE(workout_id,pos));
CREATE TABLE sets(id TEXT PRIMARY KEY, item_id TEXT NOT NULL REFERENCES items(id) ON DELETE CASCADE, pos INTEGER NOT NULL,
 weight REAL CHECK(weight BETWEEN 0 AND 2000), reps INTEGER CHECK(reps BETWEEN 0 AND 10000), rir REAL CHECK(rir BETWEEN 0 AND 10),
 warmup INTEGER NOT NULL CHECK(warmup IN(0,1)), basis TEXT NOT NULL, implements INTEGER CHECK(implements IN(1,2)),
 rep_basis TEXT NOT NULL, UNIQUE(item_id,pos));
CREATE TABLE import_lines(source_id TEXT NOT NULL REFERENCES sources(id), line INTEGER NOT NULL, workout_id TEXT REFERENCES workouts(id),
 original TEXT NOT NULL, PRIMARY KEY(source_id,line));
CREATE TABLE measurements(id TEXT PRIMARY KEY, day TEXT NOT NULL, kind TEXT NOT NULL, value REAL NOT NULL, unit TEXT NOT NULL, notes TEXT NOT NULL DEFAULT '');
CREATE INDEX measurement_day ON measurements(day);
CREATE TABLE media(id TEXT PRIMARY KEY, exercise_id TEXT REFERENCES exercises(id), day TEXT, name TEXT NOT NULL,
 extension TEXT NOT NULL, attribution TEXT NOT NULL, data BLOB NOT NULL, CHECK ((exercise_id IS NULL) != (day IS NULL)));
PRAGMA application_id=1229737031;
PRAGMA user_version=1;
