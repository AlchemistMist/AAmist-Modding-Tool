"""Build a reviewable holdables tree from the weapon collection CSVs. Author: AAmistAI."""
import argparse
import collections
import csv
import hashlib
import html
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import tempfile
import unicodedata
import xml.etree.ElementTree as ET

from equipment_binary_materials import material_fields, rewrite_materials

MODELS = {".cgf", ".cga", ".chr", ".cdf"}
BINARY = MODELS - {".cdf"}
ASSETS = MODELS | {".mtl", ".dds", ".tif", ".tiff", ".tga", ".png", ".bmp", ".cal", ".bonelodxml",
                   ".caf", ".anm", ".anim", ".skin", ".chrparams"}
MARKER = re.compile(r"new[ _-]*row", re.I)
XML_REF = re.compile(rb'(?<![\w:.-])(File|Binding|Material|MaterialName|Mesh|Filename|TexPath)(\s*=\s*)(["\x27])(.*?)\3', re.I)
LOD = re.compile(r"(.+?)(?:_lod\d+|\.lod\d+)$", re.I)
RESERVED = {"con", "prn", "aux", "nul", *(f"{p}{i}" for p in ("com", "lpt") for i in range(1, 10))}


def slug(value):
    cleaned = unicodedata.normalize("NFKD", value).encode("ascii", "ignore").decode().lower()
    result = re.sub(r"[^a-z0-9]+", "_", cleaned).strip("_")[:58].rstrip("_")
    return "" if result in RESERVED else result


def families(csv_dir):
    for file in sorted(csv_dir.glob("*.csv")):
        kind = slug(file.stem.rsplit(" - ", 1)[-1])
        if not kind:
            raise ValueError(f"Invalid type filename: {file}")
        with file.open(encoding="utf-8-sig", newline="") as stream:
            rows = csv.DictReader(stream)
            if not {"name", "model_name"}.issubset(rows.fieldnames or []):
                raise ValueError(f"Unexpected columns: {file}")
            groups, labels, entries = [], [], []

            def flush():
                if entries:
                    groups.append({"type": kind, "number": len(groups) + 1, "labels": list(dict.fromkeys(labels)),
                                   "rows": entries[:], "csv": file.name})
                labels.clear()
                entries.clear()

            for row in rows:
                title, model = ((row.get(key) or "").strip() for key in ("name", "model_name"))
                if MARKER.fullmatch(title) or MARKER.fullmatch(model):
                    flush()
                elif model and model != "-":
                    entries.append({"model": model, "line": rows.line_num})
                elif not model and title and title != "-":
                    labels.append(title)
            flush()
        used = set()
        hints = collections.defaultdict(set)
        sidecar = file.with_suffix(".usda")
        if sidecar.exists():
            for name, path in re.findall(r'def Xform "([^"]+)"\s*\{[^{}]*?references\s*=\s*@(?:\.\./)*game/([^@]+)@',
                                        sidecar.read_text(encoding="utf-8-sig"), re.S | re.I):
                hints[name.casefold()].add(PurePosixPath(path).with_suffix("").as_posix().casefold())
                hints[PurePosixPath(path).stem.casefold()].add(PurePosixPath(path).with_suffix("").as_posix().casefold())
        for group in groups:
            label = group["labels"][-1] if group["labels"] else ""
            folder = slug(label)
            group["needs_name"] = not folder
            group["label"] = label
            folder = folder or f"unnamed_{group['number']:02}"
            if folder in used:
                group["repeated_label"] = True
                folder += f"_{group['number']:02}"
            while folder in used:
                folder += "_"
            used.add(folder)
            group["folder"] = f"{kind}/{folder}"
            yield group, hints


def asset_index(root):
    files, models = {}, collections.defaultdict(list)
    objects = root / "objects"
    for directory, dirs, names in os.walk(objects):
        path = Path(directory)
        dirs[:] = [name for name in dirs if name != "holdables" and not name.startswith(".") and
                   not (path / name).is_symlink() and not (path / name).is_junction()]
        for name in names:
            file = path / name
            if file.suffix.lower() not in ASSETS or file.is_symlink():
                continue
            relative = file.relative_to(root).as_posix()
            files[relative.casefold()] = relative
            if file.suffix.lower() in MODELS:
                models[file.stem.casefold()].append(relative)
    return files, models


def select(entries, hint, models):
    name = PurePosixPath(entries["model"].replace("\\", "/")).name
    stem = Path(name).stem if Path(name).suffix.lower() in MODELS else name
    choices = models.get(stem.casefold(), [])
    if not choices:
        return [], "not present in local game objects"
    hinted = [p for p in choices if PurePosixPath(p).with_suffix("").as_posix().casefold() in hint[stem.casefold()]]
    if hinted and len({str(PurePosixPath(p).parent).casefold() for p in hinted}) == 1:
        return hinted, None
    preferred = [p for p in choices if p.casefold().startswith("objects/item/")]
    choices = preferred or choices
    if len({str(PurePosixPath(p).parent).casefold() for p in choices}) == 1:
        return choices, None
    return [], "ambiguous: " + "; ".join(sorted(choices))


def normalize_path(value):
    return value.strip().replace("\\", "/")


def resolve(root, files, owner, value, expect=None):
    value = normalize_path(value)
    while value.startswith("./"):
        value = value[2:]
    if value.lower().startswith("game/"):
        value = value[5:]
    if not value or value.startswith("/") or ":" in value or value.startswith("$"):
        return None
    variants = (value, value + expect) if expect and not value.lower().endswith(expect) else (value,)
    for variant in variants:
        # A root-relative prefix must never accidentally resolve beside the owner.
        if variant.split("/")[0].lower() in {"objects", "textures", "materials", "animations", "effects"}:
            candidates = [variant]
        else:
            candidates = [f"{PurePosixPath(owner).parent}/{variant}", variant]
        for raw in candidates:
            parts = []
            for part in raw.split("/"):
                if part == "..":
                    if not parts:
                        break
                    parts.pop()
                elif part not in {"", "."}:
                    parts.append(part)
            else:
                key = "/".join(parts)
                found = files.get(key.casefold())
                if found:
                    return found
                if (root / key).is_file():
                    return key
    return None


def xml_value(name, value, ext):
    fmt = name.lower()
    value = normalize_path(value)
    if fmt in {"material", "materialname"} and ext == ".cdf":
        return value, ".mtl"
    suffix = PurePosixPath(value).suffix.lower()
    if suffix in ASSETS or (fmt in {"file", "filename", "texpath"} and ext == ".mtl" and "/" in value):
        return value, None
    return None


def reference_attribs(raw, ext):
    for token in XML_REF.finditer(raw):
        field = token[1].decode("ascii")
        value = html.unescape(token[4].decode("utf-8", errors="surrogateescape"))
        if spec := xml_value(field, value, ext):
            yield token, value, spec


def binary_references(raw):
    for _, old in material_fields(raw):
        # Names in the material table can be shader slot names rather than paths.
        if old and not old.startswith("$"):
            yield old


def choose_active_companions(root, selected, stem):
    parent = (root / selected[0]).parent
    if parent.name.casefold() == stem.casefold():
        # In a per-model bundle include the loose supporting files, but not USD previews.
        return [p.relative_to(root).as_posix() for p in parent.iterdir()
                if p.is_file() and not p.is_symlink() and p.suffix.lower() in ASSETS]
    # Shared folders may contain hundreds of unrelated files.
    return [p.relative_to(root).as_posix() for p in parent.iterdir()
            if p.is_file() and not p.is_symlink() and p.suffix.lower() in ASSETS and
            (p.stem.casefold() == stem.casefold() or (p.suffix.lower() not in MODELS and
             p.stem.casefold().startswith(stem.casefold() + "_")) or
             ((lod := LOD.fullmatch(p.stem)) and lod[1].casefold() == stem.casefold()))]


def assign(root, group, hint, files, models):
    warnings = group["warnings"] = []
    sources, names = {}, {}

    def add(ref, needed=False):
        if ref.casefold() in sources:
            return
        leaf = PurePosixPath(ref).name
        old = names.get(leaf.casefold())
        if old:
            same = False
            if (root / old).stat().st_size == (root / ref).stat().st_size:
                with (root / old).open("rb") as first, (root / ref).open("rb") as second:
                    same = hashlib.file_digest(first, "sha256").digest() == hashlib.file_digest(second, "sha256").digest()
            if same and Path(ref).suffix.lower() not in MODELS | {".mtl", ".cal"}:
                sources[ref.casefold()] = (ref, PurePosixPath(old).name, False)
            else:
                warnings.append(["filename collision, original retained", ref, old])
                if needed:
                    return False
            return
        sources[ref.casefold()] = (ref, leaf, True)
        names[leaf.casefold()] = ref
        return True

    # Reserve all primary model filenames before assigning any related files.
    selected_rows = []
    for row in group["rows"]:
        selected, issue = select(row, hint, models)
        row["sources"] = selected
        if issue:
            row["issue"] = issue
            continue
        for ref in selected:
            if add(ref, needed=True) is False:
                row.setdefault("held_sources", []).append(ref)
        selected_rows.append(selected)
    companions = set()
    for selected in selected_rows:
        stem = PurePosixPath(selected[0]).stem
        companions.update(choose_active_companions(root, selected, stem))
    def companion_order(ref):
        p = PurePosixPath(ref)
        stem, folder = p.stem.casefold(), p.parent.name.casefold()
        return (not (stem == folder or stem.startswith((folder + "_", folder + ".lod"))), ref.casefold())
    for ref in sorted(companions, key=companion_order):
        add(ref)

    # Bring in references to other item folders when the basename fits in this
    # family. Shared world materials, textures and animations stay in place.
    pending = collections.deque(ref for ref, _, write in sources.values() if write)
    checked = set()
    while pending:
        source = pending.popleft()
        if source.casefold() in checked:
            continue
        checked.add(source.casefold())
        ext = PurePosixPath(source).suffix.lower()
        if ext not in MODELS | {".mtl"}:
            continue
        raw = (root / source).read_bytes()
        if ext in BINARY:
            try:
                refs = [(old, ".mtl") for old in binary_references(raw)]
            except (ValueError, UnicodeError):
                continue  # The rewrite pass reports unsupported layouts.
        else:
            refs = [spec for _, _, spec in reference_attribs(raw, ext)]
        for value, expect in refs:
            dependency = resolve(root, files, source, value, expect)
            if dependency and dependency.casefold().startswith("objects/item/") and add(dependency):
                pending.append(dependency)

    # Cross-family dependencies that cannot fit a flat directory retain a valid legacy target.
    prefix = f"objects/holdables/{group['folder']}/"
    destinations = {key: prefix + leaf for key, (ref, leaf, write) in sources.items()}
    group["asset_paths"] = {ref: destinations[key] for key, (ref, leaf, write) in sources.items()}
    return sources, destinations


def rewrite(root, files, source, raw, destinations, group):
    ext = PurePosixPath(source).suffix.lower()
    if ext not in BINARY | {".cdf", ".mtl"}:
        return raw, 0
    warnings = group["warnings"]

    def target(value, expect=None, *, binary=False):
        old = resolve(root, files, source, value, expect)
        if old is None:
            if not value.startswith("$") and ("/" in normalize_path(value) or not binary):
                warnings.append(["pre-existing missing reference", source, value])
            return None
        new = destinations.get(old.casefold())
        if new is None:
            # If the old path was relative to its source file, preserve its target explicitly.
            clean = normalize_path(value).lower().removeprefix("game/")
            if clean.startswith(("objects/", "textures/", "materials/", "animations/", "effects/")):
                return None
            new = old
        if expect and not normalize_path(value).lower().endswith(expect):
            new = str(PurePosixPath(new).with_suffix(""))
        if binary:
            # Preserve local/bare names when their material stays beside the copied mesh.
            if "/" not in normalize_path(value) and old.casefold() in destinations:
                return None
            if len(new.encode("utf-8")) > 127:
                warnings.append(["binary reference too long, original retained", source, new])
                if old.casefold() in destinations:
                    fallback = old if normalize_path(value).lower().endswith(".mtl") else str(PurePosixPath(old).with_suffix(""))
                    if len(fallback.encode("utf-8")) <= 127:
                        return fallback
                return None
            return new
        return ("game/" if normalize_path(value).lower().startswith("game/") else "") + new

    if ext in BINARY:
        try:
            pairs = {old: new for old in binary_references(raw) if (new := target(old, ".mtl", binary=True))}
            output, changes = rewrite_materials(raw, pairs)
            return output, len(changes)
        except (ValueError, UnicodeError) as error:
            warnings.append(["unsupported binary material layout", source, str(error)])
            return raw, 0

    chunks, start, count = [], 0, 0
    for token, value, (path, expect) in reference_attribs(raw, ext):
        if new := target(path, expect):
            if new == value:
                continue
            chunks.extend((raw[start:token.start(4)], html.escape(new, quote=True).encode("utf-8")))
            start = token.end(4)
            count += 1
    if not count:
        return raw, 0
    output = b"".join(chunks + [raw[start:]])
    # Rename path attributes only and reject a rewrite that breaks valid XML.
    try:
        before = ET.fromstring(raw)
    except ET.ParseError:
        warnings.append(["pre-existing malformed XML, copy unchanged", source, ""])
        return raw, 0
    assert ET.fromstring(output).tag == before.tag
    return output, count


def run(root, csv_dir, report, apply=False):
    output = root / "objects" / "holdables"
    if output.exists():
        raise FileExistsError(f"Will not replace existing destination: {output}")
    files, models = asset_index(root)
    groups = list(families(csv_dir))
    if not groups:
        raise ValueError("No families found")
    if len({g["folder"].casefold() for g, _ in groups}) != len(groups):
        raise ValueError("Duplicate type/family destination")
    summary = collections.Counter()
    changes = collections.Counter()
    stage = Path(tempfile.mkdtemp(prefix=".holdables-stage-", dir=output.parent)) if apply else None
    try:
        for group, hints in groups:
            sources, destinations = assign(root, group, hints, files, models)
            summary["families"] += 1
            summary["needs_name"] += group["needs_name"]
            summary["numbered_duplicate_labels"] += group.get("repeated_label", False)
            summary["model_rows"] += len(group["rows"])
            summary["unresolved_rows"] += sum("issue" in row for row in group["rows"])
            summary["held_model_rows"] += sum("held_sources" in row for row in group["rows"])
            summary["empty_families"] += not sources
            family_dir = stage / group["folder"] if stage else None
            if family_dir:
                family_dir.mkdir(parents=True)
            for source, leaf, write in sources.values():
                if not write:
                    continue
                summary["files"] += 1
                origin = root / source
                suffix = origin.suffix.lower()
                if suffix in BINARY | {".mtl", ".cdf"}:
                    raw = origin.read_bytes()
                    content, count = rewrite(root, files, source, raw, destinations, group)
                    if count:
                        changes[suffix + " files"] += 1
                        changes[suffix + " references"] += count
                    if family_dir:
                        (family_dir / leaf).write_bytes(content)
                elif family_dir:
                    shutil.copy2(origin, family_dir / leaf)
            group["warnings"] = list(dict.fromkeys(tuple(w) for w in group["warnings"]))
        result = {"types": len({g["type"] for g, _ in groups}), "summary": dict(summary), "rewrites": dict(changes),
                  "source_policy": "copy; legacy paths retained", "families": [g for g, _ in groups]}
        if stage:
            if sum(1 for p in stage.glob("*/*/*") if p.is_file()) != summary["files"]:
                raise ValueError("Staged file count does not match the plan")
            for group, _ in groups:
                for relative in group["asset_paths"].values():
                    if not (stage / relative.removeprefix("objects/holdables/")).is_file():
                        raise ValueError("Missing staged asset: " + relative)
        report.parent.mkdir(parents=True, exist_ok=True)
        report.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        if stage:
            stage.rename(output)
        print(json.dumps({k: result[k] for k in ("types", "summary", "rewrites")}, indent=2))
    finally:
        if stage and stage.exists():
            if stage.resolve().parent != output.parent.resolve() or not stage.name.startswith(".holdables-stage-"):
                raise RuntimeError(f"Unexpected staging path: {stage}")
            shutil.rmtree(stage)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game", type=Path, required=True)
    parser.add_argument("--csv-dir", type=Path, required=True)
    parser.add_argument("--report", type=Path, required=True)
    parser.add_argument("--apply", action="store_true")
    options = parser.parse_args()
    run(options.game.resolve(), options.csv_dir.resolve(), options.report.resolve(), options.apply)


if __name__ == "__main__":
    main()
