using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Modules.Sources.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NotionApply : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Staged pages have no parent before this version; no release wrote notion_pages yet, so it is empty.
            migrationBuilder.Sql("DELETE FROM notion_staged_pages;");

            migrationBuilder.AddColumn<bool>(
                name: "proposes_automatically",
                table: "source_versions",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "parent_page_id",
                table: "notion_staged_pages",
                type: "char(36)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AlterColumn<Guid>(
                name: "source_id",
                table: "notion_pages",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<string>(
                name: "parent_page_id",
                table: "notion_pages",
                type: "char(36)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddCheckConstraint(
                name: "ck_notion_staged_pages_parent_page_id",
                table: "notion_staged_pages",
                sql: "parent_page_id ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_notion_pages_parent_page_id",
                table: "notion_pages",
                sql: "parent_page_id ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Links of pages that never became a source cannot keep a required source_id.
            migrationBuilder.Sql("DELETE FROM notion_pages WHERE source_id IS NULL;");

            migrationBuilder.DropCheckConstraint(
                name: "ck_notion_staged_pages_parent_page_id",
                table: "notion_staged_pages");

            migrationBuilder.DropCheckConstraint(
                name: "ck_notion_pages_parent_page_id",
                table: "notion_pages");

            migrationBuilder.DropColumn(
                name: "proposes_automatically",
                table: "source_versions");

            migrationBuilder.DropColumn(
                name: "parent_page_id",
                table: "notion_staged_pages");

            migrationBuilder.DropColumn(
                name: "parent_page_id",
                table: "notion_pages");

            migrationBuilder.AlterColumn<Guid>(
                name: "source_id",
                table: "notion_pages",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
