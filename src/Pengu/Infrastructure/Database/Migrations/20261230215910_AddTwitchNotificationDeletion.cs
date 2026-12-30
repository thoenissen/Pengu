using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pengu.Infrastructure.Database.Migrations;

/// <inheritdoc />
public partial class _20261230215910_AddTwitchNotificationDeletion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(name: "DeletedAt",
                                                   table: "TwitchNotifications",
                                                   type: "timestamp with time zone",
                                                   nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "DeletedAt",
                                    table: "TwitchNotifications");
    }
}