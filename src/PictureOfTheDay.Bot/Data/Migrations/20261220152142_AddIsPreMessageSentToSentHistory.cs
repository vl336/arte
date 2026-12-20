using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PictureOfTheDay.Bot.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIsPreMessageSentToSentHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsPreMessageSent",
                table: "SentHistory",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsPreMessageSent",
                table: "SentHistory");
        }
    }
}
