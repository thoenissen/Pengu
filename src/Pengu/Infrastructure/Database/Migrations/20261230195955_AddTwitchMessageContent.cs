using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pengu.Infrastructure.Database.Migrations;

/// <inheritdoc />
public partial class _20261230195955_AddTwitchMessageContent : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(name: "IsMessageLive",
                                         table: "TwitchStreams",
                                         type: "boolean",
                                         nullable: false,
                                         defaultValue: false);

        migrationBuilder.AddColumn<string>(name: "MessageBoxArtAddress",
                                           table: "TwitchStreams",
                                           type: "text",
                                           nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(name: "MessageEndedAt",
                                                   table: "TwitchStreams",
                                                   type: "timestamp with time zone",
                                                   nullable: true);

        migrationBuilder.AddColumn<string>(name: "MessageGame",
                                           table: "TwitchStreams",
                                           type: "text",
                                           nullable: true);

        migrationBuilder.AddColumn<string>(name: "MessagePreviewAddress",
                                           table: "TwitchStreams",
                                           type: "text",
                                           nullable: true);

        migrationBuilder.AddColumn<string>(name: "MessageTitle",
                                           table: "TwitchStreams",
                                           type: "text",
                                           nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(name: "MessageUpdatedAt",
                                                   table: "TwitchStreams",
                                                   type: "timestamp with time zone",
                                                   nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "IsMessageLive",
                                    table: "TwitchStreams");

        migrationBuilder.DropColumn(name: "MessageBoxArtAddress",
                                    table: "TwitchStreams");

        migrationBuilder.DropColumn(name: "MessageEndedAt",
                                    table: "TwitchStreams");

        migrationBuilder.DropColumn(name: "MessageGame",
                                    table: "TwitchStreams");

        migrationBuilder.DropColumn(name: "MessagePreviewAddress",
                                    table: "TwitchStreams");

        migrationBuilder.DropColumn(name: "MessageTitle",
                                    table: "TwitchStreams");

        migrationBuilder.DropColumn(name: "MessageUpdatedAt",
                                    table: "TwitchStreams");
    }
}