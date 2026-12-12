using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Modules.Chat.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialChat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "chat_threads",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "varchar(120)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_activity_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_threads", x => x.id);
                    table.UniqueConstraint("AK_chat_threads_id_campaign_id", x => new { x.id, x.campaign_id });
                    table.CheckConstraint("ck_chat_threads_title_length", "title IS NULL OR char_length(title) BETWEEN 1 AND 120");
                });

            migrationBuilder.CreateTable(
                name: "chat_turns",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    thread_id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ordinal = table.Column<int>(type: "integer", nullable: false),
                    question = table.Column<string>(type: "varchar(1000)", nullable: false),
                    state = table.Column<string>(type: "varchar(16)", nullable: false),
                    answer = table.Column<string>(type: "text", nullable: true),
                    grounding = table.Column<string>(type: "varchar(16)", nullable: true),
                    error_code = table.Column<string>(type: "varchar(64)", nullable: true),
                    model = table.Column<string>(type: "varchar(200)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_turns", x => x.id);
                    table.UniqueConstraint("AK_chat_turns_id_campaign_id", x => new { x.id, x.campaign_id });
                    table.CheckConstraint("ck_chat_turns_grounding", "grounding IS NULL OR grounding IN ('cited', 'limitation')");
                    table.CheckConstraint("ck_chat_turns_lifecycle", "(state = 'streaming' AND completed_at IS NULL AND grounding IS NULL AND error_code IS NULL) OR (state = 'completed' AND completed_at IS NOT NULL AND grounding IS NOT NULL AND error_code IS NULL) OR (state = 'failed' AND completed_at IS NOT NULL AND grounding IS NULL AND error_code IS NOT NULL)");
                    table.CheckConstraint("ck_chat_turns_ordinal", "ordinal >= 1");
                    table.CheckConstraint("ck_chat_turns_question_length", "char_length(question) BETWEEN 1 AND 1000");
                    table.CheckConstraint("ck_chat_turns_state", "state IN ('streaming', 'completed', 'failed')");
                    table.ForeignKey(
                        name: "fk_chat_turns_thread",
                        columns: x => new { x.thread_id, x.campaign_id },
                        principalTable: "chat_threads",
                        principalColumns: new[] { "id", "campaign_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "chat_citations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    turn_id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: true),
                    role = table.Column<string>(type: "varchar(16)", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    chunk_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_title = table.Column<string>(type: "varchar(120)", nullable: false),
                    knowledge_status = table.Column<string>(type: "varchar(16)", nullable: false),
                    session_number = table.Column<int>(type: "integer", nullable: true),
                    heading_path = table.Column<string[]>(type: "text[]", nullable: false),
                    start_line = table.Column<int>(type: "integer", nullable: false),
                    end_line = table.Column<int>(type: "integer", nullable: false),
                    text = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_citations", x => x.id);
                    table.CheckConstraint("ck_chat_citations_knowledge_status", "knowledge_status IN ('unknown', 'preparation', 'occurred', 'canon')");
                    table.CheckConstraint("ck_chat_citations_number", "(role = 'cited') = (number IS NOT NULL)");
                    table.CheckConstraint("ck_chat_citations_role", "role IN ('cited', 'closest')");
                    table.ForeignKey(
                        name: "fk_chat_citations_turn",
                        columns: x => new { x.turn_id, x.campaign_id },
                        principalTable: "chat_turns",
                        principalColumns: new[] { "id", "campaign_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_chat_citations_turn_id_campaign_id",
                table: "chat_citations",
                columns: new[] { "turn_id", "campaign_id" });

            migrationBuilder.CreateIndex(
                name: "IX_chat_citations_turn_id_position",
                table: "chat_citations",
                columns: new[] { "turn_id", "position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_chat_threads_campaign_id_last_activity_at",
                table: "chat_threads",
                columns: new[] { "campaign_id", "last_activity_at" });

            migrationBuilder.CreateIndex(
                name: "IX_chat_turns_thread_id_campaign_id",
                table: "chat_turns",
                columns: new[] { "thread_id", "campaign_id" });

            migrationBuilder.CreateIndex(
                name: "IX_chat_turns_thread_id_ordinal",
                table: "chat_turns",
                columns: new[] { "thread_id", "ordinal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_chat_turns_one_streaming_per_thread",
                table: "chat_turns",
                column: "thread_id",
                unique: true,
                filter: "state = 'streaming'");

            // The campaigns table belongs to the Campaigns module, so this key is written by hand, as in InitialSources.
            migrationBuilder.AddForeignKey(
                name: "fk_chat_threads_campaign",
                table: "chat_threads",
                column: "campaign_id",
                principalTable: "campaigns",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "chat_citations");

            migrationBuilder.DropTable(
                name: "chat_turns");

            migrationBuilder.DropTable(
                name: "chat_threads");
        }
    }
}
