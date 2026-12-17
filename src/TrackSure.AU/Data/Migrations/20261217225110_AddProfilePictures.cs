using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TrackSure.AU.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProfilePictures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProfilePictures",
                schema: "tracksure",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "text", nullable: false),
                    Content = table.Column<byte[]>(type: "bytea", nullable: false),
                    ContentType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfilePictures", x => x.UserId);
                    table.CheckConstraint("CK_ProfilePictures_ContentType", "\"ContentType\" IN ('image/jpeg', 'image/png', 'image/webp')");
                    table.CheckConstraint("CK_ProfilePictures_Size", "octet_length(\"Content\") BETWEEN 1 AND 1048576");
                    table.ForeignKey(
                        name: "FK_ProfilePictures_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "tracksure",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProfilePictures",
                schema: "tracksure");
        }
    }
}
