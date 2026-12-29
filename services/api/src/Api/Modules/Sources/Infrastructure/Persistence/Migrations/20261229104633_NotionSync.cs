using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Modules.Sources.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NotionSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_sources_origin",
                table: "sources");

            migrationBuilder.CreateTable(
                name: "notion_connections",
                columns: table => new
                {
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    root_page_id = table.Column<string>(type: "char(36)", nullable: false),
                    root_title = table.Column<string>(type: "text", nullable: false),
                    configured_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notion_connections", x => x.campaign_id);
                    table.CheckConstraint("ck_notion_connections_root_page_id", "root_page_id ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'");
                });

            migrationBuilder.CreateTable(
                name: "notion_pages",
                columns: table => new
                {
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    notion_page_id = table.Column<string>(type: "char(36)", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    container_id = table.Column<string>(type: "char(36)", nullable: false),
                    notion_title = table.Column<string>(type: "text", nullable: false),
                    title_edited = table.Column<bool>(type: "boolean", nullable: false),
                    knowledge_status_edited = table.Column<bool>(type: "boolean", nullable: false),
                    session_number_edited = table.Column<bool>(type: "boolean", nullable: false),
                    excluded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notion_pages", x => new { x.campaign_id, x.notion_page_id });
                    table.CheckConstraint("ck_notion_pages_container_id", "container_id ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'");
                    table.CheckConstraint("ck_notion_pages_notion_page_id", "notion_page_id ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'");
                    table.ForeignKey(
                        name: "fk_notion_pages_source",
                        columns: x => new { x.source_id, x.campaign_id },
                        principalTable: "sources",
                        principalColumns: new[] { "id", "campaign_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "notion_sync_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    root_page_id = table.Column<string>(type: "char(36)", nullable: false),
                    state = table.Column<string>(type: "varchar(16)", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    lease_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    claim_id = table.Column<Guid>(type: "uuid", nullable: true),
                    error_code = table.Column<string>(type: "varchar(64)", nullable: true),
                    pages_found = table.Column<int>(type: "integer", nullable: false),
                    pages_read = table.Column<int>(type: "integer", nullable: false),
                    incomplete = table.Column<bool>(type: "boolean", nullable: false),
                    created = table.Column<int>(type: "integer", nullable: false),
                    updated = table.Column<int>(type: "integer", nullable: false),
                    unchanged = table.Column<int>(type: "integer", nullable: false),
                    removed = table.Column<int>(type: "integer", nullable: false),
                    excluded = table.Column<int>(type: "integer", nullable: false),
                    empty = table.Column<int>(type: "integer", nullable: false),
                    warnings = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notion_sync_runs", x => x.id);
                    table.CheckConstraint("ck_notion_sync_runs_counts", "attempts >= 0 AND pages_found >= 0 AND pages_read >= 0 AND created >= 0 AND updated >= 0 AND unchanged >= 0 AND removed >= 0 AND excluded >= 0 AND empty >= 0");
                    table.CheckConstraint("ck_notion_sync_runs_root_page_id", "root_page_id ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'");
                    table.CheckConstraint("ck_notion_sync_runs_state", "state IN ('queued', 'reading', 'applying', 'succeeded', 'failed')");
                });

            migrationBuilder.CreateTable(
                name: "notion_staged_pages",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    notion_page_id = table.Column<string>(type: "char(36)", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ordinal = table.Column<int>(type: "integer", nullable: false),
                    container_id = table.Column<string>(type: "char(36)", nullable: false),
                    notion_title = table.Column<string>(type: "text", nullable: false),
                    body = table.Column<string>(type: "text", nullable: true),
                    properties = table.Column<string>(type: "jsonb", nullable: false),
                    unsupported = table.Column<string>(type: "jsonb", nullable: false),
                    warnings = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notion_staged_pages", x => new { x.run_id, x.notion_page_id });
                    table.CheckConstraint("ck_notion_staged_pages_container_id", "container_id ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'");
                    table.CheckConstraint("ck_notion_staged_pages_notion_page_id", "notion_page_id ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'");
                    table.ForeignKey(
                        name: "fk_notion_staged_pages_run",
                        column: x => x.run_id,
                        principalTable: "notion_sync_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_sources_origin",
                table: "sources",
                sql: "origin IN ('file', 'paste', 'notion')");

            migrationBuilder.CreateIndex(
                name: "IX_notion_pages_campaign_id_container_id",
                table: "notion_pages",
                columns: new[] { "campaign_id", "container_id" });

            migrationBuilder.CreateIndex(
                name: "IX_notion_pages_campaign_id_source_id",
                table: "notion_pages",
                columns: new[] { "campaign_id", "source_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_notion_pages_source_id_campaign_id",
                table: "notion_pages",
                columns: new[] { "source_id", "campaign_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_notion_staged_pages_run_id_ordinal",
                table: "notion_staged_pages",
                columns: new[] { "run_id", "ordinal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_notion_sync_runs_active_campaign",
                table: "notion_sync_runs",
                column: "campaign_id",
                unique: true,
                filter: "state IN ('queued', 'reading', 'applying')");

            migrationBuilder.CreateIndex(
                name: "IX_notion_sync_runs_state_next_attempt_at",
                table: "notion_sync_runs",
                columns: new[] { "state", "next_attempt_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "notion_connections");

            migrationBuilder.DropTable(
                name: "notion_pages");

            migrationBuilder.DropTable(
                name: "notion_staged_pages");

            migrationBuilder.DropTable(
                name: "notion_sync_runs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sources_origin",
                table: "sources");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sources_origin",
                table: "sources",
                sql: "origin IN ('file', 'paste')");
        }
    }
}
