using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrackSure.AU.Data.Migrations
{
    /// <inheritdoc />
    public partial class TrackTripBoardingLists : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TripStudents",
                schema: "tracksure",
                columns: table => new
                {
                    TripId = table.Column<int>(type: "integer", nullable: false),
                    StudentId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TripStudents", x => new { x.TripId, x.StudentId });
                    table.ForeignKey(
                        name: "FK_TripStudents_Students_StudentId",
                        column: x => x.StudentId,
                        principalSchema: "tracksure",
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TripStudents_Trips_TripId",
                        column: x => x.TripId,
                        principalSchema: "tracksure",
                        principalTable: "Trips",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TripStudents_StudentId",
                schema: "tracksure",
                table: "TripStudents",
                column: "StudentId");

            migrationBuilder.Sql("""
                INSERT INTO tracksure."TripStudents" ("TripId", "StudentId")
                SELECT "TripId", "StudentId" FROM tracksure."Attendance"
                UNION
                SELECT trip."Id", student."Id"
                FROM tracksure."Trips" trip
                JOIN tracksure."Students" student ON student."RouteId" = trip."RouteId"
                JOIN tracksure."AspNetUsers" account ON account."Id" = student."UserId"
                WHERE trip."Status" = 'InProgress' AND account."IsActive";
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_Attendance_TripStudents_TripId_StudentId",
                schema: "tracksure",
                table: "Attendance",
                columns: new[] { "TripId", "StudentId" },
                principalSchema: "tracksure",
                principalTable: "TripStudents",
                principalColumns: new[] { "TripId", "StudentId" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Attendance_TripStudents_TripId_StudentId",
                schema: "tracksure",
                table: "Attendance");

            migrationBuilder.DropTable(
                name: "TripStudents",
                schema: "tracksure");
        }
    }
}
