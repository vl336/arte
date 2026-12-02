# Picture of the Day — Telegram Bot

Telegram-бот «Картина дня» на базе **C# (.NET 10)**, **Telegram.Bot**, **EF Core + SQLite** и **Docker** (по ADR-001).

## Формат ежедневного выпуска

Каждый день в целевое время бот отправляет активным подписчикам 3 сообщения:
1. Изображение картины (`sendPhoto`).
2. Викторина по автору (`sendPoll`, `type = Quiz`).
3. Викторина по названию (`sendPoll`, `type = Quiz`).

Прогресс доставки (`IsPhotoSent`, `IsAuthorQuizSent`, `IsTitleQuizSent`) сохраняется в SQLite после каждого шага. При сбое или перезапуске доотправляются только недостающие сообщения.

## Добавление контента

1. Поместите изображение картины в `Content/images/`.
2. Добавьте запись в `Content/artworks.json` (лимит `explanation` — до 200 символов).
3. Проверьте контент локально:
   ```bash
   dotnet run --project src/PictureOfTheDay.ContentValidator -- Content/artworks.json Content/images
   ```

## Запуск в Docker

1. Скопируйте `.env.example` в `.env` и укажите `BOT_TOKEN`.
2. Запустите контейнер:
   ```bash
   docker compose up -d --build
   ```
   Во время `docker build` автоматически выполняется валидация `Content/artworks.json` и файлов в `Content/images/`. База данных `bot.db` хранится в `./data` (volume `/app/data`).

## Тесты

```bash
dotnet test
```
