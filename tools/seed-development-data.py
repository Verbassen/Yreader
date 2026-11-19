"""Create a consistent development-data snapshot; never modify the source or overwrite a destination."""
import argparse
import json
from pathlib import Path
import shutil
import sqlite3
import stat
from contextlib import closing

parser = argparse.ArgumentParser()
parser.add_argument("--source", required=True, type=Path)
parser.add_argument("--destination", required=True, type=Path)
args = parser.parse_args()
workspace = Path(__file__).resolve().parents[1]
source = args.source.resolve(strict=True)
destination = args.destination.resolve()
assert source.is_relative_to(workspace) and destination.is_relative_to(workspace)
assert source != destination and not destination.is_relative_to(source) and not source.is_relative_to(destination)
assert not destination.exists(), "Snapshot destination already exists"
settings = source / "settings.json"
if settings.exists():
    json.loads(settings.read_text(encoding="utf-8-sig"))
files = list(source.rglob("*"))
for path in files:
    if getattr(path.lstat(), "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT:
        raise RuntimeError("A nested directory link needs explicit handling: " + str(path))
destination.mkdir(parents=True)
excluded = {"yreader.db", "yreader.db-wal", "yreader.db-shm"}
for path in files:
    relative = path.relative_to(source)
    target = destination / relative
    if path.is_dir():
        target.mkdir(parents=True, exist_ok=True)
    elif relative.as_posix() not in excluded:
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(path, target)
counts = {}
if (source / "yreader.db").exists():
    # The SQLite backup API includes committed WAL data and does not depend on copying sidecars mid-write.
    with closing(sqlite3.connect((source / "yreader.db").as_uri() + "?mode=ro", uri=True)) as original:
        with closing(sqlite3.connect(destination / "yreader.db")) as snapshot:
            original.backup(snapshot)
            assert snapshot.execute("PRAGMA integrity_check").fetchone() == ("ok",)
            tables = {row[0] for row in snapshot.execute("SELECT name FROM sqlite_master WHERE type='table'")}
            for table in ("Books", "ReadingStates", "Bookmarks"):
                if table in tables:
                    counts[table] = snapshot.execute(f'SELECT COUNT(*) FROM "{table}"').fetchone()[0]
            assert original.execute("PRAGMA user_version").fetchone() == snapshot.execute("PRAGMA user_version").fetchone()
            snapshot.commit()
if settings.exists():
    assert settings.read_bytes() == (destination / "settings.json").read_bytes()
print(json.dumps({"snapshot": "verified", "counts": counts, "settingsPreserved": settings.exists()}, ensure_ascii=False))
