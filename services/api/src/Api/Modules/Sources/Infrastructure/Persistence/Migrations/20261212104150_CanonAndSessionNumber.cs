using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Modules.Sources.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CanonAndSessionNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_sources_knowledge_status",
                table: "sources");

            migrationBuilder.AddColumn<int>(
                name: "session_number",
                table: "sources",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_sources_knowledge_status",
                table: "sources",
                sql: "knowledge_status IN ('unknown', 'preparation', 'occurred', 'canon')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sources_session_number",
                table: "sources",
                sql: "session_number IS NULL OR session_number BETWEEN 0 AND 9999");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_sources_knowledge_status",
                table: "sources");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sources_session_number",
                table: "sources");

            migrationBuilder.DropColumn(
                name: "session_number",
                table: "sources");

            // The earlier schema has no canon status; a rollback keeps those sources as unknown, never as another status.
            migrationBuilder.Sql("UPDATE sources SET knowledge_status = 'unknown' WHERE knowledge_status = 'canon';");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sources_knowledge_status",
                table: "sources",
                sql: "knowledge_status IN ('unknown', 'preparation', 'occurred')");
        }
    }
}
