---
name: create-thematic-set
description: >-
  Creates a thematic period (week, mini-series, or special day) for the Picture of the Day bot:
  designs the ideal artistic selection first, then checks which artworks already exist in
  dataset/paintings/ and downloads/enriches missing ones from Wikipedia/Wikidata, curates 6 Russian
  alternative_titles per new painting, visually audits every downloaded image, writes
  dataset/<theme>/period.json with optional Telegram HTML preMessage entries, registers the dataset
  in appsettings.json, Dockerfile, and CI, and runs all validators and tests. Use this skill
  whenever the user asks to create, assemble, or add a thematic week, thematic selection, or
  scheduled period of paintings.
---

# Create a Thematic Set (`period.json`)

Follow this workflow to add a validated thematic period (e.g. a 7-day thematic week) to the repository.

## 1. Design the Selection & Dates First

Start from the **artistic concept**, not from what is already in the repository — do not bias the selection toward reusing existing artworks.

1. Pick the exact paintings that best serve the user's theme and constraints (era, region, narrative arc, avoiding clichés if requested, count of days).
2. Identify both Russian (`ru.wikipedia.org`) and fallback English (`en.wikipedia.org`) article titles for each chosen painting.
3. Verify exact calendar dates and weekdays for the requested range. Remember:
   - `startDate` and `endDate` in `period.json` are **inclusive**.
   - Daily delivery runs at `Schedule:PublishTime` in `src/PictureOfTheDay.Bot/appsettings.json` (`03:00` UTC). Each day's `preMessage` is sent right before that day's photo and quizzes (not the day before).
   - Do **not** add or modify a thematic day for today after `PublishTime` (`03:00` UTC) — that scenario is not supported; deploy thematic periods ahead of time.

## 2. Check Existing Content & Date Conflicts

1. Now check `dataset/paintings/*.json` to see which of your chosen artworks are already present and which need to be downloaded. Note the next sequential ID (`max_id + 1`) for new artworks.
2. Check existing thematic datasets (`dataset/*/period.json`) to make sure the new date range does not overlap any existing period (`ContentValidator` rejects overlapping ranges).

## 3. Download & Enrich Missing Artworks

1. Keep temporary scripts outside the repository (e.g. in your session `scratch/` directory).
2. Reuse repository helpers instead of reimplementing API clients:
   - `download_paintings.py`: `fetch_batch("ru", titles)`, `fetch_batch("en", titles)`, `download_image(url, dest_path)`
   - `enrich_dataset.py`: `enrich_items(items)` (populates `creation_year`, `author_birth_year`, `author_death_year`, `movements`, `countries`, `genres`, `depicts` from Wikidata)
3. Save images and per-artwork JSON files to `dataset/paintings/` using the existing naming convention:
   `<id:03d>_<author_slug>_<title_slug>.<ext>` and matching `.json`.
4. Ensure `description` is in Russian (if the image fallback came from `en.wikipedia.org`, search `ru.wikipedia.org` for a matching Russian article or write a concise Russian description). Keep `wiki_url` pointing to the matching Wikipedia article.

## 4. Curate `alternative_titles`

Add exactly **6** plausible, Russian museum-style `alternative_titles` for every new artwork using `enrich_alternative_titles.py`:

```bash
python enrich_alternative_titles.py --apply <path/to/mapping.json>
```

Rules for good distractors:
- Unique, no overlap with `title`, length `<= 100` characters.
- Do **not** include the artist's name (spoiler).
- Do **not** write near-exact paraphrases of `title`.
- Do **not** contradict what is actually depicted (colors, objects, scene, positions, gender/count of figures).

## 5. Mandatory Visual & Metadata QA Audit

Before finishing, inspect **every** newly downloaded painting (this works well as a read-only subagent):
- Open the actual image file with `read_file` to verify it is uncorrupted, watermark-free, high enough resolution, and genuinely depicts the matching `title` and `author`.
- Cross-check `creation_year` against `description` and historical facts (Wikidata occasionally returns off-by-one/pre-reign dates).
- Cross-check `countries` (Wikidata sometimes returns an inaccurate historical state).
- Verify `title` word order matches `wiki_title` / `description`.
- Verify every `alternative_titles` entry matches the actual image.

Fix any issues found before moving on.

## 6. Create `dataset/<theme_name>/period.json`

Create a new folder containing **only** `period.json` (extra `.json` files in a thematic dataset folder fail `ContentValidator`).

Reference examples in the repo:
- `dataset/italian_renaissance_week/period.json`
- `dataset/test_theme/period.json`

Schema:

```json
{
  "id": "YYYY-MM-theme-slug",
  "title": "Название тематической недели",
  "startDate": "YYYY-MM-DD",
  "endDate": "YYYY-MM-DD",
  "days": [
    {
      "date": "YYYY-MM-DD",
      "picture": {
        "dataset": "paintings",
        "id": 101,
        "title": "Точное название из dataset/paintings"
      },
      "preMessage": {
        "text": "<b>Название темы · День 1 из 7</b>\nКороткий анонс дня."
      }
    }
  ]
}
```

Notes:
- `picture.title` must exactly match `title` in the referenced artwork JSON (double-check enforced by `ContentValidator`).
- `preMessage.text` uses Telegram HTML (supported tags only: `b`, `strong`, `i`, `em`, `u`, `ins`, `s`, `strike`, `del`, `span`, `tg-spoiler`, `a`, `tg-emoji`, `code`, `pre`, `blockquote`) and must be `<= 4096` characters.

## 7. Register the New Dataset

Add `<theme_name>` in all three places:
1. `src/PictureOfTheDay.Bot/appsettings.json` under `Content:Datasets` (`"<theme_name>": "dataset/<theme_name>"`)
2. `Dockerfile` in the `PictureOfTheDay.ContentValidator` command arguments
3. `.github/workflows/ci.yml` in the `Validate content` step arguments

## 8. Validate

Run all three checks before committing or opening a PR:

```bash
python enrich_alternative_titles.py --validate
dotnet run --project src/PictureOfTheDay.ContentValidator -- dataset/paintings dataset/test_theme <all thematic datasets...>
dotnet test tests/PictureOfTheDay.Tests --logger "console;verbosity=minimal"
```
