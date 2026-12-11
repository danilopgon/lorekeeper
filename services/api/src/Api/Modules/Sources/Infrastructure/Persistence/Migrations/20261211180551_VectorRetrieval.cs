using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Pgvector;

#nullable disable

namespace Api.Modules.Sources.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Embeddings per chunk with an HNSW index, and a job kind so the ingestion queue also embeds published versions
    /// (`05`, Vector retrieval). Versions already published get an embed job.
    /// </summary>
    public partial class VectorRetrieval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_source_ingestion_jobs_source_version_id",
                table: "source_ingestion_jobs");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:vector", ",,");

            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "source_ingestion_jobs",
                type: "varchar(16)",
                nullable: false,
                defaultValue: "process");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_source_chunks_id_campaign_id",
                table: "source_chunks",
                columns: new[] { "id", "campaign_id" });

            migrationBuilder.CreateTable(
                name: "source_chunk_embeddings",
                columns: table => new
                {
                    chunk_id = table.Column<Guid>(type: "uuid", nullable: false),
                    campaign_id = table.Column<Guid>(type: "uuid", nullable: false),
                    model = table.Column<string>(type: "varchar(128)", nullable: false),
                    dimensions = table.Column<int>(type: "integer", nullable: false),
                    embedding = table.Column<Vector>(type: "vector(1024)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_source_chunk_embeddings", x => x.chunk_id);
                    table.CheckConstraint("ck_source_chunk_embeddings_dimensions", "dimensions = 1024");
                    table.ForeignKey(
                        name: "fk_source_chunk_embeddings_chunk",
                        columns: x => new { x.chunk_id, x.campaign_id },
                        principalTable: "source_chunks",
                        principalColumns: new[] { "id", "campaign_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_source_ingestion_jobs_source_version_id_kind",
                table: "source_ingestion_jobs",
                columns: new[] { "source_version_id", "kind" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_source_ingestion_jobs_kind",
                table: "source_ingestion_jobs",
                sql: "kind IN ('process', 'embed')");

            migrationBuilder.CreateIndex(
                name: "IX_source_chunk_embeddings_campaign_id_model",
                table: "source_chunk_embeddings",
                columns: new[] { "campaign_id", "model" });

            migrationBuilder.CreateIndex(
                name: "IX_source_chunk_embeddings_chunk_id_campaign_id",
                table: "source_chunk_embeddings",
                columns: new[] { "chunk_id", "campaign_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_source_chunk_embeddings_vector",
                table: "source_chunk_embeddings",
                column: "embedding")
                .Annotation("Npgsql:IndexMethod", "hnsw")
                .Annotation("Npgsql:IndexOperators", new[] { "vector_cosine_ops" })
                .Annotation("Npgsql:StorageParameter:ef_construction", 64)
                .Annotation("Npgsql:StorageParameter:m", 16);

            migrationBuilder.Sql("""
                INSERT INTO source_ingestion_jobs (id, campaign_id, source_version_id, kind, state, attempts, next_attempt_at, created_at, updated_at)
                SELECT gen_random_uuid(), campaign_id, published_version_id, 'embed', 'queued', 0, now(), now(), now()
                FROM sources
                WHERE published_version_id IS NOT NULL AND removed_at IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "source_chunk_embeddings");

            // Without `kind`, a version may have one job again: keep its processing job.
            migrationBuilder.Sql("DELETE FROM source_ingestion_jobs WHERE kind = 'embed';");

            migrationBuilder.DropIndex(
                name: "IX_source_ingestion_jobs_source_version_id_kind",
                table: "source_ingestion_jobs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_source_ingestion_jobs_kind",
                table: "source_ingestion_jobs");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_source_chunks_id_campaign_id",
                table: "source_chunks");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "source_ingestion_jobs");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:vector", ",,");

            migrationBuilder.CreateIndex(
                name: "IX_source_ingestion_jobs_source_version_id",
                table: "source_ingestion_jobs",
                column: "source_version_id",
                unique: true);
        }
    }
}
