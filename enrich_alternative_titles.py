"""
Dataset migration script (stub) for populating `alternative_titles` in dataset/paintings/*.json.

Context:
    `dataset/paintings/` is built reproducibly by `download_paintings.py` and enriched
    by `enrich_dataset.py`. This script represents the next migration step: adding 6
    curated, plausible Russian `alternative_titles` per artwork for harder title quizzes.

    Because `alternative_titles` are curated by AI subagents (using both dataset metadata
    and art-historical knowledge of each painting) rather than a live API call embedded in
    source code, `generate_alternative_titles_stub` is intentionally a stub.

Usage:
    # Export compact metadata batches (no images) for subagent curation:
    python enrich_alternative_titles.py --export-batches <output_dir> --batch-size 20

    # Apply a JSON mapping ({ "<id>": ["...", ...] } or [{"id": 1, "alternative_titles": [...]}]):
    python enrich_alternative_titles.py --apply <mapping.json>

    # Validate dataset/paintings/*.json alternative_titles:
    python enrich_alternative_titles.py --validate
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

BASE_DIR = Path(__file__).resolve().parent / "dataset" / "paintings"
DATASET_PATH = BASE_DIR

REQUIRED_ALTERNATIVES_COUNT = 6
MAX_OPTION_LENGTH = 100

BATCH_FIELDS = (
    "id",
    "title",
    "wiki_title",
    "author",
    "period",
    "creation_year",
    "genres",
    "depicts",
    "description",
)


def generate_alternative_titles_stub(item: dict) -> list[str]:
    """
    Stub representing AI-subagent curation of 6 plausible Russian alternative titles.

    When rebuilding the dataset from scratch without a pre-generated mapping file,
    invoke an AI subagent per batch with the painting's metadata (no image needed) and
    apply the output via `--apply <mapping.json>`.
    """
    raise NotImplementedError(
        f"Live subagent generation is not embedded in code (item id={item.get('id')}). "
        "Generate alternative_titles via subagents and pass --apply <mapping.json>."
    )


def load_dataset(path: Path = DATASET_PATH) -> list[dict]:
    if path.is_dir():
        items = [json.loads(p.read_text(encoding="utf-8")) for p in sorted(path.glob("*.json"))]
        items.sort(key=lambda x: x.get("id", 0))
        return items
    with path.open("r", encoding="utf-8") as f:
        return json.load(f)


def save_dataset(items: list[dict], path: Path = DATASET_PATH) -> None:
    if path.is_dir():
        for item in items:
            stem = Path(item["file"]).stem
            with (path / f"{stem}.json").open("w", encoding="utf-8") as f:
                json.dump(item, f, ensure_ascii=False, indent=2)
                f.write("\n")
        return
    with path.open("w", encoding="utf-8") as f:
        json.dump(items, f, ensure_ascii=False, indent=2)
        f.write("\n")


def export_batches(items: list[dict], output_dir: Path, batch_size: int) -> list[Path]:
    if batch_size <= 0:
        raise ValueError(f"batch_size must be positive, got {batch_size}")

    output_dir.mkdir(parents=True, exist_ok=True)
    written: list[Path] = []
    for start in range(0, len(items), batch_size):
        chunk = [
            {field: item.get(field) for field in BATCH_FIELDS}
            for item in items[start : start + batch_size]
        ]
        batch_idx = start // batch_size + 1
        out_path = output_dir / f"batch_{batch_idx:02d}.json"
        with out_path.open("w", encoding="utf-8") as f:
            json.dump(chunk, f, ensure_ascii=False, indent=2)
            f.write("\n")
        written.append(out_path)
    return written


def load_mapping(mapping_paths: list[Path]) -> dict[int, list[str]]:
    mapping: dict[int, list[str]] = {}
    for path in mapping_paths:
        with path.open("r", encoding="utf-8") as f:
            data = json.load(f)

        if isinstance(data, dict):
            for key, value in data.items():
                if not isinstance(value, list) or not all(isinstance(v, str) for v in value):
                    raise ValueError(f"Expected list of strings for id={key} in {path}")
                mapping[int(key)] = [v.strip() for v in value]
        elif isinstance(data, list):
            for entry in data:
                item_id = int(entry["id"])
                value = entry["alternative_titles"]
                if not isinstance(value, list) or not all(isinstance(v, str) for v in value):
                    raise ValueError(f"Expected list of strings for id={item_id} in {path}")
                mapping[item_id] = [v.strip() for v in value]
        else:
            raise ValueError(f"Unsupported mapping format in {path}")
    return mapping


def apply_mapping(items: list[dict], mapping: dict[int, list[str]]) -> int:
    dataset_ids = {int(item["id"]) for item in items}
    unknown_ids = sorted(set(mapping) - dataset_ids)
    if unknown_ids:
        print(f"WARNING: ignoring unknown dataset IDs in mapping: {unknown_ids}", file=sys.stderr)

    updated = 0
    for item in items:
        item_id = int(item["id"])
        if item_id in mapping:
            item["alternative_titles"] = list(mapping[item_id])
            updated += 1
        elif "alternative_titles" not in item:
            generate_alternative_titles_stub(item)
    return updated


def validate_items(items: list[dict], expected_count: int = REQUIRED_ALTERNATIVES_COUNT) -> list[str]:
    errors: list[str] = []
    for item in items:
        item_id = item.get("id")
        title = (item.get("title") or "").strip()
        wiki_title = (item.get("wiki_title") or "").strip()
        alts = item.get("alternative_titles")

        if not isinstance(alts, list):
            errors.append(f"id={item_id} ({title}): missing or non-list alternative_titles")
            continue

        if len(alts) != expected_count:
            errors.append(
                f"id={item_id} ({title}): expected {expected_count} alternative_titles, got {len(alts)}"
            )

        seen: set[str] = set()
        forbidden = {t.casefold() for t in (title, wiki_title) if t}
        for idx, raw in enumerate(alts):
            if not isinstance(raw, str) or not raw.strip():
                errors.append(f"id={item_id}: alternative_titles[{idx}] is empty")
                continue
            val = raw.strip()
            if len(val) > MAX_OPTION_LENGTH:
                errors.append(
                    f"id={item_id}: alternative_titles[{idx}] exceeds {MAX_OPTION_LENGTH} chars ({len(val)})"
                )
            key = val.casefold()
            if key in forbidden:
                errors.append(
                    f"id={item_id}: alternative_titles[{idx}] '{val}' matches title/wiki_title"
                )
            if key in seen:
                errors.append(f"id={item_id}: duplicate alternative '{val}'")
            seen.add(key)

    return errors


def main() -> int:
    parser = argparse.ArgumentParser(description="Dataset migration for alternative_titles.")
    parser.add_argument("--dataset", type=Path, default=DATASET_PATH)
    parser.add_argument("--export-batches", type=Path, help="Export compact metadata batches to directory")
    parser.add_argument("--batch-size", type=int, default=20)
    parser.add_argument("--apply", type=Path, nargs="+", help="Apply one or more JSON mapping files")
    parser.add_argument("--validate", action="store_true", help="Validate alternative_titles in dataset directory")
    args = parser.parse_args()

    items = load_dataset(args.dataset)

    if args.export_batches:
        paths = export_batches(items, args.export_batches, args.batch_size)
        print(f"Exported {len(paths)} batches to {args.export_batches}")

    if args.apply:
        mapping = load_mapping(args.apply)
        updated = apply_mapping(items, mapping)
        save_dataset(items, args.dataset)
        print(f"Updated {updated} items in {args.dataset}")

    if args.validate:
        errors = validate_items(items)
        if errors:
            for err in errors:
                print(f"ERROR: {err}", file=sys.stderr)
            return 1
        print(f"OK: {len(items)} items validated with {REQUIRED_ALTERNATIVES_COUNT} alternative_titles each.")

    if not (args.export_batches or args.apply or args.validate):
        parser.print_help()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
