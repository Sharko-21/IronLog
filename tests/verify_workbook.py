"""Independent, read-only reconciliation of the supplied diary against a prepared SQLite profile."""
import re
import sqlite3
import sys
from collections import Counter
from datetime import datetime
from pathlib import Path

from openpyxl import load_workbook


def reconcile(book_path, db_path):
    workbook = load_workbook(book_path, read_only=True, data_only=True, keep_links=False)
    expected = {}
    days = Counter()
    exercise = ""
    numeric = re.compile(r"(\d+(?:[.,]\d+)?)\s*[xх×*]\s*(\d+)\s*[xх×*]\s*(\d+)", re.I)
    weightless = re.compile(r"(\d+)\s*[xх×*]\s*(\d+)", re.I)
    for row_number, row in enumerate(workbook["Дневник тренировок"].values, 1):
        date, name, result = (list(row) + [None] * 3)[:3]
        if date is not None:
            date_key = date.date().isoformat() if isinstance(date, datetime) else None
            days[date_key] += 1
            exercise = ""
        if name:
            exercise = name.strip().casefold()
        raw = str(result or "").strip()
        match = numeric.fullmatch(raw)
        if match:
            expected[row_number] = (float(match[1].replace(",", ".")), int(match[2]), int(match[3]))
        elif exercise in {"пресс без блинов", "обратные скручивания на пресс"} and (pair := weightless.fullmatch(raw)):
            expected[row_number] = (None, int(pair[1]), int(pair[2]))
    workbook.close()
    with sqlite3.connect(Path(db_path).resolve().as_uri() + "?mode=ro", uri=True) as db:
        actual = {line: (kg, reps, count) for line, kg, reps, count in db.execute("""
            SELECT i.source_line, s.weight, s.reps, COUNT(*)
            FROM items i JOIN sets s ON i.id = s.item_id
            JOIN workouts w ON w.id = i.workout_id WHERE w.source_id IS NOT NULL
            GROUP BY i.source_line, s.weight, s.reps
        """)}
        different = sorted(i for i in expected.keys() | actual.keys() if expected.get(i) != actual.get(i))
        if different:
            raise ValueError(f"Расхождения в строках {different}")
        dates = dict(db.execute("SELECT day,count(*) FROM workouts WHERE source_id IS NOT NULL GROUP BY day"))
        if days != dates:
            raise ValueError("Различается количество исходных блоков по датам")
        if db.execute("PRAGMA integrity_check").fetchone()[0] != "ok" or list(db.execute("PRAGMA foreign_key_check")):
            raise ValueError("Нарушена целостность SQLite")
        if db.execute("SELECT exercise_id FROM items WHERE source_line=2046").fetchone() != (None,):
            raise ValueError("Для строки 2046 назначено неподтверждённое упражнение")
    print(f"Совпали {len(expected)} числовых строк, {sum(x[2] for x in expected.values())} подходов, "
          f"{sum(days.values())} блоков тренировок. Целостность и внешние ключи проверены.")


if __name__ == "__main__":
    reconcile(sys.argv[1], sys.argv[2])
