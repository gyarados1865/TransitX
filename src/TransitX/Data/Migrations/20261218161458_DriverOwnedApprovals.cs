using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TransitX.Data.Migrations
{
    /// <inheritdoc />
    public partial class DriverOwnedApprovals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Drivers_RouteId",
                schema: "tracksure",
                table: "Drivers");

            migrationBuilder.AddColumn<string>(
                name: "Approval",
                schema: "tracksure",
                table: "Trips",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Approved");

            migrationBuilder.AddColumn<string>(
                name: "ReviewNote",
                schema: "tracksure",
                table: "Trips",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReviewedAt",
                schema: "tracksure",
                table: "Trips",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SubmittedAt",
                schema: "tracksure",
                table: "Trips",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Approval",
                schema: "tracksure",
                table: "Schedules",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Approved");

            migrationBuilder.AddColumn<string>(
                name: "ReviewNote",
                schema: "tracksure",
                table: "Schedules",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReviewedAt",
                schema: "tracksure",
                table: "Schedules",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SubmittedAt",
                schema: "tracksure",
                table: "Schedules",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Approval",
                schema: "tracksure",
                table: "Routes",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Approved");

            migrationBuilder.AddColumn<string>(
                name: "ReviewNote",
                schema: "tracksure",
                table: "Routes",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReviewedAt",
                schema: "tracksure",
                table: "Routes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SubmittedAt",
                schema: "tracksure",
                table: "Routes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "HomeLatitude",
                schema: "tracksure",
                table: "RegistrationRequests",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "HomeLongitude",
                schema: "tracksure",
                table: "RegistrationRequests",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BusId",
                schema: "tracksure",
                table: "Drivers",
                type: "integer",
                nullable: true);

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

            migrationBuilder.CreateIndex(
                name: "IX_Trips_Approval",
                schema: "tracksure",
                table: "Trips",
                column: "Approval");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Trips_Approval",
                schema: "tracksure",
                table: "Trips",
                sql: "\"Approval\" IN ('Pending', 'Approved', 'Rejected')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Trips_RunsWhenApproved",
                schema: "tracksure",
                table: "Trips",
                sql: "\"Status\" IN ('Scheduled', 'Cancelled') OR \"Approval\" = 'Approved'");

            migrationBuilder.CreateIndex(
                name: "IX_Schedules_Approval",
                schema: "tracksure",
                table: "Schedules",
                column: "Approval");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Schedules_ActiveWhenApproved",
                schema: "tracksure",
                table: "Schedules",
                sql: "NOT \"IsActive\" OR \"Approval\" = 'Approved'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Schedules_Approval",
                schema: "tracksure",
                table: "Schedules",
                sql: "\"Approval\" IN ('Pending', 'Approved', 'Rejected')");

            migrationBuilder.CreateIndex(
                name: "IX_Routes_Approval",
                schema: "tracksure",
                table: "Routes",
                column: "Approval");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Routes_ActiveWhenApproved",
                schema: "tracksure",
                table: "Routes",
                sql: "NOT \"IsActive\" OR \"Approval\" = 'Approved'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Routes_Approval",
                schema: "tracksure",
                table: "Routes",
                sql: "\"Approval\" IN ('Draft', 'Pending', 'Approved', 'Rejected')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RegistrationRequests_Home",
                schema: "tracksure",
                table: "RegistrationRequests",
                sql: "(\"HomeLatitude\" IS NULL) = (\"HomeLongitude\" IS NULL) AND (\"HomeLatitude\" IS NULL OR (\"HomeLatitude\" BETWEEN -90 AND 90 AND \"HomeLongitude\" BETWEEN -180 AND 180))");

            migrationBuilder.CreateIndex(
                name: "IX_Drivers_BusId",
                schema: "tracksure",
                table: "Drivers",
                column: "BusId",
                unique: true);

            // Everything that existed before approvals was set up by the office, so it stays in service. Records the office
            // had already taken out of service start as not approved. New records always state their approval.
            migrationBuilder.Sql("""
                UPDATE tracksure."Routes" SET "Approval" = 'Rejected', "ReviewNote" = 'Out of service before route approvals began.'
                WHERE NOT "IsActive";
                UPDATE tracksure."Schedules" SET "Approval" = 'Rejected', "ReviewNote" = 'Out of service before schedule approvals began.'
                WHERE NOT "IsActive";
                ALTER TABLE tracksure."Routes" ALTER COLUMN "Approval" DROP DEFAULT;
                ALTER TABLE tracksure."Schedules" ALTER COLUMN "Approval" DROP DEFAULT;
                ALTER TABLE tracksure."Trips" ALTER COLUMN "Approval" DROP DEFAULT;

                -- Each route now belongs to one driver: keep the earliest driver on a shared route.
                UPDATE tracksure."Drivers" driver SET "RouteId" = NULL
                WHERE EXISTS (SELECT 1 FROM tracksure."Drivers" other
                              WHERE other."RouteId" = driver."RouteId" AND other."Id" < driver."Id");
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Drivers_RouteId",
                schema: "tracksure",
                table: "Drivers",
                column: "RouteId",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Drivers_Home",
                schema: "tracksure",
                table: "Drivers",
                sql: "(\"HomeLatitude\" IS NULL) = (\"HomeLongitude\" IS NULL) AND (\"HomeLatitude\" IS NULL OR (\"HomeLatitude\" BETWEEN -90 AND 90 AND \"HomeLongitude\" BETWEEN -180 AND 180))");

            migrationBuilder.AddForeignKey(
                name: "FK_Drivers_Buses_BusId",
                schema: "tracksure",
                table: "Drivers",
                column: "BusId",
                principalSchema: "tracksure",
                principalTable: "Buses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Give each active driver a bus: the one they drove most recently if it is free, otherwise any free active bus.
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    driver_id integer;
                    bus_id integer;
                BEGIN
                    FOR driver_id IN
                        SELECT driver."Id" FROM tracksure."Drivers" driver
                        JOIN tracksure."AspNetUsers" account ON account."Id" = driver."UserId"
                        WHERE driver."IsActive" AND account."IsActive" AND driver."BusId" IS NULL
                        ORDER BY driver."Id"
                    LOOP
                        SELECT trip."BusId" INTO bus_id
                        FROM tracksure."Trips" trip
                        JOIN tracksure."Buses" bus ON bus."Id" = trip."BusId"
                        WHERE trip."DriverId" = driver_id AND bus."Status" = 'Active'
                          AND NOT EXISTS (SELECT 1 FROM tracksure."Drivers" other WHERE other."BusId" = trip."BusId")
                        ORDER BY trip."TripDate" DESC, trip."StartTime" DESC
                        LIMIT 1;

                        IF bus_id IS NULL THEN
                            SELECT bus."Id" INTO bus_id
                            FROM tracksure."Buses" bus
                            WHERE bus."Status" = 'Active'
                              AND NOT EXISTS (SELECT 1 FROM tracksure."Drivers" other WHERE other."BusId" = bus."Id")
                            ORDER BY bus."Id"
                            LIMIT 1;
                        END IF;

                        IF bus_id IS NOT NULL THEN
                            UPDATE tracksure."Drivers" SET "BusId" = bus_id WHERE "Id" = driver_id;
                        END IF;
                    END LOOP;
                END $$;
                """);

            // A rejected trip no longer holds its bus and driver for that time.
            migrationBuilder.Sql(TripAssignments("AND \"Approval\" <> 'Rejected'"));
        }

        /// <summary>The overlap rules for a bus and a driver, limited to trips that still hold their time slot.</summary>
        private static string TripAssignments(string extraCondition) => $"""
            ALTER TABLE tracksure."Trips" DROP CONSTRAINT "EX_Trips_BusAssignment";
            ALTER TABLE tracksure."Trips" DROP CONSTRAINT "EX_Trips_DriverAssignment";

            ALTER TABLE tracksure."Trips"
            ADD CONSTRAINT "EX_Trips_BusAssignment" EXCLUDE USING gist (
                "BusId" WITH =,
                (tsrange("TripDate" + "StartTime",
                    "TripDate" + "EndTime" + CASE WHEN "EndTime" < "StartTime"
                        THEN INTERVAL '1 day' ELSE INTERVAL '0 days' END, '[)')) WITH &&
            ) WHERE ("Status" IN ('Scheduled', 'InProgress') {extraCondition});

            ALTER TABLE tracksure."Trips"
            ADD CONSTRAINT "EX_Trips_DriverAssignment" EXCLUDE USING gist (
                "DriverId" WITH =,
                (tsrange("TripDate" + "StartTime",
                    "TripDate" + "EndTime" + CASE WHEN "EndTime" < "StartTime"
                        THEN INTERVAL '1 day' ELSE INTERVAL '0 days' END, '[)')) WITH &&
            ) WHERE ("Status" IN ('Scheduled', 'InProgress') {extraCondition});
            """;

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(TripAssignments(""));

            migrationBuilder.DropForeignKey(
                name: "FK_Drivers_Buses_BusId",
                schema: "tracksure",
                table: "Drivers");

            migrationBuilder.DropIndex(
                name: "IX_Trips_Approval",
                schema: "tracksure",
                table: "Trips");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Trips_Approval",
                schema: "tracksure",
                table: "Trips");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Trips_RunsWhenApproved",
                schema: "tracksure",
                table: "Trips");

            migrationBuilder.DropIndex(
                name: "IX_Schedules_Approval",
                schema: "tracksure",
                table: "Schedules");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Schedules_ActiveWhenApproved",
                schema: "tracksure",
                table: "Schedules");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Schedules_Approval",
                schema: "tracksure",
                table: "Schedules");

            migrationBuilder.DropIndex(
                name: "IX_Routes_Approval",
                schema: "tracksure",
                table: "Routes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Routes_ActiveWhenApproved",
                schema: "tracksure",
                table: "Routes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Routes_Approval",
                schema: "tracksure",
                table: "Routes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RegistrationRequests_Home",
                schema: "tracksure",
                table: "RegistrationRequests");

            migrationBuilder.DropIndex(
                name: "IX_Drivers_BusId",
                schema: "tracksure",
                table: "Drivers");

            migrationBuilder.DropIndex(
                name: "IX_Drivers_RouteId",
                schema: "tracksure",
                table: "Drivers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Drivers_Home",
                schema: "tracksure",
                table: "Drivers");

            migrationBuilder.DropColumn(
                name: "Approval",
                schema: "tracksure",
                table: "Trips");

            migrationBuilder.DropColumn(
                name: "ReviewNote",
                schema: "tracksure",
                table: "Trips");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                schema: "tracksure",
                table: "Trips");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                schema: "tracksure",
                table: "Trips");

            migrationBuilder.DropColumn(
                name: "Approval",
                schema: "tracksure",
                table: "Schedules");

            migrationBuilder.DropColumn(
                name: "ReviewNote",
                schema: "tracksure",
                table: "Schedules");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                schema: "tracksure",
                table: "Schedules");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                schema: "tracksure",
                table: "Schedules");

            migrationBuilder.DropColumn(
                name: "Approval",
                schema: "tracksure",
                table: "Routes");

            migrationBuilder.DropColumn(
                name: "ReviewNote",
                schema: "tracksure",
                table: "Routes");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                schema: "tracksure",
                table: "Routes");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                schema: "tracksure",
                table: "Routes");

            migrationBuilder.DropColumn(
                name: "HomeLatitude",
                schema: "tracksure",
                table: "RegistrationRequests");

            migrationBuilder.DropColumn(
                name: "HomeLongitude",
                schema: "tracksure",
                table: "RegistrationRequests");

            migrationBuilder.DropColumn(
                name: "BusId",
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

            migrationBuilder.CreateIndex(
                name: "IX_Drivers_RouteId",
                schema: "tracksure",
                table: "Drivers",
                column: "RouteId");
        }
    }
}
