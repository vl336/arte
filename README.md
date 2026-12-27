# Picture of the Day — Telegram Bot

Telegram-бот «Картина дня» на базе **C# (.NET 10)**, **Telegram.Bot**, **EF Core + PostgreSQL** и **Docker** (по ADR-001).

## Формат ежедневного выпуска

Каждый день в целевое время бот отправляет активным подписчикам:
0. *(Опционально)* Предварительное текстовое сообщение (`sendMessage`, Telegram HTML) — если задано в тематическом дне или у картины (`pre_message`).
1. Изображение картины (`sendPhoto`).
2. Викторина по автору (`sendPoll`, `type = Quiz`).
3. Викторина по названию (`sendPoll`, `type = Quiz`).

Прогресс доставки (`IsPreMessageSent`, `IsPhotoSent`, `IsAuthorQuizSent`, `IsTitleQuizSent`) сохраняется в PostgreSQL после каждого шага. При сбое или перезапуске доотправляются только недостающие сообщения.

## Добавление контента

1. Поместите изображение картины и её JSON-файл в `dataset/paintings/`.
2. При необходимости добавьте тематический период (неделю, несколько дней или спецдень) как отдельный датасет — папку `dataset/<theme_dataset>/period.json`, и укажите его в `Content:Datasets` в `appsettings.json` (пример: `dataset/test_theme/period.json`):
   ```json
   {
     "id": "2027-02-impressionism",
     "title": "Неделя импрессионизма",
     "startDate": "2027-02-01",
     "endDate": "2027-02-07",
     "days": [
       {
         "date": "2027-02-01",
         "picture": { "dataset": "paintings", "id": 1, "title": "Впечатление. Восход солнца" },
         "preMessage": {
           "text": "🎨 <b>Начинается Неделя импрессионизма!</b> День 1 из 7:"
         }
       }
     ]
   }
   ```
   Валидатор автоматически распознаёт тематические датасеты по наличию `period.json`, проверяет, что картина с указанным `id` существует в указанном `dataset` и её `title` совпадает (double-check), а даты периодов не пересекаются.

   > **Важно:** добавление или изменение тематического дня на уже опубликованную дату (сегодня после `Schedule:PublishTime`, `03:00` UTC) не поддерживается — тематические периоды нужно выкатывать заранее.
3. Проверьте контент локально:
   ```bash
   dotnet run --project src/PictureOfTheDay.ContentValidator -- dataset/paintings dataset/test_theme
   ```

## Запуск в Docker

1. Скопируйте `.env.example` в `.env` и укажите `BOT_TOKEN`.
2. Запустите контейнер:
   ```bash
   docker compose up -d --build
   ```
   Во время `docker build` автоматически выполняется валидация датасетов (`dataset/paintings`, `dataset/test_theme`). Compose поднимает локальный контейнер `postgres:17-alpine` с volume `postgres_data` и передаёт `ConnectionStrings__DefaultConnection` в бота.

## Тесты

```bash
dotnet test
```
