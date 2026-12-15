using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Modules.State.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "state_activation",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    enabled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_state_activation", x => x.id);
                    table.CheckConstraint("ck_state_activation_single", "id = 1");
                });

            migrationBuilder.CreateTable(
                name: "state_entities",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "varchar(16)", nullable: false),
                    name = table.Column<string>(type: "varchar(120)", nullable: false),
                    aliases = table.Column<string[]>(type: "text[]", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_state_entities", x => x.id);
                    table.UniqueConstraint("AK_state_entities_id_campaign_id", x => new { x.id, x.campaign_id });
                    table.CheckConstraint("ck_state_entities_kind", "kind IN ('npc', 'place', 'faction', 'item')");
                    table.CheckConstraint("ck_state_entities_name_length", "char_length(name) BETWEEN 1 AND 120");
                });

            migrationBuilder.CreateTable(
                name: "state_proposal_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "varchar(16)", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    lease_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    claim_id = table.Column<Guid>(type: "uuid", nullable: true),
                    error_code = table.Column<string>(type: "varchar(64)", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_state_proposal_runs", x => x.id);
                    table.CheckConstraint("ck_state_proposal_runs_attempts", "attempts >= 0");
                    table.CheckConstraint("ck_state_proposal_runs_claim", "(state = 'processing') = (claim_id IS NOT NULL) AND (claim_id IS NULL) = (lease_expires_at IS NULL)");
                    table.CheckConstraint("ck_state_proposal_runs_error", "(state = 'failed') = (error_code IS NOT NULL)");
                    table.CheckConstraint("ck_state_proposal_runs_state", "state IN ('queued', 'processing', 'succeeded', 'failed')");
                });

            migrationBuilder.CreateTable(
                name: "state_seen_source_versions",
                columns: table => new
                {
                    source_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_state_seen_source_versions", x => x.source_version_id);
                });

            migrationBuilder.CreateTable(
                name: "state_entity_names",
                columns: table => new
                {
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    match_form = table.Column<string>(type: "text", nullable: false),
                    entity_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_state_entity_names", x => new { x.campaign_id, x.match_form });
                    table.ForeignKey(
                        name: "fk_state_entity_names_entity",
                        columns: x => new { x.entity_id, x.campaign_id },
                        principalTable: "state_entities",
                        principalColumns: new[] { "id", "campaign_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "state_facts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    entity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "varchar(60)", nullable: false),
                    value = table.Column<string>(type: "varchar(300)", nullable: false),
                    session_number = table.Column<int>(type: "integer", nullable: false),
                    knowledge_status = table.Column<string>(type: "varchar(16)", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    edited = table.Column<bool>(type: "boolean", nullable: false),
                    kept_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kept_removal = table.Column<bool>(type: "boolean", nullable: false),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    chunk_id = table.Column<Guid>(type: "uuid", nullable: false),
                    end_line = table.Column<int>(type: "integer", nullable: false),
                    heading_path = table.Column<string[]>(type: "text[]", nullable: false),
                    source_title = table.Column<string>(type: "varchar(120)", nullable: false),
                    start_line = table.Column<int>(type: "integer", nullable: false),
                    text = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_state_facts", x => x.id);
                    table.CheckConstraint("ck_state_facts_key_length", "char_length(key) BETWEEN 1 AND 60");
                    table.CheckConstraint("ck_state_facts_knowledge_status", "knowledge_status IN ('occurred', 'canon')");
                    table.CheckConstraint("ck_state_facts_value_length", "char_length(value) BETWEEN 1 AND 300");
                    table.ForeignKey(
                        name: "fk_state_facts_entity",
                        columns: x => new { x.entity_id, x.campaign_id },
                        principalTable: "state_entities",
                        principalColumns: new[] { "id", "campaign_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "state_proposals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entity_name = table.Column<string>(type: "varchar(120)", nullable: false),
                    kind = table.Column<string>(type: "varchar(16)", nullable: false),
                    key = table.Column<string>(type: "varchar(60)", nullable: false),
                    value = table.Column<string>(type: "varchar(300)", nullable: false),
                    matched_entity_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ordinal = table.Column<int>(type: "integer", nullable: false),
                    session_number = table.Column<int>(type: "integer", nullable: false),
                    knowledge_status = table.Column<string>(type: "varchar(16)", nullable: false),
                    state = table.Column<string>(type: "varchar(16)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    chunk_id = table.Column<Guid>(type: "uuid", nullable: false),
                    end_line = table.Column<int>(type: "integer", nullable: false),
                    heading_path = table.Column<string[]>(type: "text[]", nullable: false),
                    source_title = table.Column<string>(type: "varchar(120)", nullable: false),
                    start_line = table.Column<int>(type: "integer", nullable: false),
                    text = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_state_proposals", x => x.id);
                    table.CheckConstraint("ck_state_proposals_decided", "(state = 'pending') = (decided_at IS NULL)");
                    table.CheckConstraint("ck_state_proposals_key_length", "char_length(key) BETWEEN 1 AND 60");
                    table.CheckConstraint("ck_state_proposals_kind", "kind IN ('npc', 'place', 'faction', 'item')");
                    table.CheckConstraint("ck_state_proposals_knowledge_status", "knowledge_status IN ('occurred', 'canon')");
                    table.CheckConstraint("ck_state_proposals_state", "state IN ('pending', 'accepted', 'rejected')");
                    table.CheckConstraint("ck_state_proposals_value_length", "char_length(value) BETWEEN 1 AND 300");
                });

            migrationBuilder.CreateIndex(
                name: "IX_state_entities_campaign_id",
                table: "state_entities",
                column: "campaign_id");

            migrationBuilder.CreateIndex(
                name: "IX_state_entity_names_entity_id_campaign_id",
                table: "state_entity_names",
                columns: new[] { "entity_id", "campaign_id" });

            migrationBuilder.CreateIndex(
                name: "IX_state_facts_campaign_id_source_id",
                table: "state_facts",
                columns: new[] { "campaign_id", "source_id" });

            migrationBuilder.CreateIndex(
                name: "IX_state_facts_entity_id_campaign_id",
                table: "state_facts",
                columns: new[] { "entity_id", "campaign_id" });

            migrationBuilder.CreateIndex(
                name: "IX_state_facts_entity_id_key",
                table: "state_facts",
                columns: new[] { "entity_id", "key" });

            migrationBuilder.CreateIndex(
                name: "IX_state_proposal_runs_source_version_id",
                table: "state_proposal_runs",
                column: "source_version_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_state_proposal_runs_state_next_attempt_at",
                table: "state_proposal_runs",
                columns: new[] { "state", "next_attempt_at" });

            migrationBuilder.CreateIndex(
                name: "IX_state_proposals_campaign_id_source_id",
                table: "state_proposals",
                columns: new[] { "campaign_id", "source_id" });

            migrationBuilder.CreateIndex(
                name: "IX_state_proposals_matched_entity_id_campaign_id",
                table: "state_proposals",
                columns: new[] { "matched_entity_id", "campaign_id" });

            // EF cannot name the columns to clear: deleting an entity unmatches its proposals without touching their campaign.
            migrationBuilder.Sql(
                """
                ALTER TABLE state_proposals ADD CONSTRAINT fk_state_proposals_matched_entity
                FOREIGN KEY (matched_entity_id, campaign_id) REFERENCES state_entities (id, campaign_id)
                ON DELETE SET NULL (matched_entity_id);
                """);

            // The campaigns table belongs to the Campaigns module, so these keys are written by hand, as in InitialSources.
            foreach (var table in new[] { "state_entities", "state_proposals", "state_proposal_runs", "state_seen_source_versions" })
            {
                migrationBuilder.AddForeignKey(
                    name: $"fk_{table}_campaign",
                    table: table,
                    column: "campaign_id",
                    principalTable: "campaigns",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            }

            // State's cut-off: sources published before this moment never propose on their own (`03`, StateProposalRun).
            migrationBuilder.Sql("INSERT INTO state_activation (id, enabled_at) VALUES (1, now());");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "state_activation");

            migrationBuilder.DropTable(
                name: "state_entity_names");

            migrationBuilder.DropTable(
                name: "state_facts");

            migrationBuilder.DropTable(
                name: "state_proposal_runs");

            migrationBuilder.DropTable(
                name: "state_proposals");

            migrationBuilder.DropTable(
                name: "state_seen_source_versions");

            migrationBuilder.DropTable(
                name: "state_entities");
        }
    }
}
