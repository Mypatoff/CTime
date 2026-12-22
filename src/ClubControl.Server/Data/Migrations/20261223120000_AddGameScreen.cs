using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClubControl.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddGameScreen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Off everywhere: after the upgrade every PC keeps its normal Windows desktop until the admin ticks it.
            migrationBuilder.AddColumn<bool>(
                name: "GameScreen",
                table: "Pcs",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "BlockedProgramsCsv",
                table: "Settings",
                type: "TEXT",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GameScreen",
                table: "Pcs");

            migrationBuilder.DropColumn(
                name: "BlockedProgramsCsv",
                table: "Settings");
        }
    }
}
