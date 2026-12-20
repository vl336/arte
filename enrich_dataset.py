import json
import re
import time
from pathlib import Path
from typing import Optional
from urllib.parse import unquote, urlparse

import requests

BASE_DIR = Path(__file__).resolve().parent / "dataset" / "paintings"
DATASET_DIR = BASE_DIR

HEADERS = {
    "User-Agent": "ArteDatasetEnricher/1.0 (https://github.com/vl336/arte; educational project)"
}

# Fallback creation years for items whose Wikipedia/Wikidata entry is a series,
# artist page, or disambiguation without P571 on the linked entity.
FALLBACK_CREATION_YEARS: dict[tuple[str, str], int] = {
    ("Стога сена", "Клод Моне"): 1890,
    ("Маленькие попрошайки", "Вильям Бугро"): 1890,
    ("Девятый вал", "Иван Айвазовский"): 1850,
    ("Ночной дозор", "Рембрандт"): 1642,
    ("Девушка с жемчужной серёжкой", "Ян Вермеер"): 1665,
}

MOVEMENT_OVERRIDES: dict[str, str] = {
    "Etruscan school": "этрусская школа",
    "Neoclassical painting": "неоклассицизм",
}

GENRE_OVERRIDES: dict[str, str] = {
    "Arthurian painting": "артуровская живопись",
    "merry company": "бытовой жанр",
    "жанровая живопись": "бытовой жанр",
    "портретная живопись": "портрет",
    "Галантная сцена": "галантная сцена",
}

IGNORED_GENRES: set[str] = {
    "картина",
}

FALLBACK_GENRES: dict[tuple[str, str], list[str]] = {
    ("Вокзал Сен-Лазар", "Клод Моне"): ["городской пейзаж"],
    ("Стога сена", "Клод Моне"): ["пейзаж"],
    ("Ложа", "Пьер Огюст Ренуар"): ["бытовой жанр"],
    ("Спальня в Арле", "Винсент Ван Гог"): ["бытовой жанр"],
    ("Маленькие попрошайки", "Вильям Бугро"): ["бытовой жанр"],
    ("Девятый вал", "Иван Айвазовский"): ["маринистический жанр"],
    ("Грачи прилетели", "Алексей Саврасов"): ["пейзаж"],
    ("Крик", "Эдвард Мунк"): ["аллегория", "пейзаж"],
    ("Ночной дозор", "Рембрандт"): ["групповой портрет"],
    ("Девушка с жемчужной серёжкой", "Ян Вермеер"): ["портрет"],
    ("Качели", "Жан-Оноре Фрагонар"): ["галантная сцена", "бытовой жанр"],
}

IGNORED_COUNTRIES: set[str] = {
    "апатрид",
}

RETRYABLE_STATUS_CODES = (429, 500, 502, 503, 504)


def _get_with_retry(
    session: requests.Session,
    url: str,
    params: dict,
    max_retries: int = 5,
) -> requests.Response:
    for attempt in range(max_retries):
        try:
            resp = session.get(url, params=params, timeout=30)
            if resp.status_code in RETRYABLE_STATUS_CODES and attempt + 1 < max_retries:
                retry_after = resp.headers.get("Retry-After")
                wait = int(retry_after) if (retry_after and retry_after.isdigit()) else (4 * (attempt + 1))
                time.sleep(min(wait, 25))
                continue
            resp.raise_for_status()
            return resp
        except requests.RequestException:
            if attempt + 1 < max_retries:
                time.sleep(min(4 * (attempt + 1), 25))
                continue
            raise
    raise RuntimeError("Unreachable retry loop exit")


def extract_wiki_lang_and_title(wiki_url: str, fallback_title: Optional[str]) -> tuple[str, str]:
    parsed = urlparse(wiki_url)
    lang = parsed.netloc.split(".")[0] if parsed.netloc else "ru"
    path = parsed.path
    if "/wiki/" in path:
        title = unquote(path.split("/wiki/", 1)[1]).replace("_", " ")
    else:
        title = fallback_title or ""
    return lang, title


def fetch_wikibase_items(
    session: requests.Session,
    lang: str,
    titles: list[str],
) -> dict[str, str]:
    url = f"https://{lang}.wikipedia.org/w/api.php"
    unique_titles = list(dict.fromkeys(t for t in titles if t))
    mapping: dict[str, str] = {}
    for i in range(0, len(unique_titles), 50):
        batch = unique_titles[i : i + 50]
        resp = _get_with_retry(
            session,
            url,
            {
                "action": "query",
                "prop": "pageprops",
                "ppprop": "wikibase_item",
                "redirects": 1,
                "titles": "|".join(batch),
                "format": "json",
                "formatversion": 2,
            },
        )
        data = resp.json().get("query", {})
        norm_map = {n["from"]: n["to"] for n in data.get("normalized", [])}
        redir_map = {r["from"]: r["to"] for r in data.get("redirects", [])}

        page_qid = {}
        for page in data.get("pages", []):
            qid = page.get("pageprops", {}).get("wikibase_item")
            if qid:
                page_qid[page["title"]] = qid

        for orig in batch:
            t = norm_map.get(orig, orig)
            t = redir_map.get(t, t)
            if t in page_qid:
                mapping[orig] = page_qid[t]
        time.sleep(0.2)
    return mapping


def fetch_wikidata_entities(session: requests.Session, qids: list[str]) -> dict[str, dict]:
    entities: dict[str, dict] = {}
    unique_qids = sorted(set(q for q in qids if q))
    url = "https://www.wikidata.org/w/api.php"
    for i in range(0, len(unique_qids), 50):
        batch = unique_qids[i : i + 50]
        resp = _get_with_retry(
            session,
            url,
            {
                "action": "wbgetentities",
                "ids": "|".join(batch),
                "props": "claims|labels",
                "languages": "ru|en",
                "format": "json",
            },
        )
        entities.update(resp.json().get("entities", {}))
        time.sleep(0.2)
    return entities


def _parse_year_from_time_value(time_str: str) -> Optional[int]:
    m = re.match(r"^([+-]?\d+)-", time_str)
    return int(m.group(1)) if m else None


def _select_active_claims(entity: dict, prop: str) -> list[dict]:
    claims = [c for c in entity.get("claims", {}).get(prop, []) if c.get("rank") != "deprecated"]
    preferred = [c for c in claims if c.get("rank") == "preferred"]
    return preferred if preferred else claims


def _get_claim_years(entity: dict, prop: str) -> list[int]:
    years = []
    for claim in _select_active_claims(entity, prop):
        mainsnak = claim.get("mainsnak", {})
        if mainsnak.get("snaktype") != "value":
            continue
        datavalue = mainsnak.get("datavalue", {})
        if datavalue.get("type") == "time":
            y = _parse_year_from_time_value(datavalue["value"]["time"])
            if y is not None:
                years.append(y)
    return years


def _get_claim_qids(entity: dict, prop: str) -> list[str]:
    qids = []
    for claim in _select_active_claims(entity, prop):
        mainsnak = claim.get("mainsnak", {})
        if mainsnak.get("snaktype") != "value":
            continue
        datavalue = mainsnak.get("datavalue", {})
        if datavalue.get("type") == "wikibase-entityid":
            qid = datavalue["value"].get("id")
            if qid and qid not in qids:
                qids.append(qid)
    return qids


def _get_label(entity: dict) -> str:
    labels = entity.get("labels", {})
    if "ru" in labels:
        return labels["ru"]["value"]
    if "en" in labels:
        return labels["en"]["value"]
    return entity.get("id", "")


def _normalize_movements(raw_movements: list[str]) -> list[str]:
    result: list[str] = []
    seen_lower: set[str] = set()
    for m in raw_movements:
        mapped = MOVEMENT_OVERRIDES.get(m, m).strip()
        key = mapped.casefold()
        if mapped and key not in seen_lower:
            seen_lower.add(key)
            result.append(mapped)
    return result


def _normalize_countries(raw_countries: list[str]) -> list[str]:
    result: list[str] = []
    seen_lower: set[str] = set()
    for c in raw_countries:
        cleaned = c.strip()
        key = cleaned.casefold()
        if cleaned and key not in IGNORED_COUNTRIES and key not in seen_lower:
            seen_lower.add(key)
            result.append(cleaned)
    return result


def _normalize_genres(raw_genres: list[str]) -> list[str]:
    result: list[str] = []
    seen_lower: set[str] = set()
    for g in raw_genres:
        mapped = GENRE_OVERRIDES.get(g, g).strip()
        key = mapped.casefold()
        if mapped and key not in IGNORED_GENRES and key not in seen_lower:
            seen_lower.add(key)
            result.append(mapped)
    return result


def _normalize_depicts(raw_depicts: list[str]) -> list[str]:
    result: list[str] = []
    seen_lower: set[str] = set()
    for d in raw_depicts:
        cleaned = d.strip()
        if not cleaned or re.fullmatch(r"Q\d+", cleaned):
            continue
        key = cleaned.casefold()
        if key not in seen_lower:
            seen_lower.add(key)
            result.append(cleaned)
    return result


def enrich_items(items: list[dict]) -> list[dict]:
    """Enrich dataset items with Wikidata era, movement, country, genre, and depicts fields."""
    if not items:
        return items

    with requests.Session() as session:
        session.headers.update(HEADERS)

        by_lang: dict[str, list[str]] = {}
        item_wiki: dict[int, tuple[str, str]] = {}
        for item in items:
            wiki_url = item.get("wiki_url") or ""
            lang, title = extract_wiki_lang_and_title(wiki_url, item.get("wiki_title"))
            item_wiki[item["id"]] = (lang, title)
            if title:
                by_lang.setdefault(lang, []).append(title)

        wiki_qids: dict[tuple[str, str], str] = {}
        for lang, titles in by_lang.items():
            res = fetch_wikibase_items(session, lang, titles)
            for t, q in res.items():
                wiki_qids[(lang, t)] = q

        unique_authors = sorted(set(x["author"] for x in items if x.get("author")))
        author_wiki_qids = fetch_wikibase_items(session, "ru", unique_authors)

        painting_qids = [wiki_qids.get(item_wiki[x["id"]]) for x in items]
        initial_qids = [q for q in painting_qids if q] + list(author_wiki_qids.values())
        entities = fetch_wikidata_entities(session, initial_qids)

        author_qids_by_item: dict[int, Optional[str]] = {}
        extra_author_qids: list[str] = []
        for item in items:
            pqid = wiki_qids.get(item_wiki[item["id"]])
            p_ent = entities.get(pqid, {}) if pqid else {}
            is_human = "Q5" in _get_claim_qids(p_ent, "P31")
            # Prefer the explicit author article QID so multi-author paintings (e.g. Fragonard/Gérard)
            # always resolve to the dataset's named author.
            aqid = author_wiki_qids.get(item["author"])
            if not aqid:
                if is_human:
                    aqid = pqid
                else:
                    p170 = _get_claim_qids(p_ent, "P170")
                    aqid = p170[0] if p170 else None
            author_qids_by_item[item["id"]] = aqid
            if aqid and aqid not in entities:
                extra_author_qids.append(aqid)

        if extra_author_qids:
            entities.update(fetch_wikidata_entities(session, extra_author_qids))

        label_qids: set[str] = set()
        for item in items:
            pqid = wiki_qids.get(item_wiki[item["id"]])
            aqid = author_qids_by_item.get(item["id"])
            if pqid and pqid in entities:
                label_qids.update(_get_claim_qids(entities[pqid], "P135"))
                label_qids.update(_get_claim_qids(entities[pqid], "P495"))
                label_qids.update(_get_claim_qids(entities[pqid], "P136"))
                label_qids.update(_get_claim_qids(entities[pqid], "P180"))
            if aqid and aqid in entities:
                label_qids.update(_get_claim_qids(entities[aqid], "P135"))
                label_qids.update(_get_claim_qids(entities[aqid], "P27"))

        missing_label_qids = [q for q in label_qids if q not in entities]
        if missing_label_qids:
            entities.update(fetch_wikidata_entities(session, missing_label_qids))

    enriched: list[dict] = []
    for item in items:
        pqid = wiki_qids.get(item_wiki[item["id"]])
        aqid = author_qids_by_item.get(item["id"])
        p_ent = entities.get(pqid, {}) if pqid else {}
        a_ent = entities.get(aqid, {}) if aqid else {}
        is_human = "Q5" in _get_claim_qids(p_ent, "P31")

        creation_years = [] if is_human else _get_claim_years(p_ent, "P571")
        creation_year = (
            min(creation_years)
            if creation_years
            else FALLBACK_CREATION_YEARS.get((item.get("title", ""), item.get("author", "")))
        )
        if creation_year is None:
            creation_year = item.get("creation_year")

        birth_years = _get_claim_years(a_ent, "P569")
        death_years = _get_claim_years(a_ent, "P570")
        birth_year = min(birth_years) if birth_years else item.get("author_birth_year")
        death_year = min(death_years) if death_years else item.get("author_death_year")

        p_mov = [] if is_human else [_get_label(entities[q]) for q in _get_claim_qids(p_ent, "P135") if q in entities]
        a_mov = [_get_label(entities[q]) for q in _get_claim_qids(a_ent, "P135") if q in entities]
        movements = _normalize_movements(p_mov + a_mov) or item.get("movements", [])

        a_cnt = _normalize_countries([_get_label(entities[q]) for q in _get_claim_qids(a_ent, "P27") if q in entities])
        p_cnt = [] if is_human else _normalize_countries([_get_label(entities[q]) for q in _get_claim_qids(p_ent, "P495") if q in entities])
        countries = a_cnt or p_cnt or item.get("countries", [])

        p_genres = [] if is_human else [_get_label(entities[q]) for q in _get_claim_qids(p_ent, "P136") if q in entities]
        genres = (
            _normalize_genres(p_genres)
            or FALLBACK_GENRES.get((item.get("title", ""), item.get("author", "")), [])
            or item.get("genres", [])
        )

        p_depicts = [] if is_human else [_get_label(entities[q]) for q in _get_claim_qids(p_ent, "P180") if q in entities]
        depicts = _normalize_depicts(p_depicts) or item.get("depicts", [])

        new_item = dict(item)
        new_item["creation_year"] = creation_year
        new_item["author_birth_year"] = birth_year
        new_item["author_death_year"] = death_year
        new_item["movements"] = movements
        new_item["countries"] = countries
        new_item["genres"] = genres
        new_item["depicts"] = depicts
        enriched.append(new_item)

    return enriched


def main(dataset_dir: Path = DATASET_DIR) -> None:
    json_files = sorted(dataset_dir.glob("*.json"))
    items = [json.loads(p.read_text(encoding="utf-8")) for p in json_files]
    enriched = enrich_items(items)
    for path, item in zip(json_files, enriched):
        path.write_text(json.dumps(item, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"Enriched {len(enriched)} items in {dataset_dir}")


if __name__ == "__main__":
    main()
