using Api.Common.Persistence;
using Api.Modules.Chat.Domain;
using Api.Modules.Sources.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Api.Modules.Chat.Infrastructure.Persistence.Configurations;

internal sealed class ChatThreadConfiguration : IEntityTypeConfiguration<ChatThread>
{
    public void Configure(EntityTypeBuilder<ChatThread> builder)
    {
        builder.ToTable("chat_threads", table =>
            table.HasCheckConstraint("ck_chat_threads_title_length", $"title IS NULL OR char_length(title) BETWEEN 1 AND {ChatThreadTitle.MaxLength}"));

        builder.HasKey(thread => thread.Id);
        builder.HasAlternateKey(thread => new { thread.Id, thread.CampaignId });
        builder.HasIndex(thread => new { thread.CampaignId, thread.LastActivityAt });

        builder.Property(thread => thread.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(thread => thread.CampaignId).HasColumnName("campaign_id");
        builder.Property(thread => thread.Title).HasColumnName("title").HasColumnType("varchar(120)");
        builder.Property(thread => thread.CreatedAt).HasColumnName("created_at");
        builder.Property(thread => thread.LastActivityAt).HasColumnName("last_activity_at");
    }
}

internal sealed class ChatTurnConfiguration : IEntityTypeConfiguration<ChatTurn>
{
    public void Configure(EntityTypeBuilder<ChatTurn> builder)
    {
        builder.ToTable("chat_turns", table =>
        {
            table.HasCheckConstraint("ck_chat_turns_state", $"state IN ({SnakeCaseEnumConverter<ChatTurnState>.SqlList})");
            table.HasCheckConstraint("ck_chat_turns_grounding", $"grounding IS NULL OR grounding IN ({SnakeCaseEnumConverter<ChatGrounding>.SqlList})");
            table.HasCheckConstraint("ck_chat_turns_question_length", "char_length(question) BETWEEN 1 AND 1000");
            table.HasCheckConstraint("ck_chat_turns_ordinal", "ordinal >= 1");

            // Only a completed, cited answer marks a contradiction (`03`, ChatTurn).
            table.HasCheckConstraint(
                "ck_chat_turns_contradiction",
                "cardinality(contradiction) = 0 OR (state = 'completed' AND grounding = 'cited')");

            // What each state carries (`03`, ChatTurn): grounding only once completed, an error code only once failed.
            table.HasCheckConstraint(
                "ck_chat_turns_lifecycle",
                "(state = 'streaming' AND completed_at IS NULL AND grounding IS NULL AND error_code IS NULL)"
                + " OR (state = 'completed' AND completed_at IS NOT NULL AND grounding IS NOT NULL AND error_code IS NULL)"
                + " OR (state = 'failed' AND completed_at IS NOT NULL AND grounding IS NULL AND error_code IS NOT NULL)");
        });

        builder.HasKey(turn => turn.Id);
        builder.HasAlternateKey(turn => new { turn.Id, turn.CampaignId });
        builder.HasIndex(turn => new { turn.ThreadId, turn.Ordinal }).IsUnique();

        // At most one streaming turn per thread (`03`): the database decides a race between two questions.
        builder.HasIndex(turn => turn.ThreadId)
            .IsUnique()
            .HasFilter("state = 'streaming'")
            .HasDatabaseName("ux_chat_turns_one_streaming_per_thread");

        builder.Property(turn => turn.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(turn => turn.ThreadId).HasColumnName("thread_id");
        builder.Property(turn => turn.CampaignId).HasColumnName("campaign_id");
        builder.Property(turn => turn.Ordinal).HasColumnName("ordinal");
        builder.Property(turn => turn.Question).HasColumnName("question").HasColumnType("varchar(1000)");
        builder.Property(turn => turn.State).HasColumnName("state").HasColumnType("varchar(16)").HasConversion(new SnakeCaseEnumConverter<ChatTurnState>());
        builder.Property(turn => turn.Answer).HasColumnName("answer");
        builder.Property(turn => turn.Grounding).HasColumnName("grounding").HasColumnType("varchar(16)").HasConversion(new SnakeCaseEnumConverter<ChatGrounding>());
        builder.Property(turn => turn.Contradiction).HasColumnName("contradiction").HasDefaultValueSql("'{}'::integer[]");
        builder.Property(turn => turn.ErrorCode).HasColumnName("error_code").HasColumnType("varchar(64)");
        builder.Property(turn => turn.Model).HasColumnName("model").HasColumnType("varchar(200)");
        builder.Property(turn => turn.CreatedAt).HasColumnName("created_at");
        builder.Property(turn => turn.CompletedAt).HasColumnName("completed_at");

        builder.HasOne<ChatThread>()
            .WithMany()
            .HasForeignKey(turn => new { turn.ThreadId, turn.CampaignId })
            .HasPrincipalKey(thread => new { thread.Id, thread.CampaignId })
            .HasConstraintName("fk_chat_turns_thread")
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ChatCitationConfiguration : IEntityTypeConfiguration<ChatCitation>
{
    public void Configure(EntityTypeBuilder<ChatCitation> builder)
    {
        builder.ToTable("chat_citations", table =>
        {
            table.HasCheckConstraint("ck_chat_citations_role", $"role IN ({SnakeCaseEnumConverter<ChatCitationRole>.SqlList})");
            table.HasCheckConstraint("ck_chat_citations_number", "(role = 'cited') = (number IS NOT NULL)");
            table.HasCheckConstraint(
                "ck_chat_citations_knowledge_status", $"knowledge_status IN ({SnakeCaseEnumConverter<KnowledgeStatusDto>.SqlList})");
            table.HasCheckConstraint(
                "ck_chat_citations_fact",
                "num_nonnulls(fact_id, fact_entity, fact_key, fact_value, fact_edited) = 0 "
                + "OR (role = 'cited' AND num_nonnulls(fact_id, fact_entity, fact_key, fact_value, fact_edited) = 5)");
        });

        builder.HasKey(citation => citation.Id);
        builder.HasIndex(citation => new { citation.TurnId, citation.Position }).IsUnique();

        builder.Property(citation => citation.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(citation => citation.TurnId).HasColumnName("turn_id");
        builder.Property(citation => citation.CampaignId).HasColumnName("campaign_id");
        builder.Property(citation => citation.Position).HasColumnName("position");
        builder.Property(citation => citation.Number).HasColumnName("number");
        builder.Property(citation => citation.Role).HasColumnName("role").HasColumnType("varchar(16)")
            .HasConversion(new SnakeCaseEnumConverter<ChatCitationRole>());

        // Sources are only tombstoned, and superseded versions and chunks are deleted: none of these is a foreign key (`03`).
        builder.Property(citation => citation.SourceId).HasColumnName("source_id");
        builder.Property(citation => citation.SourceVersionId).HasColumnName("source_version_id");
        builder.Property(citation => citation.ChunkId).HasColumnName("chunk_id");
        builder.Property(citation => citation.SourceTitle).HasColumnName("source_title").HasColumnType("varchar(120)");
        builder.Property(citation => citation.KnowledgeStatus).HasColumnName("knowledge_status").HasColumnType("varchar(16)");
        builder.Property(citation => citation.SessionNumber).HasColumnName("session_number");
        builder.Property(citation => citation.HeadingPath).HasColumnName("heading_path");
        builder.Property(citation => citation.StartLine).HasColumnName("start_line");
        builder.Property(citation => citation.EndLine).HasColumnName("end_line");
        builder.Property(citation => citation.Text).HasColumnName("text");

        // A copy, not a foreign key: the GM can edit and delete facts (`03`).
        builder.OwnsOne(citation => citation.Fact, fact =>
        {
            fact.Property(cited => cited.FactId).HasColumnName("fact_id");
            fact.Property(cited => cited.Entity).HasColumnName("fact_entity").HasColumnType("varchar(120)");
            fact.Property(cited => cited.Key).HasColumnName("fact_key").HasColumnType("varchar(60)");
            fact.Property(cited => cited.Value).HasColumnName("fact_value").HasColumnType("varchar(300)");
            fact.Property(cited => cited.Edited).HasColumnName("fact_edited");
        });

        builder.HasOne<ChatTurn>()
            .WithMany()
            .HasForeignKey(citation => new { citation.TurnId, citation.CampaignId })
            .HasPrincipalKey(turn => new { turn.Id, turn.CampaignId })
            .HasConstraintName("fk_chat_citations_turn")
            .OnDelete(DeleteBehavior.Cascade);
    }
}
