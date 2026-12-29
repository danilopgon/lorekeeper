using Api.Common.Persistence;
using Api.Modules.Sources.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pgvector;
using Api.Modules.Sources.Infrastructure.Persistence;

namespace Api.Modules.Sources.Infrastructure.Persistence.Configurations;

internal sealed class SourceEntityTypeConfiguration : IEntityTypeConfiguration<Source>
{
    public void Configure(EntityTypeBuilder<Source> builder)
    {
        builder.ToTable("sources", table =>
        {
            table.HasCheckConstraint("ck_sources_title_length", "char_length(title) BETWEEN 1 AND 120");
            table.HasCheckConstraint("ck_sources_origin", $"origin IN ({SnakeCaseEnumConverter<SourceOrigin>.SqlList})");
            table.HasCheckConstraint("ck_sources_category", $"category IS NULL OR category IN ({SnakeCaseEnumConverter<SourceCategory>.SqlList})");
            table.HasCheckConstraint("ck_sources_knowledge_status", $"knowledge_status IN ({SnakeCaseEnumConverter<KnowledgeStatus>.SqlList})");
            table.HasCheckConstraint("ck_sources_session_number", $"session_number IS NULL OR session_number BETWEEN 0 AND {SessionNumber.Max}");
        });

        builder.HasKey(source => source.Id);
        builder.HasAlternateKey(source => new { source.Id, source.CampaignId });
        builder.HasIndex(source => new { source.CampaignId, source.CreatedAt });

        builder.Property(source => source.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(source => source.CampaignId).HasColumnName("campaign_id");
        builder.Property(source => source.Title)
            .HasColumnName("title")
            .HasColumnType("varchar(120)")
            .HasConversion(title => title.Value, value => SourceTitle.Create(value).Value!);
        builder.Property(source => source.Origin).HasColumnName("origin").HasColumnType("varchar(16)")
            .HasConversion(new SnakeCaseEnumConverter<SourceOrigin>());
        builder.Property(source => source.Category).HasColumnName("category").HasColumnType("varchar(32)")
            .HasConversion(new SnakeCaseEnumConverter<SourceCategory>());
        builder.Property(source => source.KnowledgeStatus).HasColumnName("knowledge_status").HasColumnType("varchar(16)")
            .HasConversion(new SnakeCaseEnumConverter<KnowledgeStatus>());
        builder.Property(source => source.SessionNumber).HasColumnName("session_number");
        builder.Property(source => source.PublishedVersionId).HasColumnName("published_version_id");
        builder.Property(source => source.LastPublishedAt).HasColumnName("last_published_at");
        builder.Property(source => source.RemovedAt).HasColumnName("removed_at");
        builder.Property(source => source.CreatedAt).HasColumnName("created_at");
        builder.Property(source => source.UpdatedAt).HasColumnName("updated_at");
        builder.Ignore(source => source.IsRemoved);

        builder.HasOne<SourceVersion>()
            .WithMany()
            .HasForeignKey(source => new { source.PublishedVersionId, source.CampaignId })
            .HasPrincipalKey(version => new { version.Id, version.CampaignId })
            .HasConstraintName("fk_sources_published_version")
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SourceVersionEntityTypeConfiguration : IEntityTypeConfiguration<SourceVersion>
{
    public void Configure(EntityTypeBuilder<SourceVersion> builder)
    {
        builder.ToTable("source_versions", table =>
            table.HasCheckConstraint("ck_source_versions_content_hash", "content_hash ~ '^[0-9a-f]{64}$'"));

        builder.HasKey(version => version.Id);
        builder.HasAlternateKey(version => new { version.Id, version.CampaignId });

        builder.Property(version => version.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(version => version.CampaignId).HasColumnName("campaign_id");
        builder.Property(version => version.SourceId).HasColumnName("source_id");
        builder.Property(version => version.OriginalText).HasColumnName("original_text");
        builder.Property(version => version.ContentHash).HasColumnName("content_hash").HasColumnType("char(64)");
        builder.Property(version => version.Frontmatter).HasColumnName("frontmatter");
        builder.Property(version => version.FileName).HasColumnName("file_name");
        builder.Property(version => version.CreatedAt).HasColumnName("created_at");
        builder.Property(version => version.ProposesAutomatically).HasColumnName("proposes_automatically").HasDefaultValue(true).HasSentinel(true);

        builder.HasIndex(version => new { version.CampaignId, version.ContentHash });

        builder.HasOne<Source>()
            .WithMany()
            .HasForeignKey(version => new { version.SourceId, version.CampaignId })
            .HasPrincipalKey(source => new { source.Id, source.CampaignId })
            .HasConstraintName("fk_source_versions_source")
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SourceChunkEntityTypeConfiguration : IEntityTypeConfiguration<SourceChunk>
{
    public void Configure(EntityTypeBuilder<SourceChunk> builder)
    {
        builder.ToTable("source_chunks", table =>
            table.HasCheckConstraint("ck_source_chunks_lines", "start_line >= 1 AND end_line >= start_line"));

        builder.HasKey(chunk => chunk.Id);
        builder.HasAlternateKey(chunk => new { chunk.Id, chunk.CampaignId });
        builder.HasIndex(chunk => new { chunk.SourceVersionId, chunk.Ordinal }).IsUnique();

        builder.Property(chunk => chunk.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(chunk => chunk.CampaignId).HasColumnName("campaign_id");
        builder.Property(chunk => chunk.SourceVersionId).HasColumnName("source_version_id");
        builder.Property(chunk => chunk.Ordinal).HasColumnName("ordinal");
        builder.Property(chunk => chunk.HeadingPath).HasColumnName("heading_path");
        builder.Property(chunk => chunk.StartLine).HasColumnName("start_line");
        builder.Property(chunk => chunk.EndLine).HasColumnName("end_line");
        builder.Property(chunk => chunk.Text).HasColumnName("text");

        builder.HasOne<SourceVersion>()
            .WithMany()
            .HasForeignKey(chunk => new { chunk.SourceVersionId, chunk.CampaignId })
            .HasPrincipalKey(version => new { version.Id, version.CampaignId })
            .HasConstraintName("fk_source_chunks_version")
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SourceIngestionJobEntityTypeConfiguration : IEntityTypeConfiguration<SourceIngestionJob>
{
    public void Configure(EntityTypeBuilder<SourceIngestionJob> builder)
    {
        builder.ToTable("source_ingestion_jobs", table =>
        {
            table.HasCheckConstraint("ck_source_ingestion_jobs_state", $"state IN ({SnakeCaseEnumConverter<IngestionJobState>.SqlList})");
            table.HasCheckConstraint("ck_source_ingestion_jobs_kind", $"kind IN ({SnakeCaseEnumConverter<IngestionJobKind>.SqlList})");
            table.HasCheckConstraint("ck_source_ingestion_jobs_attempts", "attempts >= 0");
        });

        builder.HasKey(job => job.Id);
        builder.HasIndex(job => new { job.SourceVersionId, job.Kind }).IsUnique();
        builder.HasIndex(job => new { job.State, job.NextAttemptAt });

        builder.Property(job => job.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(job => job.CampaignId).HasColumnName("campaign_id");
        builder.Property(job => job.SourceVersionId).HasColumnName("source_version_id");
        builder.Property(job => job.Kind).HasColumnName("kind").HasColumnType("varchar(16)")
            .HasConversion(new SnakeCaseEnumConverter<IngestionJobKind>());
        builder.Property(job => job.State).HasColumnName("state").HasColumnType("varchar(16)")
            .HasConversion(new SnakeCaseEnumConverter<IngestionJobState>());
        builder.Property(job => job.Attempts).HasColumnName("attempts");
        builder.Property(job => job.NextAttemptAt).HasColumnName("next_attempt_at");
        builder.Property(job => job.LeaseExpiresAt).HasColumnName("lease_expires_at");
        builder.Property(job => job.ErrorCode).HasColumnName("error_code").HasColumnType("varchar(64)");
        builder.Property(job => job.CreatedAt).HasColumnName("created_at");
        builder.Property(job => job.UpdatedAt).HasColumnName("updated_at").IsConcurrencyToken();

        builder.HasOne<SourceVersion>()
            .WithMany()
            .HasForeignKey(job => new { job.SourceVersionId, job.CampaignId })
            .HasPrincipalKey(version => new { version.Id, version.CampaignId })
            .HasConstraintName("fk_source_ingestion_jobs_version")
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SourceChunkEmbeddingEntityTypeConfiguration : IEntityTypeConfiguration<SourceChunkEmbedding>
{
    /// <summary>`bge-m3` is fixed at 1,024 dimensions (ADR-013); the column type enforces it.</summary>
    public const int Dimensions = 1024;

    public void Configure(EntityTypeBuilder<SourceChunkEmbedding> builder)
    {
        builder.ToTable("source_chunk_embeddings", table =>
            table.HasCheckConstraint("ck_source_chunk_embeddings_dimensions", $"dimensions = {Dimensions}"));

        builder.HasKey(embedding => embedding.ChunkId);
        builder.HasIndex(embedding => new { embedding.CampaignId, embedding.Model });
        builder.HasIndex(embedding => embedding.Vector)
            .HasDatabaseName("ix_source_chunk_embeddings_vector")
            .HasMethod("hnsw")
            .HasOperators("vector_cosine_ops")
            .HasStorageParameter("m", 16)
            .HasStorageParameter("ef_construction", 64);
        builder.Property(embedding => embedding.ChunkId).HasColumnName("chunk_id").ValueGeneratedNever();
        builder.Property(embedding => embedding.CampaignId).HasColumnName("campaign_id");
        builder.Property(embedding => embedding.Model).HasColumnName("model").HasColumnType("varchar(128)");
        builder.Property(embedding => embedding.Dimensions).HasColumnName("dimensions");
        builder.Property(embedding => embedding.Vector)
            .HasColumnName("embedding")
            .HasColumnType($"vector({Dimensions})")
            .HasConversion(
                vector => new Vector(vector),
                stored => stored.ToArray(),
                new ValueComparer<float[]>(
                    (left, right) => left!.SequenceEqual(right!),
                    vector => vector.Aggregate(0, (hash, value) => HashCode.Combine(hash, value)),
                    vector => vector.ToArray()));
        builder.HasOne<SourceChunk>()
            .WithOne()
            .HasForeignKey<SourceChunkEmbedding>(embedding => new { embedding.ChunkId, embedding.CampaignId })
            .HasPrincipalKey<SourceChunk>(chunk => new { chunk.Id, chunk.CampaignId })
            .HasConstraintName("fk_source_chunk_embeddings_chunk")
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class NotionConnectionEntityTypeConfiguration : IEntityTypeConfiguration<NotionConnection>
{
    public void Configure(EntityTypeBuilder<NotionConnection> builder)
    {
        builder.ToTable("notion_connections", table =>
            table.HasCheckConstraint("ck_notion_connections_root_page_id", NotionIds.SqlCheck("root_page_id")));

        builder.HasKey(connection => connection.CampaignId);
        builder.Property(connection => connection.CampaignId).HasColumnName("campaign_id").ValueGeneratedNever();
        builder.Property(connection => connection.RootPageId).HasColumnName("root_page_id").HasColumnType("char(36)");
        builder.Property(connection => connection.RootTitle).HasColumnName("root_title");
        builder.Property(connection => connection.ConfiguredAt).HasColumnName("configured_at");
    }
}

internal sealed class NotionSourcePageEntityTypeConfiguration : IEntityTypeConfiguration<NotionSourcePage>
{
    public void Configure(EntityTypeBuilder<NotionSourcePage> builder)
    {
        builder.ToTable("notion_pages", table =>
        {
            table.HasCheckConstraint("ck_notion_pages_notion_page_id", NotionIds.SqlCheck("notion_page_id"));
            table.HasCheckConstraint("ck_notion_pages_container_id", NotionIds.SqlCheck("container_id"));
            table.HasCheckConstraint("ck_notion_pages_parent_page_id", NotionIds.SqlCheck("parent_page_id"));
        });

        builder.HasKey(page => new { page.CampaignId, page.NotionPageId });
        builder.HasIndex(page => new { page.CampaignId, page.SourceId }).IsUnique();
        builder.HasIndex(page => new { page.CampaignId, page.ContainerId });

        builder.Property(page => page.CampaignId).HasColumnName("campaign_id");
        builder.Property(page => page.NotionPageId).HasColumnName("notion_page_id").HasColumnType("char(36)");
        builder.Property(page => page.SourceId).HasColumnName("source_id");
        builder.Property(page => page.ContainerId).HasColumnName("container_id").HasColumnType("char(36)");
        builder.Property(page => page.ParentPageId).HasColumnName("parent_page_id").HasColumnType("char(36)");
        builder.Property(page => page.NotionTitle).HasColumnName("notion_title");
        builder.Property(page => page.TitleEdited).HasColumnName("title_edited");
        builder.Property(page => page.KnowledgeStatusEdited).HasColumnName("knowledge_status_edited");
        builder.Property(page => page.SessionNumberEdited).HasColumnName("session_number_edited");
        builder.Property(page => page.ExcludedAt).HasColumnName("excluded_at");
        builder.Ignore(page => page.IsExcluded);

        builder.HasOne<Source>()
            .WithOne()
            .HasForeignKey<NotionSourcePage>(page => new { page.SourceId, page.CampaignId })
            .IsRequired(false)
            .HasPrincipalKey<Source>(source => new { source.Id, source.CampaignId })
            .HasConstraintName("fk_notion_pages_source")
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class NotionSyncRunEntityTypeConfiguration : IEntityTypeConfiguration<NotionSyncRun>
{
    public void Configure(EntityTypeBuilder<NotionSyncRun> builder)
    {
        builder.ToTable("notion_sync_runs", table =>
        {
            table.HasCheckConstraint("ck_notion_sync_runs_state", $"state IN ({SnakeCaseEnumConverter<NotionSyncRunState>.SqlList})");
            table.HasCheckConstraint("ck_notion_sync_runs_root_page_id", NotionIds.SqlCheck("root_page_id"));
            table.HasCheckConstraint(
                "ck_notion_sync_runs_counts",
                "attempts >= 0 AND pages_found >= 0 AND pages_read >= 0 AND created >= 0 AND updated >= 0 AND unchanged >= 0"
                + " AND removed >= 0 AND excluded >= 0 AND empty >= 0");
        });

        builder.HasKey(run => run.Id);

        // A campaign has at most one run that is not finished (`03`, NotionSyncRun).
        builder.HasIndex(run => run.CampaignId)
            .IsUnique()
            .HasFilter("state IN ('queued', 'reading', 'applying')")
            .HasDatabaseName("ix_notion_sync_runs_active_campaign");
        builder.HasIndex(run => new { run.State, run.NextAttemptAt });

        builder.Property(run => run.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(run => run.CampaignId).HasColumnName("campaign_id");
        builder.Property(run => run.RootPageId).HasColumnName("root_page_id").HasColumnType("char(36)");
        builder.Property(run => run.State).HasColumnName("state").HasColumnType("varchar(16)")
            .HasConversion(new SnakeCaseEnumConverter<NotionSyncRunState>());
        builder.Property(run => run.Attempts).HasColumnName("attempts");
        builder.Property(run => run.NextAttemptAt).HasColumnName("next_attempt_at");
        builder.Property(run => run.LeaseExpiresAt).HasColumnName("lease_expires_at");
        builder.Property(run => run.ClaimId).HasColumnName("claim_id");
        builder.Property(run => run.ErrorCode).HasColumnName("error_code").HasColumnType("varchar(64)");
        builder.Property(run => run.PagesFound).HasColumnName("pages_found");
        builder.Property(run => run.PagesRead).HasColumnName("pages_read");
        builder.Property(run => run.Incomplete).HasColumnName("incomplete");
        builder.Property(run => run.Created).HasColumnName("created");
        builder.Property(run => run.Updated).HasColumnName("updated");
        builder.Property(run => run.Unchanged).HasColumnName("unchanged");
        builder.Property(run => run.Removed).HasColumnName("removed");
        builder.Property(run => run.Excluded).HasColumnName("excluded");
        builder.Property(run => run.Empty).HasColumnName("empty");
        builder.Property(run => run.Warnings).HasColumnName("warnings").HasColumnType("jsonb");
        builder.Property(run => run.CreatedAt).HasColumnName("created_at");
        builder.Property(run => run.StartedAt).HasColumnName("started_at");
        builder.Property(run => run.FinishedAt).HasColumnName("finished_at");
        builder.Property(run => run.UpdatedAt).HasColumnName("updated_at");
    }
}

internal sealed class NotionStagedPageEntityTypeConfiguration : IEntityTypeConfiguration<NotionStagedPage>
{
    public void Configure(EntityTypeBuilder<NotionStagedPage> builder)
    {
        builder.ToTable("notion_staged_pages", table =>
        {
            table.HasCheckConstraint("ck_notion_staged_pages_notion_page_id", NotionIds.SqlCheck("notion_page_id"));
            table.HasCheckConstraint("ck_notion_staged_pages_container_id", NotionIds.SqlCheck("container_id"));
            table.HasCheckConstraint("ck_notion_staged_pages_parent_page_id", NotionIds.SqlCheck("parent_page_id"));
        });

        builder.HasKey(page => new { page.RunId, page.NotionPageId });
        builder.HasIndex(page => new { page.RunId, page.Ordinal }).IsUnique();

        builder.Property(page => page.RunId).HasColumnName("run_id");
        builder.Property(page => page.CampaignId).HasColumnName("campaign_id");
        builder.Property(page => page.Ordinal).HasColumnName("ordinal");
        builder.Property(page => page.NotionPageId).HasColumnName("notion_page_id").HasColumnType("char(36)");
        builder.Property(page => page.ContainerId).HasColumnName("container_id").HasColumnType("char(36)");
        builder.Property(page => page.ParentPageId).HasColumnName("parent_page_id").HasColumnType("char(36)");
        builder.Property(page => page.NotionTitle).HasColumnName("notion_title");
        builder.Property(page => page.Body).HasColumnName("body");
        builder.Property(page => page.Properties).HasColumnName("properties").HasColumnType("jsonb");
        builder.Property(page => page.Unsupported).HasColumnName("unsupported").HasColumnType("jsonb");
        builder.Property(page => page.Warnings).HasColumnName("warnings").HasColumnType("jsonb");

        builder.HasOne<NotionSyncRun>()
            .WithMany()
            .HasForeignKey(page => page.RunId)
            .HasConstraintName("fk_notion_staged_pages_run")
            .OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>Notion ids as Sources stores them: lowercase dashed UUIDs.</summary>
internal static class NotionIds
{
    public static string SqlCheck(string column) => $"{column} ~ '^[0-9a-f]{{8}}-[0-9a-f]{{4}}-[0-9a-f]{{4}}-[0-9a-f]{{4}}-[0-9a-f]{{12}}$'";
}
