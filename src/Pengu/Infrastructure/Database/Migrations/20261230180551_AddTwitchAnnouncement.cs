using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pengu.Infrastructure.Database.Migrations;

/// <inheritdoc />
public partial class _20261230180551_AddTwitchAnnouncement : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(name: "Announcement",
                                        table: "TwitchStreams",
                                        type: "integer",
                                        nullable: false,
                                        defaultValue: 0);

        migrationBuilder.AddColumn<DateTimeOffset>(name: "AnnouncementDeadline",
                                                   table: "TwitchStreams",
                                                   type: "timestamp with time zone",
                                                   nullable: true);

        migrationBuilder.AddColumn<int>(name: "GivenUpNotificationId",
                                        table: "TwitchEvents",
                                        type: "integer",
                                        nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "Announcement",
                                    table: "TwitchStreams");

        migrationBuilder.DropColumn(name: "AnnouncementDeadline",
                                    table: "TwitchStreams");

        migrationBuilder.DropColumn(name: "GivenUpNotificationId",
                                    table: "TwitchEvents");
    }
}