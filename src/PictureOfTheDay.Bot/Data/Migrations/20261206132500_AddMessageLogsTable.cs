using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PictureOfTheDay.Bot.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddMessageLogsTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MessageLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Direction = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    IsSuccess = table.Column<bool>(type: "INTEGER", nullable: false),
                    ErrorMessage = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    ChatId = table.Column<long>(type: "INTEGER", nullable: false),
                    ChatType = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    ChatUsername = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    FromUserId = table.Column<long>(type: "INTEGER", nullable: true),
                    FromUsername = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    FromFirstName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    FromLastName = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    FromIsBot = table.Column<bool>(type: "INTEGER", nullable: true),
                    ToChatId = table.Column<long>(type: "INTEGER", nullable: true),
                    TelegramMessageId = table.Column<int>(type: "INTEGER", nullable: true),
                    UpdateId = table.Column<int>(type: "INTEGER", nullable: true),
                    ReplyToMessageId = table.Column<int>(type: "INTEGER", nullable: true),
                    MessageType = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Text = table.Column<string>(type: "TEXT", nullable: true),
                    Command = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    MediaFileName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    PollId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    PollOptionsJson = table.Column<string>(type: "TEXT", nullable: true),
                    TelegramDate = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    LoggedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MessageLogs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MessageLogs_ChatId_LoggedAt",
                table: "MessageLogs",
                columns: new[] { "ChatId", "LoggedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MessageLogs_FromUserId",
                table: "MessageLogs",
                column: "FromUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MessageLogs_LoggedAt",
                table: "MessageLogs",
                column: "LoggedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MessageLogs");
        }
    }
}
