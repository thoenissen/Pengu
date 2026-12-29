using System;

using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Pengu.Infrastructure.Database.Migrations;

/// <inheritdoc />
public partial class _20261229214936_AddTwitchNotifications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(name: "TwitchEvents",
                                     columns: table => new
                                                       {
                                                           MessageId = table.Column<string>(type: "text", nullable: false),
                                                           Type = table.Column<string>(type: "text", nullable: false),
                                                           Content = table.Column<string>(type: "text", nullable: false),
                                                           ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                                                           ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                                                       },
                                     constraints: table =>
                                                  {
                                                      table.PrimaryKey("PK_TwitchEvents", x => x.MessageId);
                                                  });

        migrationBuilder.CreateTable(name: "TwitchNotifications",
                                     columns: table => new
                                                       {
                                                           Id = table.Column<int>(type: "integer", nullable: false)
                                                                     .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                                                           TwitchUserId = table.Column<string>(type: "text", nullable: false),
                                                           Login = table.Column<string>(type: "text", nullable: false),
                                                           DisplayName = table.Column<string>(type: "text", nullable: false),
                                                           DiscordChannelId = table.Column<decimal>(type: "numeric(20,0)", nullable: false),
                                                           Mention = table.Column<int>(type: "integer", nullable: false),
                                                           MentionRoleId = table.Column<decimal>(type: "numeric(20,0)", nullable: true),
                                                           Text = table.Column<string>(type: "text", nullable: false),
                                                           IsPaused = table.Column<bool>(type: "boolean", nullable: false),
                                                           LastError = table.Column<string>(type: "text", nullable: true)
                                                       },
                                     constraints: table =>
                                                  {
                                                      table.PrimaryKey("PK_TwitchNotifications", x => x.Id);
                                                  });

        migrationBuilder.CreateTable(name: "TwitchStreams",
                                     columns: table => new
                                                       {
                                                           Id = table.Column<int>(type: "integer", nullable: false)
                                                                     .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                                                           NotificationId = table.Column<int>(type: "integer", nullable: false),
                                                           TwitchStreamId = table.Column<string>(type: "text", nullable: false),
                                                           Title = table.Column<string>(type: "text", nullable: false),
                                                           Game = table.Column<string>(type: "text", nullable: false),
                                                           StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                                                           LiveSince = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                                                           LastSeenLiveAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                                                           IsLive = table.Column<bool>(type: "boolean", nullable: false),
                                                           EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                                                           DiscordChannelId = table.Column<decimal>(type: "numeric(20,0)", nullable: true),
                                                           DiscordMessageId = table.Column<decimal>(type: "numeric(20,0)", nullable: true)
                                                       },
                                     constraints: table =>
                                                  {
                                                      table.PrimaryKey("PK_TwitchStreams", x => x.Id);
                                                      table.ForeignKey(name: "FK_TwitchStreams_TwitchNotifications_NotificationId",
                                                                       column: x => x.NotificationId,
                                                                       principalTable: "TwitchNotifications",
                                                                       principalColumn: "Id",
                                                                       onDelete: ReferentialAction.Cascade);
                                                  });

        migrationBuilder.CreateIndex(name: "IX_TwitchEvents_ReceivedAt",
                                     table: "TwitchEvents",
                                     column: "ReceivedAt",
                                     filter: "\"ProcessedAt\" IS NULL");

        migrationBuilder.CreateIndex(name: "IX_TwitchNotifications_TwitchUserId",
                                     table: "TwitchNotifications",
                                     column: "TwitchUserId",
                                     unique: true);

        migrationBuilder.CreateIndex(name: "IX_TwitchStreams_NotificationId",
                                     table: "TwitchStreams",
                                     column: "NotificationId",
                                     unique: true,
                                     filter: "\"IsLive\"");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "TwitchEvents");

        migrationBuilder.DropTable(name: "TwitchStreams");

        migrationBuilder.DropTable(name: "TwitchNotifications");
    }
}