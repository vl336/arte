import csv
import json
import os
import re
import time
from pathlib import Path
from typing import Dict, List, Optional

import requests

try:
    from tqdm import tqdm
    HAS_TQDM = True
except ImportError:
    HAS_TQDM = False

BASE_DIR = Path(r"C:\Users\Vladislav\work\arte")
IMAGES_DIR = BASE_DIR / "images"
JSON_PATH = BASE_DIR / "dataset.json"
CSV_PATH = BASE_DIR / "dataset.csv"
TARGET_COUNT = 100
MAX_THUMB_WIDTH = 1600

HEADERS = {
    "User-Agent": "Arte100DatasetBuilder/1.1 (local educational project; python-requests)"
}

# Список кандидатов: (название, автор, век/направление, заголовок в ru.wikipedia.org, запасной заголовок в en.wikipedia.org)
CANDIDATES = [
    # --- ИМПРЕССИОНИЗМ ---
    ("Впечатление. Восход солнца", "Клод Моне", "XIX век · Импрессионизм", "Впечатление. Восход солнца", "Impression, Sunrise"),
    ("Дама с зонтиком", "Клод Моне", "XIX век · Импрессионизм", "Дама с зонтиком (картина Моне)", "Woman with a Parasol - Madame Monet and Her Son"),
    ("Кувшинки", "Клод Моне", "XIX век · Импрессионизм", "Кувшинки (серия картин Моне)", "Water Lilies (Monet series)"),
    ("Вокзал Сен-Лазар", "Клод Моне", "XIX век · Импрессионизм", "Вокзал Сен-Лазар (серия картин)", "La Gare Saint-Lazare (Monet)"),
    ("Руанский собор", "Клод Моне", "XIX век · Импрессионизм", "Руанский собор (серия картин)", "Rouen Cathedral (Monet series)"),
    ("Стога сена", "Клод Моне", "XIX век · Импрессионизм", "Стога сена (серия картин Моне)", "Haystacks (Monet series)"),
    ("Японский мостик", "Клод Моне", "XIX век · Импрессионизм", "Пруд с кувшинками. Зелёная гармония", "Bridge over a Pond of Water Lilies"),
    ("Завтрак на траве", "Клод Моне", "XIX век · Импрессионизм", "Завтрак на траве (картина Моне)", "Le Déjeuner sur l'herbe (Monet)"),
    ("Маки у Аржантёя", "Клод Моне", "XIX век · Импрессионизм", "Маки (картина Моне)", "Poppies (Monet)"),
    ("Сорока", "Клод Моне", "XIX век · Импрессионизм", "Сорока (картина Моне)", "The Magpie (Monet)"),
    ("Прогулка по скалам в Пурвиле", "Клод Моне", "XIX век · Импрессионизм", "Прогулка по скалам в Пурвиле", "Cliff Walk at Pourville"),
    ("Терраса в Сент-Адресс", "Клод Моне", "XIX век · Импрессионизм", "Терраса в Сент-Адресс", "Garden at Sainte-Adresse"),
    ("Бал в Мулен де ла Галетт", "Пьер Огюст Ренуар", "XIX век · Импрессионизм", "Бал в Мулен де ла Галетт", "Bal du moulin de la Galette"),
    ("Завтрак гребцов", "Пьер Огюст Ренуар", "XIX век · Импрессионизм", "Завтрак гребцов", "Luncheon of the Boating Party"),
    ("Качели", "Пьер Огюст Ренуар", "XIX век · Импрессионизм", "Качели (картина Ренуара)", "La Balançoire"),
    ("Зонтики", "Пьер Огюст Ренуар", "XIX век · Импрессионизм", "Зонтики (картина Ренуара)", "The Umbrellas (Renoir)"),
    ("Портрет актрисы Жанны Самари", "Пьер Огюст Ренуар", "XIX век · Импрессионизм", "Портрет актрисы Жанны Самари", "Portrait of Jeanne Samary"),
    ("Ложа", "Пьер Огюст Ренуар", "XIX век · Импрессионизм", "Ложа (картина Ренуара)", "La Loge"),
    ("Две сестры (На террасе)", "Пьер Огюст Ренуар", "XIX век · Импрессионизм", "Две сестры (картина Ренуара)", "Two Sisters (On the Terrace)"),
    ("Голубые танцовщицы", "Эдгар Дега", "XIX век · Импрессионизм", "Голубые танцовщицы", "Blue Dancers"),
    ("Абсент", "Эдгар Дега", "XIX век · Импрессионизм", "Абсент (картина Дега)", "L'Absinthe"),
    ("Класс танца", "Эдгар Дега", "XIX век · Импрессионизм", "Класс танца (картина Дега)", "The Ballet Class (Degas, Musée d'Orsay)"),
    ("Звезда (Танцовщица на сцене)", "Эдгар Дега", "XIX век · Импрессионизм", "Танцовщица на сцене", "L'Étoile (Degas)"),
    ("Гладильщицы", "Эдгар Дега", "XIX век · Импрессионизм", "Гладильщицы (картина Дега)", "Women Ironing (Degas)"),
    ("Завтрак на траве", "Эдуард Мане", "XIX век · Импрессионизм", "Завтрак на траве (картина Мане)", "Le Déjeuner sur l'herbe"),
    ("Олимпия", "Эдуард Мане", "XIX век · Импрессионизм", "Олимпия (картина Мане)", "Olympia (Manet)"),
    ("Бар в «Фоли-Бержер»", "Эдуард Мане", "XIX век · Импрессионизм", "Бар в «Фоли-Бержер»", "A Bar at the Folies-Bergère"),
    ("Балкон", "Эдуард Мане", "XIX век · Импрессионизм", "Балкон (картина Мане)", "The Balcony (Manet)"),
    ("Флейтист", "Эдуард Мане", "XIX век · Импрессионизм", "Флейтист (картина Мане)", "The Fifer"),
    ("Парижская улица в дождливую погоду", "Гюстав Кайботт", "XIX век · Импрессионизм", "Парижская улица в дождливую погоду", "Paris Street; Rainy Day"),
    ("Паркетчики", "Гюстав Кайботт", "XIX век · Импрессионизм", "Паркетчики", "Les raboteurs de parquet"),
    ("Бульвар Монмартр. Весна", "Камиль Писсарро", "XIX век · Импрессионизм", "Бульвар Монмартр", "The Boulevard Montmartre at Night"),
    ("Наводнение в Порт-Марли", "Альфред Сислей", "XIX век · Импрессионизм", "Наводнение в Порт-Марли", "Flood at Port-Marly"),
    ("Колыбель", "Берта Моризо", "XIX век · Импрессионизм", "Колыбель (картина Моризо)", "The Cradle (Morisot)"),

    # --- ПОСТИМПРЕССИОНИЗМ ---
    ("Звёздная ночь", "Винсент Ван Гог", "XIX век · Постимпрессионизм", "Звёздная ночь", "The Starry Night"),
    ("Звёздная ночь над Роной", "Винсент Ван Гог", "XIX век · Постимпрессионизм", "Звёздная ночь над Роной", "Starry Night Over the Rhône"),
    ("Подсолнухи", "Винсент Ван Гог", "XIX век · Постимпрессионизм", "Подсолнухи (серия картин Ван Гога)", "Sunflowers (Van Gogh series)"),
    ("Ночная терраса кафе", "Винсент Ван Гог", "XIX век · Постимпрессионизм", "Ночная терраса кафе", "Café Terrace at Night"),
    ("Спальня в Арле", "Винсент Ван Гог", "XIX век · Постимпрессионизм", "Спальня в Арле", "Bedroom in Arles"),
    ("Ирисы", "Винсент Ван Гог", "XIX век · Постимпрессионизм", "Ирисы (картина Ван Гога)", "Irises (painting)"),
    ("Едоки картофеля", "Винсент Ван Гог", "XIX век · Постимпрессионизм", "Едоки картофеля", "The Potato Eaters"),
    ("Пшеничное поле с воронами", "Винсент Ван Гог", "XIX век · Постимпрессионизм", "Пшеничное поле с воронами", "Wheatfield with Crows"),
    ("Красные виноградники в Арле", "Винсент Ван Гог", "XIX век · Постимпрессионизм", "Красные виноградники в Арле", "The Red Vineyard"),
    ("Портрет доктора Гаше", "Винсент Ван Гог", "XIX век · Постимпрессионизм", "Портрет доктора Гаше", "Portrait of Dr. Gachet"),
    ("Игроки в карты", "Поль Сезанн", "XIX век · Постимпрессионизм", "Игроки в карты (серия картин)", "The Card Players"),
    ("Гора Сент-Виктуар", "Поль Сезанн", "XIX век · Постимпрессионизм", "Гора Сент-Виктуар (серия картин)", "Mont Sainte-Victoire (Cézanne)"),
    ("Натюрморт с яблоками и апельсинами", "Поль Сезанн", "XIX век · Постимпрессионизм", "Яблоки и апельсины", "Apples and Oranges"),
    ("Откуда мы пришли? Кто мы? Куда мы идём?", "Поль Гоген", "XIX век · Постимпрессионизм", "Откуда мы пришли? Кто мы? Куда мы идём?", "Where Do We Come From? What Are We? Where Are We Going?"),
    ("Таитянские женщины (На пляже)", "Поль Гоген", "XIX век · Постимпрессионизм", "Таитянские женщины", "Tahitian Women on the Beach"),
    ("Жёлтый Христос", "Поль Гоген", "XIX век · Постимпрессионизм", "Жёлтый Христос", "The Yellow Christ"),
    ("Воскресный день на острове Гранд-Жатт", "Жорж Сёра", "XIX век · Постимпрессионизм", "Воскресный день на острове Гранд-Жатт", "A Sunday Afternoon on the Island of La Grande Jatte"),
    ("Купальщики в Аньере", "Жорж Сёра", "XIX век · Постимпрессионизм", "Купальщики в Аньере", "Bathers at Asnières"),
    ("В Мулен Руж", "Анри де Тулуз-Лотрек", "XIX век · Постимпрессионизм", "В Мулен Руж", "At the Moulin Rouge"),
    ("Спящая цыганка", "Анри Руссо", "XIX век · Примитивизм", "Спящая цыганка", "The Sleeping Gypsy"),

    # --- XIX ВЕК: БУГРО, АКАДЕМИЗМ, РОМАНТИЗМ, РЕАЛИЗМ, МОДЕРН, РУССКАЯ КЛАССИКА ---
    ("Рождение Венеры", "Вильям Бугро", "XIX век · Академизм", "Рождение Венеры (картина Бугро)", "The Birth of Venus (Bouguereau)"),
    ("Данте и Вергилий", "Вильям Бугро", "XIX век · Академизм", "Данте и Вергилий в аду (картина Бугро)", "Dante and Virgil (Bouguereau)"),
    ("Нимфы и сатир", "Вильям Бугро", "XIX век · Академизм", "Нимфы и сатир", "Nymphs and Satyr"),
    ("Маленькие попрошайки", "Вильям Бугро", "XIX век · Академизм", "Вильям Бугро", "The Little Beggar Girls"),
    ("Свобода, ведущая народ", "Эжен Делакруа", "XIX век · Романтизм", "Свобода, ведущая народ", "Liberty Leading the People"),
    ("Плот «Медузы»", "Теодор Жерико", "XIX век · Романтизм", "Плот «Медузы»", "The Raft of the Medusa"),
    ("Странник над морем тумана", "Каспар Давид Фридрих", "XIX век · Романтизм", "Странник над морем тумана", "Wanderer above the Sea of Fog"),
    ("Последний рейс корабля «Отважный»", "Уильям Тёрнер", "XIX век · Романтизм", "Последний рейс корабля «Отважный»", "The Fighting Temeraire"),
    ("Дождь, пар и скорость", "Уильям Тёрнер", "XIX век · Романтизм", "Дождь, пар и скорость", "Rain, Steam and Speed – The Great Western Railway"),
    ("Сборщицы колосьев", "Жан-Франсуа Милле", "XIX век · Реализм", "Сборщицы колосьев", "The Gleaners"),
    ("Мастерская художника", "Гюстав Курбе", "XIX век · Реализм", "Мастерская художника (картина Курбе)", "The Painter's Studio"),
    ("Отчаявшийся человек", "Гюстав Курбе", "XIX век · Реализм", "Отчаяние (картина Курбе)", "Le Désespéré"),
    ("Офелия", "Джон Эверетт Милле", "XIX век · Прерафаэлиты", "Офелия (картина Милле)", "Ophelia (painting)"),
    ("Леди из Шалотта", "Джон Уильям Уотерхаус", "XIX век · Прерафаэлиты", "Леди из Шалот (картина Уотерхауса)", "The Lady of Shalott (painting)"),
    ("Пылающий июнь", "Фредерик Лейтон", "XIX век · Академизм", "Пылающий июнь", "Flaming June"),
    ("Девятый вал", "Иван Айвазовский", "XIX век · Романтизм", "Девятый вал", "The Ninth Wave"),
    ("Бурлаки на Волге", "Илья Репин", "XIX век · Реализм", "Бурлаки на Волге", "Barge Haulers on the Volga"),
    ("Не ждали", "Илья Репин", "XIX век · Реализм", "Не ждали", "They Did Not Expect Him"),
    ("Девочка с персиками", "Валентин Серов", "XIX век · Импрессионизм / Модерн", "Девочка с персиками", "Girl with Peaches"),
    ("Над вечным покоем", "Исаак Левитан", "XIX век · Реализм", "Над вечным покоем", "Above Eternal Peace"),
    ("Демон сидящий", "Михаил Врубель", "XIX век · Символизм", "Демон сидящий", "The Demon Seated"),
    ("Богатыри", "Виктор Васнецов", "XIX век · Неорусский стиль", "Богатыри (картина Васнецова)", "Bogatyrs (painting)"),
    ("Утро в сосновом лесу", "Иван Шишкин", "XIX век · Реализм", "Утро в сосновом лесу", "Morning in a Pine Forest"),
    ("Неизвестная", "Иван Крамской", "XIX век · Реализм", "Неизвестная (картина Крамского)", "Portrait of an Unknown Woman"),
    ("Грачи прилетели", "Алексей Саврасов", "XIX век · Реализм", "Грачи прилетели", "The Rooks Have Come Back"),
    ("Крик", "Эдвард Мунк", "XIX век · Экспрессионизм", "Крик (картина Мунка)", "The Scream"),
    ("Поцелуй", "Густав Климт", "XX век (рубеж) · Модерн", "Поцелуй (картина Климта)", "The Kiss (Klimt)"),

    # --- XVII–XVIII ВЕКА ---
    ("Ночной дозор", "Рембрандт", "XVII век · Барокко", "Ночной дозор", "The Night Watch"),
    ("Возвращение блудного сына", "Рембрандт", "XVII век · Барокко", "Возвращение блудного сына (картина Рембрандта)", "The Return of the Prodigal Son (Rembrandt)"),
    ("Урок анатомии доктора Тульпа", "Рембрандт", "XVII век · Барокко", "Урок анатомии доктора Тульпа", "The Anatomy Lesson of Dr. Nicolaes Tulp"),
    ("Даная", "Рембрандт", "XVII век · Барокко", "Даная (картина Рембрандта)", "Danaë (Rembrandt painting)"),
    ("Девушка с жемчужной серёжкой", "Ян Вермеер", "XVII век · Золотой век", "Девушка с жемчужной серёжкой", "Girl with a Pearl Earring"),
    ("Молочница", "Ян Вермеер", "XVII век · Золотой век", "Молочница (картина Вермеера)", "The Milkmaid (Vermeer)"),
    ("Астроном", "Ян Вермеер", "XVII век · Золотой век", "Астроном (картина Вермеера)", "The Astronomer (Vermeer)"),
    ("Менины", "Диего Веласкес", "XVII век · Барокко", "Менины", "Las Meninas"),
    ("Венера с зеркалом", "Диего Веласкес", "XVII век · Барокко", "Венера с зеркалом", "Rokeby Venus"),
    ("Юдифь и Олоферн", "Караваджо", "XVII век · Барокко", "Юдифь и Олоферн (картина Караваджо)", "Judith Beheading Holofernes (Caravaggio)"),
    ("Призвание апостола Матфея", "Караваджо", "XVII век · Барокко", "Призвание апостола Матфея", "The Calling of St Matthew (Caravaggio)"),
    ("Воздвижение креста", "Питер Пауль Рубенс", "XVII век · Барокко", "Воздвижение креста", "The Elevation of the Cross (Rubens)"),
    ("Сад любви", "Питер Пауль Рубенс", "XVII век · Барокко", "Сад любви (картина Рубенса)", "The Garden of Love (Rubens)"),
    ("Аркадские пастухи", "Никола Пуссен", "XVII век · Классицизм", "Аркадские пастухи", "Et in Arcadia ego"),
    ("Качели", "Жан-Оноре Фрагонар", "XVIII век · Рококо", "Качели (картина Фрагонара)", "The Swing (Fragonard)"),
    ("Паломничество на остров Киферу", "Антуан Ватто", "XVIII век · Рококо", "Паломничество на остров Киферу", "The Embarkation for Cythera"),
    ("Клятва Горациев", "Жак-Луи Давид", "XVIII век · Неоклассицизм", "Клятва Горациев", "Oath of the Horatii"),
    ("Смерть Марата", "Жак-Луи Давид", "XVIII век · Неоклассицизм", "Смерть Марата", "The Death of Marat"),
    ("Портрет мадам Рекамье", "Жак-Луи Давид", "XVIII век · Неоклассицизм", "Портрет мадам Рекамье (картина Давида)", "Portrait of Madame Récamier"),
    ("Маха обнажённая", "Франсиско Гойя", "XVIII–XIX век · Романтизм", "Маха обнажённая", "La maja desnuda"),
    ("Третье мая 1808 года в Мадриде", "Франсиско Гойя", "XIX век · Романтизм", "Третье мая 1808 года в Мадриде", "The Third of May 1808"),
    ("Поцелуй украдкой", "Жан-Оноре Фрагонар", "XVIII век · Рококо", "Поцелуй украдкой", "The Stolen Kiss"),

    # --- НАЧАЛО XX ВЕКА ---
    ("Танец", "Анри Матисс", "XX век · Фовизм", "Танец (картина Матисса)", "Dance (Matisse)"),
    ("Красная комната", "Анри Матисс", "XX век · Фовизм", "Красная комната (картина Матисса)", "The Dessert: Harmony in Red (The Red Room)"),
    ("Девочка на шаре", "Пабло Пикассо", "XX век · Розовый период", "Девочка на шаре", "Girl on a Ball"),
    ("Авиньонские девицы", "Пабло Пикассо", "XX век · Кубизм", "Авиньонские девицы", "Les Demoiselles d'Avignon"),
    ("Композиция VII", "Василий Кандинский", "XX век · Абстракционизм", "Композиция VII", "Composition VII"),
    ("Чёрный квадрат", "Казимир Малевич", "XX век · Супрематизм", "Чёрный квадрат", "Black Square (painting)"),
    ("Купание красного коня", "Кузьма Петров-Водкин", "XX век · Символизм", "Купание красного коня", "Bathing of a Red Horse"),
    ("Портрет Адели Блох-Бауэр I", "Густав Климт", "XX век · Модерн", "Портрет Адели Блох-Бауэр I", "Portrait of Adele Bloch-Bauer I"),
    ("Синие кони", "Франц Марк", "XX век · Экспрессионизм", "Синие кони", "The Large Blue Horses"),
    ("Сон, вызванный полётом пчелы...", "Сальвадор Дали", "XX век · Сюрреализм", "Сон, вызванный полётом пчелы вокруг граната, за секунду до пробуждения", "Dream Caused by the Flight of a Bee Around a Pomegranate a Second Before Awakening"),
    ("Полуночники", "Эдвард Хоппер", "XX век · Реализм", "Полуночники (картина)", "Nighthawks (Hopper)"),
    ("Американская готика", "Грант Вуд", "XX век · Регионализм", "Американская готика", "American Gothic"),
]


def slugify(text: str) -> str:
    text = text.lower().strip()
    text = re.sub(r"[^\w\s-]", "", text, flags=re.UNICODE)
    text = re.sub(r"[\s_-]+", "_", text)
    return text[:55].strip("_")


def request_with_retry(url: str, params: Optional[dict] = None, stream: bool = False, max_retries: int = 5) -> requests.Response:
    for attempt in range(max_retries):
        resp = requests.get(url, params=params, headers=HEADERS, timeout=25, stream=stream)
        if resp.status_code in (429, 503):
            retry_after = resp.headers.get("Retry-After")
            wait = int(retry_after) if (retry_after and retry_after.isdigit()) else (4 * (attempt + 1))
            time.sleep(min(wait, 25))
            continue
        return resp
    return resp


def clean_extract(text: str) -> str:
    text = (text or "").strip()
    if len(text) > 1200:
        cut = text[:1200]
        last_dot = cut.rfind(".")
        if last_dot > 350:
            text = cut[: last_dot + 1]
    return text


def fetch_batch(lang: str, titles: List[str]) -> Dict[str, dict]:
    """Батч-запрос к Wikipedia API (до 20 заголовков за раз)."""
    result: Dict[str, dict] = {}
    url = f"https://{lang}.wikipedia.org/w/api.php"
    for i in range(0, len(titles), 20):
        chunk = titles[i : i + 20]
        params = {
            "action": "query",
            "format": "json",
            "titles": "|".join(chunk),
            "redirects": 1,
            "prop": "pageimages|extracts|info",
            "piprop": "thumbnail|original",
            "pithumbsize": MAX_THUMB_WIDTH,
            "exintro": 1,
            "explaintext": 1,
            "inprop": "url",
        }
        resp = request_with_retry(url, params=params)
        if resp.status_code != 200:
            continue
        data = resp.json()
        query = data.get("query", {})
        # Карта нормализации и редиректов
        norm_map = {n["from"]: n["to"] for n in query.get("normalized", [])}
        redir_map = {r["from"]: r["to"] for r in query.get("redirects", [])}

        pages_by_title = {}
        for page_id, page in query.get("pages", {}).items():
            if int(page_id) < 0:
                continue
            pages_by_title[page.get("title", "")] = page

        for orig_title in chunk:
            t = norm_map.get(orig_title, orig_title)
            t = redir_map.get(t, t)
            page = pages_by_title.get(t)
            if not page:
                continue
            thumb = page.get("thumbnail", {}).get("source")
            orig = page.get("original", {}).get("source")
            result[orig_title] = {
                "wiki_title": page.get("title", orig_title),
                "wiki_url": page.get("fullurl", ""),
                "image_url": thumb or orig,
                "description": clean_extract(page.get("extract", "")),
            }
        time.sleep(0.4)
    return result


def download_image(url: str, dest_path: Path) -> bool:
    resp = request_with_retry(url, stream=True)
    if resp.status_code != 200:
        return False
    ctype = resp.headers.get("Content-Type", "")
    if "image" not in ctype and not url.lower().endswith((".jpg", ".jpeg", ".png", ".webp")):
        return False
    with open(dest_path, "wb") as f:
        for chunk in resp.iter_content(chunk_size=65536):
            if chunk:
                f.write(chunk)
    return dest_path.exists() and dest_path.stat().st_size > 5000


def main() -> None:
    IMAGES_DIR.mkdir(parents=True, exist_ok=True)

    # Загружаем уже готовые записи (докачка)
    existing_by_key = {}
    results = []
    if JSON_PATH.exists():
        try:
            old_data = json.loads(JSON_PATH.read_text(encoding="utf-8"))
            for item in old_data:
                fpath = BASE_DIR / item.get("file", "")
                if fpath.exists() and fpath.stat().st_size > 5000:
                    key = (item["title"], item["author"])
                    existing_by_key[key] = item
                    results.append(item)
        except Exception:
            pass

    print(f"Уже скачано ранее: {len(results)}/{TARGET_COUNT}")
    if len(results) >= TARGET_COUNT:
        print("Уже есть 100 картин!")
        return

    # Отбираем только те, которых ещё нет
    todo = [c for c in CANDIDATES if (c[0], c[1]) not in existing_by_key]

    print("Получаю метаданные из Wikipedia API (батчами)...")
    ru_titles = [c[3] for c in todo]
    ru_data = fetch_batch("ru", ru_titles)

    # Для тех, у кого нет картинки в ru, запросим en.wikipedia.org
    need_en = [c[4] for c in todo if not ru_data.get(c[3], {}).get("image_url")]
    en_data = fetch_batch("en", need_en) if need_en else {}

    pbar = tqdm(total=TARGET_COUNT, initial=len(results), desc="Скачивание картин", unit="шт") if HAS_TQDM else None
    failed = []

    for title, author, period, ru_t, en_t in todo:
        if len(results) >= TARGET_COUNT:
            break

        idx = len(results) + 1
        label = f"{author} — {title}"
        if pbar:
            pbar.set_postfix_str(label[:42])

        ru_info = ru_data.get(ru_t, {})
        en_info = en_data.get(en_t, {})

        img_url = ru_info.get("image_url") or en_info.get("image_url")
        description = ru_info.get("description") or en_info.get("description") or ""
        wiki_title = ru_info.get("wiki_title") or en_info.get("wiki_title") or title
        wiki_url = ru_info.get("wiki_url") or en_info.get("wiki_url") or ""

        if not img_url:
            failed.append((title, author, "Нет изображения ни в RU, ни в EN Wiki"))
            continue

        ext = os.path.splitext(img_url.split("?")[0])[1].lower()
        if ext not in (".jpg", ".jpeg", ".png", ".webp"):
            ext = ".jpg"

        filename = f"{idx:03d}_{slugify(author)}_{slugify(title)}{ext}"
        dest_path = IMAGES_DIR / filename

        try:
            ok = download_image(img_url, dest_path)
            if not ok:
                failed.append((title, author, f"Не удалось скачать {img_url}"))
                continue

            results.append(
                {
                    "id": idx,
                    "title": title,
                    "author": author,
                    "period": period,
                    "description": description,
                    "file": f"images/{filename}",
                    "wiki_title": wiki_title,
                    "wiki_url": wiki_url,
                    "image_url": img_url,
                }
            )
            if pbar:
                pbar.update(1)
            time.sleep(0.8)
        except Exception as exc:
            failed.append((title, author, str(exc)))

    if pbar:
        pbar.close()

    # Перенумеруем id по порядку
    for i, item in enumerate(results, start=1):
        item["id"] = i

    with open(JSON_PATH, "w", encoding="utf-8") as f:
        json.dump(results, f, ensure_ascii=False, indent=2)

    with open(CSV_PATH, "w", encoding="utf-8-sig", newline="") as f:
        writer = csv.DictWriter(
            f,
            fieldnames=["id", "title", "author", "period", "description", "file", "wiki_title", "wiki_url", "image_url"],
        )
        writer.writeheader()
        writer.writerows(results)

    print(f"\nГотово! Итого картин: {len(results)}/{TARGET_COUNT}")
    print(f"Изображения: {IMAGES_DIR}")
    print(f"JSON: {JSON_PATH}")
    print(f"CSV:  {CSV_PATH}")
    if failed:
        print(f"\nПропущено ({len(failed)}):")
        for item in failed[:20]:
            print(" -", item)


if __name__ == "__main__":
    main()
