using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TransitX.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAvatarPresets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AvatarKey",
                schema: "tracksure",
                table: "AspNetUsers",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AspNetUsers_AvatarKey",
                schema: "tracksure",
                table: "AspNetUsers",
                sql: "\"AvatarKey\" IS NULL OR \"AvatarKey\" IN ('short-hair', 'beard-glasses', 'curly-hair', 'cap', 'hijab', 'long-hair')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AspNetUsers_AvatarKey",
                schema: "tracksure",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "AvatarKey",
                schema: "tracksure",
                table: "AspNetUsers");
        }
    }
}
