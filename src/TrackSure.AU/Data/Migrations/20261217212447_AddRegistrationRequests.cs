using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TrackSure.AU.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRegistrationRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RegistrationRequests",
                schema: "tracksure",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    Role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Identifier = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Department = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Semester = table.Column<int>(type: "integer", nullable: true),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ApprovedByUserId = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegistrationRequests", x => x.Id);
                    table.CheckConstraint("CK_RegistrationRequests_Approval", "(\"ApprovedAt\" IS NULL) = (\"ApprovedByUserId\" IS NULL)");
                    table.CheckConstraint("CK_RegistrationRequests_Profile", "(\"Role\" = 'Student' AND \"Department\" IS NOT NULL AND \"Semester\" IS NOT NULL AND \"Semester\" > 0 AND length(\"Identifier\") <= 40)\nOR (\"Role\" = 'Driver' AND \"Department\" IS NULL AND \"Semester\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_RegistrationRequests_AspNetUsers_ApprovedByUserId",
                        column: x => x.ApprovedByUserId,
                        principalSchema: "tracksure",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RegistrationRequests_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "tracksure",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationRequests_ApprovedAt_SubmittedAt",
                schema: "tracksure",
                table: "RegistrationRequests",
                columns: new[] { "ApprovedAt", "SubmittedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationRequests_ApprovedByUserId",
                schema: "tracksure",
                table: "RegistrationRequests",
                column: "ApprovedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_RegistrationRequests_UserId",
                schema: "tracksure",
                table: "RegistrationRequests",
                column: "UserId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RegistrationRequests",
                schema: "tracksure");
        }
    }
}
