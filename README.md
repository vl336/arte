# Picture of the Day — Telegram Bot

Telegram-бот «Картина дня» на базе **C# (.NET 10)**, **Telegram.Bot**, **EF Core + PostgreSQL** и **Docker** (по ADR-001).

## Формат ежедневного выпуска

Каждый день в целевое время бот отправляет активным подписчикам 3 сообщения:
1. Изображение картины (`sendPhoto`).
2. Викторина по автору (`sendPoll`, `type = Quiz`).
3. Викторина по названию (`sendPoll`, `type = Quiz`).

Прогресс доставки (`IsPhotoSent`, `IsAuthorQuizSent`, `IsTitleQuizSent`) сохраняется в PostgreSQL после каждого шага. При сбое или перезапуске доотправляются только недостающие сообщения.

## Добавление контента

1. Поместите изображение картины в `dataset/images/`.
2. Добавьте запись в `dataset/dataset.json` (`id`, `title`, `author`, `period`, `description`, `file`). Вопросы викторины по автору и названию формируются автоматически из датасета с суточной ротацией.
3. Проверьте контент локально:
   ```bash
   dotnet run --project src/PictureOfTheDay.ContentValidator -- dataset/dataset.json dataset
   ```

## Запуск в Docker

1. Скопируйте `.env.example` в `.env` и укажите `BOT_TOKEN`.
2. Запустите контейнер:
   ```bash
   docker compose up -d --build
   ```
   Во время `docker build` автоматически выполняется валидация `dataset/dataset.json` и файлов в `dataset/images/`. Compose поднимает локальный контейнер `postgres:17-alpine` с volume `postgres_data` и передаёт `ConnectionStrings__DefaultConnection` в бота.

## Тесты

```bash
dotnet test
```
