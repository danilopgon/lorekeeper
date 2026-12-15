using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Modules.Chat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FactCitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "fact_edited",
                table: "chat_citations",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "fact_entity",
                table: "chat_citations",
                type: "varchar(120)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "fact_id",
                table: "chat_citations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "fact_key",
                table: "chat_citations",
                type: "varchar(60)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "fact_value",
                table: "chat_citations",
                type: "varchar(300)",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_chat_citations_fact",
                table: "chat_citations",
                sql: "num_nonnulls(fact_id, fact_entity, fact_key, fact_value, fact_edited) = 0 OR (role = 'cited' AND num_nonnulls(fact_id, fact_entity, fact_key, fact_value, fact_edited) = 5)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_chat_citations_fact",
                table: "chat_citations");

            migrationBuilder.DropColumn(
                name: "fact_edited",
                table: "chat_citations");

            migrationBuilder.DropColumn(
                name: "fact_entity",
                table: "chat_citations");

            migrationBuilder.DropColumn(
                name: "fact_id",
                table: "chat_citations");

            migrationBuilder.DropColumn(
                name: "fact_key",
                table: "chat_citations");

            migrationBuilder.DropColumn(
                name: "fact_value",
                table: "chat_citations");
        }
    }
}
