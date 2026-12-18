using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TransitX.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRouteMaps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "HomeLatitude",
                schema: "tracksure",
                table: "Students",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "HomeLongitude",
                schema: "tracksure",
                table: "Students",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StopId",
                schema: "tracksure",
                table: "Students",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Direction",
                schema: "tracksure",
                table: "Schedules",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<double>(
                name: "Latitude",
                schema: "tracksure",
                table: "RouteStops",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Longitude",
                schema: "tracksure",
                table: "RouteStops",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<int[]>(
                name: "LegMeters",
                schema: "tracksure",
                table: "Routes",
                type: "integer[]",
                nullable: true);

            migrationBuilder.AddColumn<int[]>(
                name: "LegSeconds",
                schema: "tracksure",
                table: "Routes",
                type: "integer[]",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PathJson",
                schema: "tracksure",
                table: "Routes",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TimingSource",
                schema: "tracksure",
                table: "Routes",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TimingUpdatedAt",
                schema: "tracksure",
                table: "Routes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RouteId",
                schema: "tracksure",
                table: "Drivers",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Students_StopId",
                schema: "tracksure",
                table: "Students",
                column: "StopId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Students_Home",
                schema: "tracksure",
                table: "Students",
                sql: "(\"HomeLatitude\" IS NULL) = (\"HomeLongitude\" IS NULL) AND (\"HomeLatitude\" IS NULL OR (\"HomeLatitude\" BETWEEN -90 AND 90 AND \"HomeLongitude\" BETWEEN -180 AND 180))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Schedules_Direction",
                schema: "tracksure",
                table: "Schedules",
                sql: "\"Direction\" IN (0, 1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RouteStops_Location",
                schema: "tracksure",
                table: "RouteStops",
                sql: "(\"Latitude\" IS NULL) = (\"Longitude\" IS NULL) AND (\"Latitude\" IS NULL OR (\"Latitude\" BETWEEN -90 AND 90 AND \"Longitude\" BETWEEN -180 AND 180))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Routes_Legs",
                schema: "tracksure",
                table: "Routes",
                sql: "(\"LegSeconds\" IS NULL) = (\"LegMeters\" IS NULL) AND (\"LegSeconds\" IS NULL OR (cardinality(\"LegSeconds\") = cardinality(\"LegMeters\") AND cardinality(\"LegSeconds\") > 0))");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Routes_TimingSource",
                schema: "tracksure",
                table: "Routes",
                sql: "\"TimingSource\" IS NULL OR \"TimingSource\" IN ('road', 'estimate')");

            migrationBuilder.CreateIndex(
                name: "IX_Drivers_RouteId",
                schema: "tracksure",
                table: "Drivers",
                column: "RouteId");

            migrationBuilder.AddForeignKey(
                name: "FK_Drivers_Routes_RouteId",
                schema: "tracksure",
                table: "Drivers",
                column: "RouteId",
                principalSchema: "tracksure",
                principalTable: "Routes",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Students_RouteStops_StopId",
                schema: "tracksure",
                table: "Students",
                column: "StopId",
                principalSchema: "tracksure",
                principalTable: "RouteStops",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Drivers_Routes_RouteId",
                schema: "tracksure",
                table: "Drivers");

            migrationBuilder.DropForeignKey(
                name: "FK_Students_RouteStops_StopId",
                schema: "tracksure",
                table: "Students");

            migrationBuilder.DropIndex(
                name: "IX_Students_StopId",
                schema: "tracksure",
                table: "Students");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Students_Home",
                schema: "tracksure",
                table: "Students");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Schedules_Direction",
                schema: "tracksure",
                table: "Schedules");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RouteStops_Location",
                schema: "tracksure",
                table: "RouteStops");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Routes_Legs",
                schema: "tracksure",
                table: "Routes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Routes_TimingSource",
                schema: "tracksure",
                table: "Routes");

            migrationBuilder.DropIndex(
                name: "IX_Drivers_RouteId",
                schema: "tracksure",
                table: "Drivers");

            migrationBuilder.DropColumn(
                name: "HomeLatitude",
                schema: "tracksure",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "HomeLongitude",
                schema: "tracksure",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "StopId",
                schema: "tracksure",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "Direction",
                schema: "tracksure",
                table: "Schedules");

            migrationBuilder.DropColumn(
                name: "Latitude",
                schema: "tracksure",
                table: "RouteStops");

            migrationBuilder.DropColumn(
                name: "Longitude",
                schema: "tracksure",
                table: "RouteStops");

            migrationBuilder.DropColumn(
                name: "LegMeters",
                schema: "tracksure",
                table: "Routes");

            migrationBuilder.DropColumn(
                name: "LegSeconds",
                schema: "tracksure",
                table: "Routes");

            migrationBuilder.DropColumn(
                name: "PathJson",
                schema: "tracksure",
                table: "Routes");

            migrationBuilder.DropColumn(
                name: "TimingSource",
                schema: "tracksure",
                table: "Routes");

            migrationBuilder.DropColumn(
                name: "TimingUpdatedAt",
                schema: "tracksure",
                table: "Routes");

            migrationBuilder.DropColumn(
                name: "RouteId",
                schema: "tracksure",
                table: "Drivers");
        }
    }
}
