using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Modules.Chat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ContradictionMarking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int[]>(
                name: "contradiction",
                table: "chat_turns",
                type: "integer[]",
                nullable: false,
                defaultValueSql: "'{}'::integer[]");

            migrationBuilder.AddCheckConstraint(
                name: "ck_chat_turns_contradiction",
                table: "chat_turns",
                sql: "cardinality(contradiction) = 0 OR (state = 'completed' AND grounding = 'cited')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_chat_turns_contradiction",
                table: "chat_turns");

            migrationBuilder.DropColumn(
                name: "contradiction",
                table: "chat_turns");
        }
    }
}
