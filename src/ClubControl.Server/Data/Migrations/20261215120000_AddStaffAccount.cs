using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClubControl.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddStaffAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Empty login and no password: no staff account, so an upgraded club logs in exactly as before (admin only).
            migrationBuilder.AddColumn<string>(
                name: "StaffLogin",
                table: "Settings",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "StaffPasswordHash",
                table: "Settings",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StaffLogin",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "StaffPasswordHash",
                table: "Settings");
        }
    }
}
