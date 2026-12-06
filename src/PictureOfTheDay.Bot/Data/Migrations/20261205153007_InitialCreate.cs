using System;
using Microsoft.EntityFrameworkCore.Migrations;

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
                name: "SentHistory",
                columns: table => new
                {
                    ArtworkId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    ChatId = table.Column<long>(type: "INTEGER", nullable: false),
                    PublishDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    IsPhotoSent = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsAuthorQuizSent = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsTitleQuizSent = table.Column<bool>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    AuthorPollId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    AuthorCorrectOptionId = table.Column<int>(type: "INTEGER", nullable: true),
                    AuthorSelectedOptionId = table.Column<int>(type: "INTEGER", nullable: true),
                    AuthorAnsweredAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    TitlePollId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    TitleCorrectOptionId = table.Column<int>(type: "INTEGER", nullable: true),
                    TitleSelectedOptionId = table.Column<int>(type: "INTEGER", nullable: true),
                    TitleAnsweredAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SentHistory", x => new { x.ArtworkId, x.ChatId, x.PublishDate });
                });

            migrationBuilder.CreateTable(
                name: "Subscribers",
                columns: table => new
                {
                    ChatId = table.Column<long>(type: "INTEGER", nullable: false),
                    SubscribedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Subscribers", x => x.ChatId);
                });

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
                name: "SentHistory");

            migrationBuilder.DropTable(
                name: "Subscribers");
        }
    }
}
