using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pengu.Infrastructure.Database.Migrations;

/// <inheritdoc />
public partial class _20261231183354_AddTwitchProfileImage : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "ProfileImageAddress",
                                           table: "TwitchNotifications",
                                           type: "text",
                                           nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "ProfileImageAddress",
                                    table: "TwitchNotifications");
    }
}