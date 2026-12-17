using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrackSure.AU.Data.Migrations
{
    /// <inheritdoc />
    public partial class ProtectTripAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE SCHEMA IF NOT EXISTS extensions;
                CREATE EXTENSION IF NOT EXISTS btree_gist WITH SCHEMA extensions;

                ALTER TABLE tracksure."Trips"
                ADD CONSTRAINT "EX_Trips_BusAssignment" EXCLUDE USING gist (
                    "BusId" WITH =,
                    (tsrange("TripDate" + "StartTime",
                        "TripDate" + "EndTime" + CASE WHEN "EndTime" < "StartTime"
                            THEN INTERVAL '1 day' ELSE INTERVAL '0 days' END, '[)')) WITH &&
                ) WHERE ("Status" IN ('Scheduled', 'InProgress'));

                ALTER TABLE tracksure."Trips"
                ADD CONSTRAINT "EX_Trips_DriverAssignment" EXCLUDE USING gist (
                    "DriverId" WITH =,
                    (tsrange("TripDate" + "StartTime",
                        "TripDate" + "EndTime" + CASE WHEN "EndTime" < "StartTime"
                            THEN INTERVAL '1 day' ELSE INTERVAL '0 days' END, '[)')) WITH &&
                ) WHERE ("Status" IN ('Scheduled', 'InProgress'));

                CREATE UNIQUE INDEX "IX_Trips_OneOngoingTripPerBus"
                    ON tracksure."Trips" ("BusId") WHERE "Status" = 'InProgress';
                CREATE UNIQUE INDEX "IX_Trips_OneOngoingTripPerDriver"
                    ON tracksure."Trips" ("DriverId") WHERE "Status" = 'InProgress';
                """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX tracksure."IX_Trips_OneOngoingTripPerBus";
                DROP INDEX tracksure."IX_Trips_OneOngoingTripPerDriver";
                ALTER TABLE tracksure."Trips" DROP CONSTRAINT "EX_Trips_BusAssignment";
                ALTER TABLE tracksure."Trips" DROP CONSTRAINT "EX_Trips_DriverAssignment";
                """);

        }
    }
}
