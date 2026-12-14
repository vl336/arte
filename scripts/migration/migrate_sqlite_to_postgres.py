#!/usr/bin/env python3
"""Migrate PictureOfTheDay SQLite database to PostgreSQL in a single transaction."""

from __future__ import annotations

import argparse
import os
import re
import sqlite3
import sys
from datetime import date, datetime, timezone
from urllib.parse import quote

import psycopg


_FRACTIONAL_RE = re.compile(r"\.(\d+)")


def parse_bool(value: object) -> bool | None:
    if value is None:
        return None
    if isinstance(value, bool):
        return value
    if isinstance(value, int):
        return value != 0
    if isinstance(value, str):
        stripped = value.strip().lower()
        if stripped in ("1", "true", "t", "yes"):
            return True
        if stripped in ("0", "false", "f", "no"):
            return False
    raise ValueError(f"Cannot convert {value!r} to bool")


def parse_timestamptz(value: object) -> datetime | None:
    if value is None:
        return None
    if isinstance(value, datetime):
        dt = value
    elif isinstance(value, str):
        # EF Core SQLite can emit 7 fractional digits; Python fromisoformat accepts up to 6.
        normalized = _FRACTIONAL_RE.sub(
            lambda m: "." + m.group(1)[:6].ljust(6, "0"),
            value.strip(),
        )
        if normalized.endswith("Z"):
            normalized = normalized[:-1] + "+00:00"
        dt = datetime.fromisoformat(normalized)
    else:
        raise ValueError(f"Unsupported timestamp value: {value!r}")

    if dt.tzinfo is None:
        return dt.replace(tzinfo=timezone.utc)
    return dt.astimezone(timezone.utc)


def parse_date(value: object) -> date | None:
    if value is None:
        return None
    if isinstance(value, date) and not isinstance(value, datetime):
        return value
    if isinstance(value, str):
        return date.fromisoformat(value.strip()[:10])
    raise ValueError(f"Unsupported date value: {value!r}")


def open_sqlite_readonly(path: str) -> sqlite3.Connection:
    abs_path = os.path.abspath(path)
    uri = f"file:{quote(abs_path)}?immutable=1"
    conn = sqlite3.connect(uri, uri=True)
    conn.row_factory = sqlite3.Row
    return conn


def migrate(sqlite_path: str, postgres_dsn: str, truncate: bool = False) -> None:
    if not os.path.isfile(sqlite_path):
        raise FileNotFoundError(f"SQLite file not found: {sqlite_path}")

    sqlite_conn = open_sqlite_readonly(sqlite_path)
    try:
        subscribers = sqlite_conn.execute(
            'SELECT "ChatId", "SubscribedAt", "IsActive" FROM "Subscribers"'
        ).fetchall()

        sent_history = sqlite_conn.execute(
            'SELECT "ArtworkId", "ChatId", "PublishDate", '
            '"IsPhotoSent", "IsAuthorQuizSent", "IsTitleQuizSent", "IsDescriptionSent", '
            '"UpdatedAt", '
            '"AuthorPollId", "AuthorCorrectOptionId", "AuthorSelectedOptionId", "AuthorAnsweredAt", '
            '"TitlePollId", "TitleCorrectOptionId", "TitleSelectedOptionId", "TitleAnsweredAt" '
            'FROM "SentHistory"'
        ).fetchall()

        message_logs = sqlite_conn.execute(
            'SELECT "Id", "Direction", "IsSuccess", "ErrorMessage", '
            '"ChatId", "ChatType", "ChatUsername", '
            '"FromUserId", "FromUsername", "FromFirstName", "FromLastName", "FromIsBot", '
            '"ToChatId", "TelegramMessageId", "UpdateId", "ReplyToMessageId", '
            '"MessageType", "Text", "Command", "MediaFileName", "PollId", "PollOptionsJson", '
            '"TelegramDate", "LoggedAt" '
            'FROM "MessageLogs" ORDER BY "Id"'
        ).fetchall()
    finally:
        sqlite_conn.close()

    with psycopg.connect(postgres_dsn) as pg_conn:
        with pg_conn.transaction():
            with pg_conn.cursor() as cur:
                if truncate:
                    cur.execute('TRUNCATE TABLE "MessageLogs", "SentHistory", "Subscribers" RESTART IDENTITY')
                else:
                    for table in ("Subscribers", "SentHistory", "MessageLogs"):
                        cur.execute(f'SELECT COUNT(*) FROM "{table}"')
                        existing = cur.fetchone()[0]
                        if existing > 0:
                            raise RuntimeError(
                                f'Target table "{table}" is not empty ({existing} rows). '
                                "Pass --truncate to clear target tables before migrating."
                            )

                if subscribers:
                    cur.executemany(
                        'INSERT INTO "Subscribers" ("ChatId", "SubscribedAt", "IsActive") '
                        "VALUES (%s, %s, %s)",
                        [
                            (
                                row["ChatId"],
                                parse_timestamptz(row["SubscribedAt"]),
                                parse_bool(row["IsActive"]),
                            )
                            for row in subscribers
                        ],
                    )

                if sent_history:
                    cur.executemany(
                        'INSERT INTO "SentHistory" ('
                        '"ArtworkId", "ChatId", "PublishDate", '
                        '"IsPhotoSent", "IsAuthorQuizSent", "IsTitleQuizSent", "IsDescriptionSent", '
                        '"UpdatedAt", '
                        '"AuthorPollId", "AuthorCorrectOptionId", "AuthorSelectedOptionId", "AuthorAnsweredAt", '
                        '"TitlePollId", "TitleCorrectOptionId", "TitleSelectedOptionId", "TitleAnsweredAt"'
                        ") VALUES (%s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s)",
                        [
                            (
                                row["ArtworkId"],
                                row["ChatId"],
                                parse_date(row["PublishDate"]),
                                parse_bool(row["IsPhotoSent"]),
                                parse_bool(row["IsAuthorQuizSent"]),
                                parse_bool(row["IsTitleQuizSent"]),
                                parse_bool(row["IsDescriptionSent"]),
                                parse_timestamptz(row["UpdatedAt"]),
                                row["AuthorPollId"],
                                row["AuthorCorrectOptionId"],
                                row["AuthorSelectedOptionId"],
                                parse_timestamptz(row["AuthorAnsweredAt"]),
                                row["TitlePollId"],
                                row["TitleCorrectOptionId"],
                                row["TitleSelectedOptionId"],
                                parse_timestamptz(row["TitleAnsweredAt"]),
                            )
                            for row in sent_history
                        ],
                    )

                if message_logs:
                    cur.executemany(
                        'INSERT INTO "MessageLogs" ('
                        '"Id", "Direction", "IsSuccess", "ErrorMessage", '
                        '"ChatId", "ChatType", "ChatUsername", '
                        '"FromUserId", "FromUsername", "FromFirstName", "FromLastName", "FromIsBot", '
                        '"ToChatId", "TelegramMessageId", "UpdateId", "ReplyToMessageId", '
                        '"MessageType", "Text", "Command", "MediaFileName", "PollId", "PollOptionsJson", '
                        '"TelegramDate", "LoggedAt"'
                        ") VALUES (%s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s, %s)",
                        [
                            (
                                row["Id"],
                                row["Direction"],
                                parse_bool(row["IsSuccess"]),
                                row["ErrorMessage"],
                                row["ChatId"],
                                row["ChatType"],
                                row["ChatUsername"],
                                row["FromUserId"],
                                row["FromUsername"],
                                row["FromFirstName"],
                                row["FromLastName"],
                                parse_bool(row["FromIsBot"]),
                                row["ToChatId"],
                                row["TelegramMessageId"],
                                row["UpdateId"],
                                row["ReplyToMessageId"],
                                row["MessageType"],
                                row["Text"],
                                row["Command"],
                                row["MediaFileName"],
                                row["PollId"],
                                row["PollOptionsJson"],
                                parse_timestamptz(row["TelegramDate"]),
                                parse_timestamptz(row["LoggedAt"]),
                            )
                            for row in message_logs
                        ],
                    )

                # Reset identity sequence safely even when MessageLogs is empty.
                cur.execute(
                    """
                    SELECT setval(
                        pg_get_serial_sequence('"MessageLogs"', 'Id'),
                        COALESCE((SELECT MAX("Id") FROM "MessageLogs"), 1),
                        (SELECT COUNT(*) > 0 FROM "MessageLogs")
                    )
                    """
                )

                expected = {
                    "Subscribers": len(subscribers),
                    "SentHistory": len(sent_history),
                    "MessageLogs": len(message_logs),
                }
                for table, sqlite_count in expected.items():
                    cur.execute(f'SELECT COUNT(*) FROM "{table}"')
                    pg_count = cur.fetchone()[0]
                    if pg_count != sqlite_count:
                        raise RuntimeError(
                            f'Row count mismatch for "{table}": SQLite={sqlite_count}, PostgreSQL={pg_count}'
                        )
                    print(f'{table}: {pg_count} rows migrated and verified.')


def main() -> int:
    parser = argparse.ArgumentParser(description="Migrate SQLite bot.db to PostgreSQL")
    parser.add_argument("--sqlite", required=True, help="Path to SQLite database file")
    parser.add_argument("--postgres", required=True, help="PostgreSQL connection URI/DSN")
    parser.add_argument(
        "--truncate",
        action="store_true",
        help="Truncate target PostgreSQL tables before migrating",
    )
    args = parser.parse_args()

    migrate(args.sqlite, args.postgres, truncate=args.truncate)
    print("Migration completed successfully.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
