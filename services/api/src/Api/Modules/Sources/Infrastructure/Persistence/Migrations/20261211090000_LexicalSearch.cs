using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Modules.Sources.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Spanish full-text search over chunk text (`05`, Lexical search). The vector is a stored generated column, so it
    /// is written in the same transaction as the chunks and is not part of the EF model.
    /// </summary>
    [DbContext(typeof(SourcesDbContext))]
    [Migration("20261211090000_LexicalSearch")]
    public partial class LexicalSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS unaccent;");
            migrationBuilder.Sql("""
                CREATE TEXT SEARCH CONFIGURATION lorekeeper_spanish (COPY = pg_catalog.spanish);
                ALTER TEXT SEARCH CONFIGURATION lorekeeper_spanish
                    ALTER MAPPING FOR hword, hword_part, word WITH unaccent, spanish_stem;
                """);
            migrationBuilder.Sql("""
                ALTER TABLE source_chunks
                    ADD COLUMN search_vector tsvector
                    GENERATED ALWAYS AS (to_tsvector('lorekeeper_spanish', text)) STORED;
                CREATE INDEX ix_source_chunks_search_vector ON source_chunks USING gin (search_vector);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX IF EXISTS ix_source_chunks_search_vector;
                ALTER TABLE source_chunks DROP COLUMN IF EXISTS search_vector;
                DROP TEXT SEARCH CONFIGURATION IF EXISTS lorekeeper_spanish;
                """);
        }
    }
}
