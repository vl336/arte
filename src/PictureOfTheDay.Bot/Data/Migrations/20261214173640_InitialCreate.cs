using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PictureOfTheDay.Bot.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MessageLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Direction = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    IsSuccess = table.Column<bool>(type: "boolean", nullable: false),
                    ErrorMessage = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    ChatId = table.Column<long>(type: "bigint", nullable: false),
                    ChatType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ChatUsername = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    FromUserId = table.Column<long>(type: "bigint", nullable: true),
                    FromUsername = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    FromFirstName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    FromLastName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    FromIsBot = table.Column<bool>(type: "boolean", nullable: true),
                    ToChatId = table.Column<long>(type: "bigint", nullable: true),
                    TelegramMessageId = table.Column<int>(type: "integer", nullable: true),
                    UpdateId = table.Column<int>(type: "integer", nullable: true),
                    ReplyToMessageId = table.Column<int>(type: "integer", nullable: true),
                    MessageType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Text = table.Column<string>(type: "text", nullable: true),
                    Command = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    MediaFileName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    PollId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    PollOptionsJson = table.Column<string>(type: "text", nullable: true),
                    TelegramDate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LoggedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MessageLogs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SentHistory",
                columns: table => new
                {
                    ArtworkId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ChatId = table.Column<long>(type: "bigint", nullable: false),
                    PublishDate = table.Column<DateOnly>(type: "date", nullable: false),
                    IsPhotoSent = table.Column<bool>(type: "boolean", nullable: false),
                    IsAuthorQuizSent = table.Column<bool>(type: "boolean", nullable: false),
                    IsTitleQuizSent = table.Column<bool>(type: "boolean", nullable: false),
                    IsDescriptionSent = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AuthorPollId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    AuthorCorrectOptionId = table.Column<int>(type: "integer", nullable: true),
                    AuthorSelectedOptionId = table.Column<int>(type: "integer", nullable: true),
                    AuthorAnsweredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    TitlePollId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    TitleCorrectOptionId = table.Column<int>(type: "integer", nullable: true),
                    TitleSelectedOptionId = table.Column<int>(type: "integer", nullable: true),
                    TitleAnsweredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SentHistory", x => new { x.ArtworkId, x.ChatId, x.PublishDate });
                });

            migrationBuilder.CreateTable(
                name: "Subscribers",
                columns: table => new
                {
                    ChatId = table.Column<long>(type: "bigint", nullable: false),
                    SubscribedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Subscribers", x => x.ChatId);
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

            migrationBuilder.CreateIndex(
                name: "IX_SentHistory_AuthorPollId",
                table: "SentHistory",
                column: "AuthorPollId");

            migrationBuilder.CreateIndex(
                name: "IX_SentHistory_PublishDate",
                table: "SentHistory",
                column: "PublishDate");

            migrationBuilder.CreateIndex(
                name: "IX_SentHistory_TitlePollId",
                table: "SentHistory",
                column: "TitlePollId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MessageLogs");

            migrationBuilder.DropTable(
                name: "SentHistory");

            migrationBuilder.DropTable(
                name: "Subscribers");
        }
    }
}
