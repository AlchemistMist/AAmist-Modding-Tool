"""Plan or install loose wearable and holdable assets. Author: AAmistAI."""

import argparse
from collections import Counter, defaultdict, deque
from contextlib import closing
import csv
from datetime import datetime
from functools import lru_cache
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import posixpath
import re
import shutil
import sqlite3
import tempfile
import xml.etree.ElementTree as ET

from equipment_binary_materials import material_fields


MANAGED = ("objects/characters/wearables", "objects/holdables")
MODELS = {".cdf", ".chr", ".cgf", ".cga", ".skin"}
IMAGES = {".dds", ".tif", ".tiff", ".tga", ".png", ".bmp"}
RUNTIME = MODELS | {".mtl", ".cal", ".bonelodxml", ".chrparams", ".caf", ".anm",
                    ".anim", ".animevents", ".lmg"} | IMAGES
STREAM = re.compile(r"\.dds\.\d+a?$", re.I)
FAMILY_SUFFIX = re.compile(r"(?:(?:_lod|\.lod)\d+|_picking)+$", re.I)
ROOTS = {"objects", "textures", "materials", "animations", "effects"}
REPO = Path(__file__).resolve().parents[1]
TEST = Path(r"E:\_Mist_Builds\Test_Build")


def managed(key):
    return next((p for p in MANAGED if key.startswith(p + "/")), "")


def excluded_link(path):
    return path.is_symlink() or path.is_junction()


def inventory(root):
    files = {}

    def scan(directory):
        with os.scandir(directory) as entries:
            for entry in entries:
                if entry.is_symlink() or entry.is_junction():
                    continue
                if entry.is_dir(follow_symlinks=False):
                    if not entry.name.startswith("."):
                        scan(entry.path)
                    continue
                if (PurePosixPath(entry.name).suffix.lower() not in RUNTIME
                        and not STREAM.search(entry.name)):
                    continue
                if not entry.is_file(follow_symlinks=False):
                    continue
                rel = Path(entry.path).relative_to(root).as_posix()
                key = rel.casefold()
                if key in files:
                    raise ValueError(f"Case collision in {root}: {files[key]} and {rel}")
                files[key] = rel

    for folder in sorted(ROOTS):
        start = root / folder
        if excluded_link(start):
            raise ValueError(f"Linked asset directory: {start}")
        if start.exists():
            scan(start)
    return files


def reference_keys(raw, owner="", kind="", model=""):
    value = raw.strip().replace("\\", "/")
    if not value or value.startswith(("$", "/")) or ":" in value:
        return
    if kind == "material" and not value.casefold().endswith(".mtl"):
        value += ".mtl"
    lower = value.casefold()
    if lower.startswith("game/"):
        candidates = [value[5:]]
    elif lower.split("/")[0] in ROOTS:
        candidates = [value]
    else:
        candidates = [posixpath.join(posixpath.dirname(p), value)
                      for p in (owner, model) if p]
        candidates.append(value)
    for candidate in dict.fromkeys(candidates):
        candidate = posixpath.normpath(candidate).casefold()
        if candidate.split("/")[0] not in ROOTS:
            continue
        if kind == "texture" and PurePosixPath(candidate).suffix in IMAGES - {".dds"}:
            yield str(PurePosixPath(candidate).with_suffix(".dds"))
        yield candidate


def dependencies(source, target, files, installed, seeds):
    union = files.keys() | installed.keys()
    families = defaultdict(list)
    texture_parts = defaultdict(list)
    for key in sorted(union):
        path = PurePosixPath(key)
        if path.suffix in RUNTIME - IMAGES:
            families[(str(path.parent), FAMILY_SUFFIX.sub("", path.stem))].append(key)
        if match := STREAM.search(key):
            texture_parts[key[:match.start()] + ".dds"].append(key)

    def resolve(raw, owner, kind, model=""):
        return next((key for key in reference_keys(raw, owner, kind, model) if key in union), None)

    reasons = dict.fromkeys(seeds, ("managed folder", ""))
    queue = deque(seeds)
    issues = set()

    def add(key, owner, kind):
        if key not in reasons:
            reasons[key] = (kind, owner)
            queue.append(key)

    def follow(raw, owner, kind, model="", optional=False):
        if not raw or raw.startswith("$"):
            return None
        key = resolve(raw, owner, kind, model)
        if key:
            add(key, owner, kind)
        elif not optional:
            issues.add((owner, kind, raw))
        return key

    while queue:
        key = queue.popleft()
        rel = PurePosixPath(key)
        suffix = rel.suffix
        file = source / files[key] if key in files else target / installed[key]
        if suffix == ".dds":
            for part in texture_parts[key]:
                add(part, key, "streamed texture")
        if suffix in MODELS:
            for companion in families[(str(rel.parent), FAMILY_SUFFIX.sub("", rel.stem))]:
                add(companion, key, "model companion")
        if suffix in MODELS - {".cdf"}:
            try:
                for _, raw in material_fields(file.read_bytes()):
                    # Bare shader names are not necessarily separate material files.
                    follow(raw, key, "material", optional=not (
                        "/" in raw or "\\" in raw or raw.casefold().endswith(".mtl")))
            except (ValueError, UnicodeError) as error:
                issues.add((key, "binary material scan", str(error)))
        if suffix not in {".cdf", ".mtl"}:
            continue
        data = file.read_bytes()
        try:
            start, end = data.find(b"<"), data.rfind(b">")
            tree = ET.fromstring(data[start:end + 1].decode("utf-8-sig").replace("\ufeff", ""))
        except (ValueError, ET.ParseError) as error:
            issues.add((key, "XML scan", str(error)))
            continue
        for node in tree.iter():
            tag = node.tag.rsplit("}", 1)[-1].casefold()
            attrs = {name.rsplit("}", 1)[-1].casefold(): value.strip()
                     for name, value in node.attrib.items()}
            if suffix == ".cdf" and tag in {"model", "attachment"}:
                raw = attrs.get("file" if tag == "model" else "binding", "")
                model = None
                if tag == "model" or (attrs.get("attachmenttype", "").casefold() != "effect"
                                      and (PurePosixPath(raw).suffix.casefold() in MODELS
                                           or "/" in raw or "\\" in raw)):
                    model = follow(raw, key, "model")
                follow(attrs.get("material", ""), key, "material", model or "")
            if suffix == ".mtl" and tag == "texture":
                follow(attrs.get("file", ""), key, "texture")
            if suffix == ".mtl" and tag == "material":
                raw = attrs.get("name", "")
                if ("/" in raw or "\\" in raw) and not any(char.isspace() for char in raw):
                    follow(raw, key, "material")
    return reasons, sorted(issues)


def compact(path):
    with closing(sqlite3.connect(path.resolve().as_uri() + "?mode=ro", uri=True)) as db:
        return dict(db.execute("SELECT id, path FROM item_assets WHERE path IS NOT NULL"))


def holdable_origins(path, files):
    origins = defaultdict(set)
    if path is not None:
        manifest = json.loads(path.read_text(encoding="utf-8-sig"))
        for family in manifest["families"]:
            for old, new in family["asset_paths"].items():
                old_key, new_key = next(reference_keys(old), ""), next(reference_keys(new), "")
                if old_key != new_key and managed(new_key) == MANAGED[1] and new_key in files:
                    origins[old_key].add(new_key)
    return origins


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def write_csv(path, fields, rows):
    with path.open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow(fields)
        writer.writerows(rows)


def safe_destination(root, relative):
    result = root
    for part in PurePosixPath(relative).parts:
        result = result / part
        if excluded_link(result):
            raise ValueError(f"Linked target path: {result}")
        if result != root / relative and result.exists() and not result.is_dir():
            raise ValueError(f"Target parent is not a directory: {result}")
    if result.exists() and not result.is_file():
        raise ValueError(f"Target is not a file: {result}")
    return result


def apply_plan(source, target, report, changes):
    for src, dest, old, expected in changes:
        destination = safe_destination(target, dest)
        if (digest(destination) if destination.is_file() else "") != old:
            raise ValueError(f"Target changed since planning: {destination}")
    for src, dest, old, expected in changes:
        destination = safe_destination(target, dest)
        if old:
            backup = report / "backup" / dest
            backup.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(destination, backup)
        destination.parent.mkdir(parents=True, exist_ok=True)
        with tempfile.NamedTemporaryFile(dir=destination.parent, delete=False) as temp:
            stage = Path(temp.name)
        try:
            shutil.copy2(source / src, stage)
            if digest(stage) != expected:
                raise ValueError(f"Source changed since planning: {src}")
            os.replace(stage, destination)
        finally:
            stage.unlink(missing_ok=True)


def run(args):
    source, target, reports = (p.resolve() for p in (args.source, args.target, args.reports))
    for left, right in ((source, target), (source, reports), (target, reports)):
        if left.is_relative_to(right) or right.is_relative_to(left):
            raise ValueError(f"These paths must not overlap: {left}, {right}")
    if not (target / "objects").is_dir() or any(not (source / p).is_dir() for p in MANAGED):
        raise ValueError("Expected source wearable and holdable folders and a client objects folder")
    print("Reading Compact references and indexing the loose assets...", flush=True)
    before, after = compact(args.client_db or target / "db/compact.sqlite3"), compact(args.mist_db)
    files, installed = inventory(source), inventory(target)
    manifest = args.holdable_manifest
    default_manifest = source.parent / "artifacts/holdables/build-manifest.json"
    if manifest is None and default_manifest.is_file():
        manifest = default_manifest
    origins = holdable_origins(manifest, files)
    seeds = sorted(key for key in files if managed(key))
    for prefix in MANAGED:
        if not any(managed(key) == prefix for key in seeds):
            raise ValueError(f"No runtime files found in {prefix}")
    report = reports / datetime.now().strftime("%Y%m%d-%H%M%S-%f")
    report.mkdir(parents=True)
    print(f"Reports: {report}", flush=True)
    print(f"Checking dependencies from {len(seeds):,} managed files...", flush=True)
    reasons, issues = dependencies(source, target, files, installed, seeds)
    print(f"Comparing {len(reasons):,} files with the client...", flush=True)
    counts, sizes = Counter(), Counter()
    changes, plan = [], []
    @lru_cache(maxsize=None)
    def model_stem(key):
        return FAMILY_SUFFIX.sub("", PurePosixPath(key).stem)
    for key, (reason, owner) in sorted(reasons.items()):
        src, dest = files.get(key), installed.get(key)
        size = 0
        if not src:
            action = "keep_client_dependency"
        else:
            size = (source / src).stat().st_size
            if dest and (target / dest).stat().st_size == size and digest(source / src) == digest(target / dest):
                action = "keep_identical"
            else:
                action = "replace" if dest else "add"
                actual = safe_destination(target, dest or src)
                old = digest(actual) if dest else ""
                if not dest and actual.exists():
                    raise ValueError(f"Unindexed target file: {actual}")
                changes.append((src, dest or src, old, digest(source / src) if args.apply else ""))
        scope = managed(key) or "shared dependency"
        counts[scope, action] += 1
        sizes[scope, action] += size
        plan.append((action, scope, dest or src, size, reason, owner))

    new_holdable_models = defaultdict(list)
    for key in seeds:
        if managed(key) == MANAGED[1] and PurePosixPath(key).suffix in MODELS:
            new_holdable_models[model_stem(key)].append(key)
    old_refs, new_refs = set(), set()
    db_rows = []
    db_counts = Counter()
    planned = reasons.keys() | installed.keys()
    for asset_id in sorted(before.keys() | after.keys()):
        old, new = before.get(asset_id, ""), after.get(asset_id, "")
        old_key = next(reference_keys(old), "")
        new_key = next(reference_keys(new), "")
        old_refs.add(old_key)
        new_refs.add(new_key)
        if not (managed(old_key) or managed(new_key) or old_key in origins or new_key in origins or
                any(key.startswith("objects/item/") and model_stem(key) in new_holdable_models
                    for key in (old_key, new_key))):
            continue
        status = ("new_id" if asset_id not in before else "client_only_id" if asset_id not in after
                  else "different_path" if old_key != new_key else "same_path")
        db_counts[status] += 1
        for label, key in (("client", old_key), ("mist", new_key)):
            if key and key not in planned:
                db_counts[f"{label}_path_missing_after_sync"] += 1
        db_rows.append((asset_id, status, old, new, old_key in planned, new_key in planned))

    cleanup = []
    for key, relative in sorted(installed.items()):
        exact = origins.get(key, ())
        matches = (new_holdable_models.get(model_stem(key), ()) if key.startswith("objects/item/")
                   and PurePosixPath(key).suffix in MODELS else ())
        basis = ("holdable build manifest" if exact else "model name only" if matches else
                 "client-only managed path" if managed(key) and key not in files else "")
        if not basis:
            continue
        protection = []
        if key in reasons:
            protection.append("planned dependency")
        if key in old_refs:
            protection.append("client item_assets")
        if key in new_refs:
            protection.append("Mist item_assets")
        cleanup.append(("keep_referenced" if protection else "review_only", relative, basis,
                        "; ".join(protection), "; ".join(sorted(exact or matches))))

    write_csv(report / "file-plan.csv", ("action", "scope", "path", "source_bytes", "reason", "required_by"), plan)
    write_csv(report / "dependency-issues.csv", ("consumer", "kind", "reference_or_error"), issues)
    write_csv(report / "compact-check.csv", ("item_asset_id", "status", "client_path", "mist_path",
                                             "client_path_after_sync", "mist_path_after_sync"), db_rows)
    write_csv(report / "cleanup-review.csv", ("action", "path", "basis", "protection", "new_holdable_paths"), cleanup)
    summary = {
        "mode": "apply" if args.apply else "dry-run",
        "source": str(source), "target": str(target),
        "holdable_manifest": str(manifest) if manifest else None,
        "files": [{"scope": scope, "action": action, "count": count,
                   "source_bytes": sizes[scope, action]} for (scope, action), count in sorted(counts.items())],
        "dependency_issues": dict(Counter(kind for _, kind, _ in issues)),
        "compact": dict(db_counts),
        "cleanup": dict(Counter(row[0] for row in cleanup)),
        "apply_state": "not_requested" if not args.apply else "blocked" if issues else "pending",
    }
    summary_path = report / "summary.json"
    def save_summary():
        summary_path.write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    save_summary()
    if args.apply:
        if issues:
            raise ValueError("Apply blocked by dependency issues. Review dependency-issues.csv.")
        try:
            apply_plan(source, target, report, changes)
        except (OSError, ValueError):
            summary["apply_state"] = "failed"
            save_summary()
            raise
        summary["apply_state"] = "complete"
        save_summary()
    print(f"{summary['mode']}: {len(changes):,} adds/replacements, {len(issues):,} dependency issues")
    return 1 if issues else 0


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=REPO / "game")
    parser.add_argument("--target", type=Path, default=TEST / "Client/game")
    parser.add_argument("--mist-db", type=Path, default=REPO / "MistBin/Mist_game_data/db/mist_compact.sqlite3")
    parser.add_argument("--client-db", type=Path, help="Defaults to the target game's db/compact.sqlite3")
    parser.add_argument("--holdable-manifest", type=Path, help="Optional legacy-to-new build manifest.")
    parser.add_argument("--reports", type=Path, default=TEST / "EquipmentSyncLogs")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--dry-run", action="store_true", help="Report only (default).")
    mode.add_argument("--apply", action="store_true", help="Add or replace only; never delete or edit the DB.")
    try:
        return run(parser.parse_args())
    except (OSError, ValueError, sqlite3.Error) as error:
        print(f"ERROR: {error}")
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
