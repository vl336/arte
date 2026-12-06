using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PictureOfTheDay.Bot.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIsDescriptionSentToSentHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDescriptionSent",
                table: "SentHistory",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsDescriptionSent",
                table: "SentHistory");
        }
    }
}
