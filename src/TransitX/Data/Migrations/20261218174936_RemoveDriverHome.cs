using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TransitX.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoveDriverHome : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Drivers_Home",
                schema: "tracksure",
                table: "Drivers");

            migrationBuilder.DropColumn(
                name: "HomeLatitude",
                schema: "tracksure",
                table: "Drivers");

            migrationBuilder.DropColumn(
                name: "HomeLongitude",
                schema: "tracksure",
                table: "Drivers");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "HomeLatitude",
                schema: "tracksure",
                table: "Drivers",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "HomeLongitude",
                schema: "tracksure",
                table: "Drivers",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Drivers_Home",
                schema: "tracksure",
                table: "Drivers",
                sql: "(\"HomeLatitude\" IS NULL) = (\"HomeLongitude\" IS NULL) AND (\"HomeLatitude\" IS NULL OR (\"HomeLatitude\" BETWEEN -90 AND 90 AND \"HomeLongitude\" BETWEEN -180 AND 180))");
        }
    }
}
