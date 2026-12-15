using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Modules.State.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LinkAcceptedProposalsToFacts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "accepted_fact_id",
                table: "state_proposals",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_state_facts_id_campaign_id",
                table: "state_facts",
                columns: new[] { "id", "campaign_id" });

            migrationBuilder.CreateIndex(
                name: "IX_state_proposals_accepted_fact_id_campaign_id",
                table: "state_proposals",
                columns: new[] { "accepted_fact_id", "campaign_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_state_proposals_accepted",
                table: "state_proposals",
                sql: "(state = 'accepted') = (accepted_fact_id IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "fk_state_proposals_accepted_fact",
                table: "state_proposals",
                columns: new[] { "accepted_fact_id", "campaign_id" },
                principalTable: "state_facts",
                principalColumns: new[] { "id", "campaign_id" },
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_state_proposals_accepted_fact",
                table: "state_proposals");

            migrationBuilder.DropIndex(
                name: "IX_state_proposals_accepted_fact_id_campaign_id",
                table: "state_proposals");

            migrationBuilder.DropCheckConstraint(
                name: "ck_state_proposals_accepted",
                table: "state_proposals");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_state_facts_id_campaign_id",
                table: "state_facts");

            migrationBuilder.DropColumn(
                name: "accepted_fact_id",
                table: "state_proposals");
        }
    }
}
