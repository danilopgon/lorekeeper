using Api.Common.Persistence;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.FindContentMatches;
using Api.Modules.Sources.Application.GetSourceText;
using Api.Modules.Sources.Application.PublishedSources;
using Api.Modules.Sources.Application.ResolveCitedSource;
using Api.Modules.Sources.Application.SearchSources;
using Api.Modules.Sources.Domain;
using Api.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Pgvector;

namespace Api.Modules.Sources.Infrastructure.Persistence;

public sealed class SourceQueries(SourcesDbContext dbContext) : ISourceQueries
{
    public async Task<IReadOnlyList<SourceDto>> ListAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var rows = await Rows(Live(campaignId)
                .OrderByDescending(source => source.CreatedAt)
                .ThenByDescending(source => source.Id))
            .ToListAsync(cancellationToken);

        return rows.Select(row => row.ToDto()).ToList();
    }

    public async Task<SourceDto?> GetAsync(Guid campaignId, Guid sourceId, CancellationToken cancellationToken)
    {
        var row = await Rows(Live(campaignId).Where(source => source.Id == sourceId)).SingleOrDefaultAsync(cancellationToken);
        return row?.ToDto();
    }

    public async Task<IReadOnlyList<ContentMatchDto>> FindContentMatchesAsync(Guid campaignId, IReadOnlyList<string> hashes, CancellationToken cancellationToken)
    {
        var rows = await (
                from version in dbContext.Versions.AsNoTracking()
                join source in Live(campaignId) on new { Id = version.SourceId, version.CampaignId } equals new { source.Id, source.CampaignId }
                where version.CampaignId == campaignId && hashes.Contains(version.ContentHash)
                orderby source.CreatedAt descending, source.Id
                select new { version.ContentHash, source.Id, source.Title })
            .ToListAsync(cancellationToken);

        return rows
            .DistinctBy(row => (row.ContentHash, row.Id))
            .Select(row => new ContentMatchDto(row.ContentHash, CanonicalUuid.Format(row.Id), row.Title.Value))
            .ToList();
    }

    public async Task<IReadOnlyList<RetrievedChunk>> SearchAsync(Guid campaignId, string query, int limit, CancellationToken cancellationToken)
    {
        // The words are combined with OR so a question still finds fragments holding only some of them; cover density
        // ranks fragments with more of the words, closer together, first (`05`, Lexical search).
        var rows = await dbContext.Database.SqlQuery<SearchRow>($"""
                SELECT c.id AS "ChunkId", s.id AS "SourceId", c.source_version_id AS "SourceVersionId", s.title AS "SourceTitle",
                       s.knowledge_status AS "KnowledgeStatus", s.session_number AS "SessionNumber", c.heading_path AS "HeadingPath",
                       c.start_line AS "StartLine", c.end_line AS "EndLine", c.text AS "Text", s.last_published_at AS "PublishedAt"
                FROM source_chunks c
                JOIN sources s ON s.published_version_id = c.source_version_id AND s.campaign_id = c.campaign_id
                CROSS JOIN LATERAL (
                    SELECT replace(plainto_tsquery('lorekeeper_spanish', {query})::text, ' & ', ' | ')::tsquery AS words
                ) q
                WHERE c.campaign_id = {campaignId} AND s.campaign_id = {campaignId} AND s.removed_at IS NULL
                  AND c.search_vector @@ q.words
                ORDER BY ts_rank_cd(c.search_vector, q.words) DESC, s.created_at DESC, s.id, c.ordinal
                LIMIT {limit}
                """)
            .ToListAsync(cancellationToken);

        return rows.Select(ToSearchResult).ToList();
    }

    public async Task<IReadOnlyList<RetrievedChunk>> ChunksOfSessionsAsync(
        Guid campaignId, IReadOnlyList<int> sessionNumbers, int limit, CancellationToken cancellationToken)
    {
        var sessions = sessionNumbers.ToArray();
        var rows = await dbContext.Database.SqlQuery<SearchRow>($"""
                SELECT c.id AS "ChunkId", s.id AS "SourceId", c.source_version_id AS "SourceVersionId", s.title AS "SourceTitle",
                       s.knowledge_status AS "KnowledgeStatus", s.session_number AS "SessionNumber", c.heading_path AS "HeadingPath",
                       c.start_line AS "StartLine", c.end_line AS "EndLine", c.text AS "Text", s.last_published_at AS "PublishedAt"
                FROM source_chunks c
                JOIN sources s ON s.published_version_id = c.source_version_id AND s.campaign_id = c.campaign_id
                WHERE c.campaign_id = {campaignId} AND s.campaign_id = {campaignId} AND s.removed_at IS NULL
                  AND s.session_number = ANY({sessions})
                ORDER BY s.session_number, s.created_at DESC, s.id, c.ordinal
                LIMIT {limit}
                """)
            .ToListAsync(cancellationToken);

        return rows.Select(ToSearchResult).ToList();
    }

    private static RetrievedChunk ToSearchResult(SearchRow row) => new(
        row.ChunkId,
        row.SourceId,
        row.SourceVersionId,
        row.SourceTitle,
        ToStatusDto(row.KnowledgeStatus),
        row.SessionNumber,
        row.HeadingPath,
        row.StartLine,
        row.EndLine,
        row.Text)
    { PublishedAt = row.PublishedAt };

    /// <summary>Extra nearest rows read so that chunks tied at the last distance, such as copies of one text, are ranked by the tie-breakers.</summary>
    private const int TieSlack = 32;

    public async Task<IReadOnlyList<RetrievedChunk>> SearchSemanticallyAsync(
        Guid campaignId, string model, ReadOnlyMemory<float> question, int limit, CancellationToken cancellationToken)
    {
        var vector = new Vector(question);

        // `nearest` orders by distance alone so the HNSW index can serve it; iterative scans keep filling the limit when
        // the campaign and published-version filters reject candidates. It reads `TieSlack` extra rows, so chunks tied at
        // the last distance reach the tie-breakers before the final limit (`05`, Vector retrieval).
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync("SET LOCAL hnsw.iterative_scan = strict_order", cancellationToken);
        var rows = await dbContext.Database.SqlQuery<SearchRow>($"""
                WITH candidates AS NOT MATERIALIZED (
                    SELECT c.id AS "ChunkId", s.id AS "SourceId", c.source_version_id AS "SourceVersionId", s.title AS "SourceTitle",
                           s.knowledge_status AS "KnowledgeStatus", s.session_number AS "SessionNumber", c.heading_path AS "HeadingPath",
                           c.start_line AS "StartLine", c.end_line AS "EndLine", c.text AS "Text", s.last_published_at AS "PublishedAt",
                           e.embedding <=> {vector} AS distance, s.created_at, c.ordinal
                    FROM source_chunk_embeddings e
                    JOIN source_chunks c ON c.id = e.chunk_id AND c.campaign_id = e.campaign_id
                    JOIN sources s ON s.published_version_id = c.source_version_id AND s.campaign_id = c.campaign_id
                    WHERE e.campaign_id = {campaignId} AND c.campaign_id = {campaignId} AND s.campaign_id = {campaignId}
                      AND e.model = {model} AND s.removed_at IS NULL
                ),
                nearest AS MATERIALIZED (
                    SELECT * FROM candidates ORDER BY distance LIMIT {limit + TieSlack}
                )
                SELECT chosen."ChunkId", chosen."SourceId", chosen."SourceVersionId", chosen."SourceTitle",
                       chosen."KnowledgeStatus", chosen."SessionNumber", chosen."HeadingPath",
                       chosen."StartLine", chosen."EndLine", chosen."Text", chosen."PublishedAt"
                FROM nearest chosen
                ORDER BY chosen.distance, chosen.created_at DESC, chosen."SourceId", chosen.ordinal
                LIMIT {limit}
                """)
            .ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return rows.Select(ToSearchResult).ToList();
    }

    public async Task<PublishedSourceText?> GetPublishedTextAsync(Guid campaignId, Guid sourceId, CancellationToken cancellationToken)
    {
        var version = await (
                from source in Live(campaignId)
                join published in dbContext.Versions.AsNoTracking()
                    on new { Id = source.PublishedVersionId!.Value, source.CampaignId } equals new { published.Id, published.CampaignId }
                where source.Id == sourceId
                select new { published.Id, published.OriginalText })
            .SingleOrDefaultAsync(cancellationToken);
        if (version is null)
        {
            return null;
        }

        var chunks = await dbContext.Chunks.AsNoTracking()
            .Where(chunk => chunk.SourceVersionId == version.Id && chunk.CampaignId == campaignId)
            .OrderBy(chunk => chunk.Ordinal)
            .Select(chunk => new { chunk.Id, chunk.HeadingPath, chunk.StartLine, chunk.EndLine })
            .ToListAsync(cancellationToken);

        return new PublishedSourceText(
            version.OriginalText,
            chunks.Select(chunk => new SourceTextChunkDto(CanonicalUuid.Format(chunk.Id), chunk.HeadingPath, chunk.StartLine, chunk.EndLine)).ToList());
    }

    public async Task<PublishedChunks?> GetPublishedChunksAsync(Guid campaignId, Guid sourceId, CancellationToken cancellationToken)
    {
        // One statement, so a publish that commits meanwhile cannot pair one version with another's chunks. A published
        // version always has chunks (its text is never blank), so no rows means nothing is published.
        var rows = await (
                from source in Live(campaignId)
                join chunk in dbContext.Chunks.AsNoTracking()
                    on new { VersionId = source.PublishedVersionId!.Value, source.CampaignId } equals new { VersionId = chunk.SourceVersionId, chunk.CampaignId }
                where source.Id == sourceId
                orderby chunk.Ordinal
                select new { chunk.SourceVersionId, chunk.Id, chunk.HeadingPath, chunk.StartLine, chunk.EndLine })
            .ToListAsync(cancellationToken);

        return rows.Count == 0
            ? null
            : new PublishedChunks(
                sourceId,
                rows[0].SourceVersionId,
                rows.Select(row => new PublishedChunk(row.Id, row.HeadingPath, row.StartLine, row.EndLine)).ToList());
    }

    public async Task<PublishedSource?> GetPublishedSourceAsync(Guid campaignId, Guid sourceId, CancellationToken cancellationToken)
    {
        // octet_length is the text's size in UTF-8, the database's encoding, read without loading the text.
        var rows = await dbContext.Database.SqlQuery<PublishedSourceRow>($"""
                SELECT s.campaign_id AS "CampaignId", s.id AS "SourceId", v.id AS "VersionId", s.last_published_at AS "PublishedAt",
                       s.knowledge_status AS "KnowledgeStatus", s.session_number AS "SessionNumber", octet_length(v.original_text) AS "Bytes",
                       v.proposes_automatically AS "ProposesAutomatically"
                FROM sources s
                JOIN source_versions v ON v.id = s.published_version_id AND v.campaign_id = s.campaign_id
                WHERE s.campaign_id = {campaignId} AND s.id = {sourceId} AND s.removed_at IS NULL
                """)
            .ToListAsync(cancellationToken);
        return rows.Select(row => row.ToPublishedSource()).SingleOrDefault();
    }

    public async Task<IReadOnlyList<PublishedSource>> ListPublishedSourcesAsync(DateTimeOffset publishedAfter, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Database.SqlQuery<PublishedSourceRow>($"""
                SELECT s.campaign_id AS "CampaignId", s.id AS "SourceId", v.id AS "VersionId", s.last_published_at AS "PublishedAt",
                       s.knowledge_status AS "KnowledgeStatus", s.session_number AS "SessionNumber", octet_length(v.original_text) AS "Bytes",
                       v.proposes_automatically AS "ProposesAutomatically"
                FROM sources s
                JOIN source_versions v ON v.id = s.published_version_id AND v.campaign_id = s.campaign_id
                WHERE s.removed_at IS NULL AND s.last_published_at > {publishedAfter}
                ORDER BY s.last_published_at, s.id
                """)
            .ToListAsync(cancellationToken);
        return rows.Select(row => row.ToPublishedSource()).ToList();
    }

    public async Task<IReadOnlyList<PublishedSource>> ListCampaignPublishedSourcesAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Database.SqlQuery<PublishedSourceRow>($"""
                SELECT s.campaign_id AS "CampaignId", s.id AS "SourceId", v.id AS "VersionId", s.last_published_at AS "PublishedAt",
                       s.knowledge_status AS "KnowledgeStatus", s.session_number AS "SessionNumber", octet_length(v.original_text) AS "Bytes",
                       v.proposes_automatically AS "ProposesAutomatically"
                FROM sources s
                JOIN source_versions v ON v.id = s.published_version_id AND v.campaign_id = s.campaign_id
                WHERE s.removed_at IS NULL AND s.campaign_id = {campaignId}
                """)
            .ToListAsync(cancellationToken);
        return rows.Select(row => row.ToPublishedSource()).ToList();
    }

    public async Task<IReadOnlyList<RetrievedChunk>> GetPublishedFragmentsAsync(Guid campaignId, Guid sourceId, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Database.SqlQuery<SearchRow>($"""
                SELECT c.id AS "ChunkId", s.id AS "SourceId", c.source_version_id AS "SourceVersionId", s.title AS "SourceTitle",
                       s.knowledge_status AS "KnowledgeStatus", s.session_number AS "SessionNumber", c.heading_path AS "HeadingPath",
                       c.start_line AS "StartLine", c.end_line AS "EndLine", c.text AS "Text", s.last_published_at AS "PublishedAt"
                FROM source_chunks c
                JOIN sources s ON s.published_version_id = c.source_version_id AND s.campaign_id = c.campaign_id
                WHERE c.campaign_id = {campaignId} AND s.id = {sourceId} AND s.removed_at IS NULL
                ORDER BY c.ordinal
                """)
            .ToListAsync(cancellationToken);
        return rows.Select(ToSearchResult).ToList();
    }

    private sealed record PublishedSourceRow(
        Guid CampaignId,
        Guid SourceId,
        Guid VersionId,
        DateTimeOffset PublishedAt,
        string KnowledgeStatus,
        int? SessionNumber,
        int Bytes,
        bool ProposesAutomatically)
    {
        public PublishedSource ToPublishedSource() =>
            new(CampaignId, SourceId, VersionId, PublishedAt, ToStatusDto(KnowledgeStatus), SessionNumber, Bytes, ProposesAutomatically);
    }

    private static KnowledgeStatusDto ToStatusDto(string status) => SnakeCaseEnumConverter<KnowledgeStatus>.Parse(status) switch
    {
        KnowledgeStatus.Preparation => KnowledgeStatusDto.Preparation,
        KnowledgeStatus.Occurred => KnowledgeStatusDto.Occurred,
        KnowledgeStatus.Canon => KnowledgeStatusDto.Canon,
        _ => KnowledgeStatusDto.Unknown
    };

    private sealed record SearchRow(
        Guid ChunkId, Guid SourceId, Guid SourceVersionId, string SourceTitle, string KnowledgeStatus, int? SessionNumber,
        string[] HeadingPath, int StartLine, int EndLine, string Text, DateTimeOffset PublishedAt);

    private IQueryable<Source> Live(Guid campaignId) =>
        dbContext.Sources.AsNoTracking().Where(source => source.CampaignId == campaignId && source.RemovedAt == null);

    private IQueryable<SourceRow> Rows(IQueryable<Source> sources) =>
        from source in sources
        select new SourceRow(
            source.Id,
            source.CampaignId,
            source.Title,
            source.Origin,
            source.Category,
            source.KnowledgeStatus,
            source.SessionNumber,
            source.PublishedVersionId != null,
            source.LastPublishedAt,
            (from job in dbContext.Jobs
             join version in dbContext.Versions on new { Id = job.SourceVersionId, job.CampaignId } equals new { version.Id, version.CampaignId }
             where version.SourceId == source.Id
                   && version.CampaignId == source.CampaignId
                   && version.Id != source.PublishedVersionId
                   && job.Kind == IngestionJobKind.Process
                   && job.State != IngestionJobState.Succeeded
             orderby job.CreatedAt descending
             select new PendingJobRow(job.State, job.ErrorCode, job.Attempts)).FirstOrDefault(),
            (from job in dbContext.Jobs
             where job.SourceVersionId == source.PublishedVersionId
                   && job.CampaignId == source.CampaignId
                   && job.Kind == IngestionJobKind.Embed
             select new PendingJobRow(job.State, job.ErrorCode, job.Attempts)).FirstOrDefault(),
            source.CreatedAt,
            source.UpdatedAt);

    private sealed record PendingJobRow(IngestionJobState State, string? ErrorCode, int Attempts);

    private sealed record SourceRow(
        Guid Id,
        Guid CampaignId,
        SourceTitle Title,
        SourceOrigin Origin,
        SourceCategory? Category,
        KnowledgeStatus KnowledgeStatus,
        int? SessionNumber,
        bool IsPublished,
        DateTimeOffset? LastPublishedAt,
        PendingJobRow? PendingJob,
        PendingJobRow? EmbeddingJob,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt)
    {
        public SourceDto ToDto() => new(
            CanonicalUuid.Format(Id),
            CanonicalUuid.Format(CampaignId),
            Title.Value,
            Origin switch
            {
                SourceOrigin.File => SourceOriginDto.File,
                SourceOrigin.Paste => SourceOriginDto.Paste,
                SourceOrigin.Notion => SourceOriginDto.Notion,
                _ => throw new InvalidOperationException($"Unknown source origin {Origin}.")
            },
            Category switch
            {
                null => null,
                SourceCategory.SessionNotes => SourceCategoryDto.SessionNotes,
                SourceCategory.Preparation => SourceCategoryDto.Preparation,
                SourceCategory.CharactersPlaces => SourceCategoryDto.CharactersPlaces,
                _ => SourceCategoryDto.GeneralReference
            },
            KnowledgeStatus switch
            {
                KnowledgeStatus.Preparation => KnowledgeStatusDto.Preparation,
                KnowledgeStatus.Occurred => KnowledgeStatusDto.Occurred,
                KnowledgeStatus.Canon => KnowledgeStatusDto.Canon,
                _ => KnowledgeStatusDto.Unknown
            },
            SessionNumber,
            IsPublished ? SourceAvailabilityDto.Available : SourceAvailabilityDto.Unavailable,
            LastPublishedAt,
            PendingJob is null
                ? null
                : new SourceProcessingDto(
                    PendingJob.State switch
                    {
                        IngestionJobState.Queued => SourceProcessingStateDto.Queued,
                        IngestionJobState.Processing => SourceProcessingStateDto.Processing,
                        _ => SourceProcessingStateDto.Failed
                    },
                    PendingJob.State == IngestionJobState.Failed ? PendingJob.ErrorCode : null,
                    PendingJob.Attempts),
            EmbeddingJob is null
                ? null
                : new SourceSemanticIndexDto(
                    EmbeddingJob.State switch
                    {
                        IngestionJobState.Queued => SourceSemanticIndexStateDto.Queued,
                        IngestionJobState.Processing => SourceSemanticIndexStateDto.Processing,
                        IngestionJobState.Succeeded => SourceSemanticIndexStateDto.Ready,
                        _ => SourceSemanticIndexStateDto.Failed
                    },
                    EmbeddingJob.State == IngestionJobState.Failed ? EmbeddingJob.ErrorCode : null,
                    EmbeddingJob.Attempts),
            CreatedAt,
            UpdatedAt);
    }
}
