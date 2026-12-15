using Api.Common.Persistence;
using Api.Modules.State.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Api.Modules.State.Infrastructure.Persistence.Configurations;

internal sealed class StateEntityConfiguration : IEntityTypeConfiguration<StateEntity>
{
    public void Configure(EntityTypeBuilder<StateEntity> builder)
    {
        builder.ToTable("state_entities", table =>
        {
            table.HasCheckConstraint("ck_state_entities_kind", $"kind IN ({SnakeCaseEnumConverter<StateEntityKind>.SqlList})");
            table.HasCheckConstraint("ck_state_entities_name_length", $"char_length(name) BETWEEN 1 AND {StateText.MaxNameLength}");
        });

        builder.HasKey(entity => entity.Id);
        builder.HasAlternateKey(entity => new { entity.Id, entity.CampaignId });
        builder.HasIndex(entity => entity.CampaignId);

        builder.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(entity => entity.CampaignId).HasColumnName("campaign_id");
        builder.Property(entity => entity.Kind).HasColumnName("kind").HasColumnType("varchar(16)")
            .HasConversion(new SnakeCaseEnumConverter<StateEntityKind>());
        builder.Property(entity => entity.Name).HasColumnName("name").HasColumnType("varchar(120)");
        builder.Property(entity => entity.Aliases).HasColumnName("aliases");
        builder.Property(entity => entity.CreatedAt).HasColumnName("created_at");
        builder.Property(entity => entity.UpdatedAt).HasColumnName("updated_at");

        builder.HasMany(entity => entity.Names)
            .WithOne()
            .HasForeignKey(name => new { name.EntityId, name.CampaignId })
            .HasPrincipalKey(entity => new { entity.Id, entity.CampaignId })
            .HasConstraintName("fk_state_entity_names_entity")
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(entity => entity.Names).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class StateEntityNameConfiguration : IEntityTypeConfiguration<StateEntityName>
{
    public void Configure(EntityTypeBuilder<StateEntityName> builder)
    {
        builder.ToTable("state_entity_names");

        // Names are unique per campaign in match form, aliases included (`03`): the key decides a race between two requests.
        builder.HasKey(name => new { name.CampaignId, name.MatchForm });

        builder.Property(name => name.CampaignId).HasColumnName("campaign_id");
        builder.Property(name => name.MatchForm).HasColumnName("match_form");
        builder.Property(name => name.EntityId).HasColumnName("entity_id");
    }
}

internal sealed class StateFactConfiguration : IEntityTypeConfiguration<StateFact>
{
    public void Configure(EntityTypeBuilder<StateFact> builder)
    {
        builder.ToTable("state_facts", table =>
        {
            table.HasCheckConstraint("ck_state_facts_key_length", $"char_length(key) BETWEEN 1 AND {StateText.MaxKeyLength}");
            table.HasCheckConstraint("ck_state_facts_value_length", $"char_length(value) BETWEEN 1 AND {StateText.MaxValueLength}");
            table.HasCheckConstraint("ck_state_facts_knowledge_status", $"knowledge_status IN ({SnakeCaseEnumConverter<StateKnowledgeStatus>.SqlList})");
        });

        builder.HasKey(fact => fact.Id);
        builder.HasAlternateKey(fact => new { fact.Id, fact.CampaignId });
        builder.HasIndex(fact => new { fact.EntityId, fact.Key });
        builder.HasIndex(fact => new { fact.CampaignId, fact.SourceId });

        builder.Property(fact => fact.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(fact => fact.EntityId).HasColumnName("entity_id");
        builder.Property(fact => fact.CampaignId).HasColumnName("campaign_id");
        builder.Property(fact => fact.Key).HasColumnName("key").HasColumnType("varchar(60)");
        builder.Property(fact => fact.Value).HasColumnName("value").HasColumnType("varchar(300)");
        builder.Property(fact => fact.SessionNumber).HasColumnName("session_number");
        builder.Property(fact => fact.KnowledgeStatus).HasColumnName("knowledge_status").HasColumnType("varchar(16)")
            .HasConversion(new SnakeCaseEnumConverter<StateKnowledgeStatus>());

        // As in Chat, a citation is a snapshot: no source, version or chunk is a foreign key (`03`).
        builder.Property(fact => fact.SourceId).HasColumnName("source_id");
        builder.Property(fact => fact.SourceVersionId).HasColumnName("source_version_id");
        builder.ComplexProperty(fact => fact.Fragment, CitedFragmentColumns.Map);
        builder.Property(fact => fact.Edited).HasColumnName("edited");
        builder.Property(fact => fact.KeptVersionId).HasColumnName("kept_version_id");
        builder.Property(fact => fact.KeptRemoval).HasColumnName("kept_removal");
        builder.Property(fact => fact.AcceptedAt).HasColumnName("accepted_at");
        builder.Property(fact => fact.UpdatedAt).HasColumnName("updated_at");

        builder.HasOne<StateEntity>()
            .WithMany()
            .HasForeignKey(fact => new { fact.EntityId, fact.CampaignId })
            .HasPrincipalKey(entity => new { entity.Id, entity.CampaignId })
            .HasConstraintName("fk_state_facts_entity")
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class StateProposalConfiguration : IEntityTypeConfiguration<StateProposal>
{
    public void Configure(EntityTypeBuilder<StateProposal> builder)
    {
        builder.ToTable("state_proposals", table =>
        {
            table.HasCheckConstraint("ck_state_proposals_kind", $"kind IN ({SnakeCaseEnumConverter<StateEntityKind>.SqlList})");
            table.HasCheckConstraint("ck_state_proposals_key_length", $"char_length(key) BETWEEN 1 AND {StateText.MaxKeyLength}");
            table.HasCheckConstraint("ck_state_proposals_value_length", $"char_length(value) BETWEEN 1 AND {StateText.MaxValueLength}");
            table.HasCheckConstraint("ck_state_proposals_knowledge_status", $"knowledge_status IN ({SnakeCaseEnumConverter<StateKnowledgeStatus>.SqlList})");
            table.HasCheckConstraint("ck_state_proposals_state", $"state IN ({SnakeCaseEnumConverter<StateProposalState>.SqlList})");
            table.HasCheckConstraint("ck_state_proposals_decided", "(state = 'pending') = (decided_at IS NULL)");
            table.HasCheckConstraint("ck_state_proposals_accepted", "(state = 'accepted') = (accepted_fact_id IS NOT NULL)");
        });

        builder.HasKey(proposal => proposal.Id);
        builder.HasIndex(proposal => new { proposal.CampaignId, proposal.SourceId });

        builder.Property(proposal => proposal.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(proposal => proposal.CampaignId).HasColumnName("campaign_id");
        builder.Property(proposal => proposal.SourceId).HasColumnName("source_id");
        builder.Property(proposal => proposal.SourceVersionId).HasColumnName("source_version_id");
        builder.Property(proposal => proposal.EntityName).HasColumnName("entity_name").HasColumnType("varchar(120)");
        builder.Property(proposal => proposal.Kind).HasColumnName("kind").HasColumnType("varchar(16)")
            .HasConversion(new SnakeCaseEnumConverter<StateEntityKind>());
        builder.Property(proposal => proposal.Key).HasColumnName("key").HasColumnType("varchar(60)");
        builder.Property(proposal => proposal.Value).HasColumnName("value").HasColumnType("varchar(300)");
        builder.Property(proposal => proposal.MatchedEntityId).HasColumnName("matched_entity_id");
        builder.ComplexProperty(proposal => proposal.Fragment, CitedFragmentColumns.Map);
        builder.Property(proposal => proposal.Ordinal).HasColumnName("ordinal");
        builder.Property(proposal => proposal.SessionNumber).HasColumnName("session_number");
        builder.Property(proposal => proposal.KnowledgeStatus).HasColumnName("knowledge_status").HasColumnType("varchar(16)")
            .HasConversion(new SnakeCaseEnumConverter<StateKnowledgeStatus>());
        builder.Property(proposal => proposal.State).HasColumnName("state").HasColumnType("varchar(16)")
            .HasConversion(new SnakeCaseEnumConverter<StateProposalState>());
        builder.Property(proposal => proposal.CreatedAt).HasColumnName("created_at");
        builder.Property(proposal => proposal.DecidedAt).HasColumnName("decided_at");
        builder.Property(proposal => proposal.AcceptedFactId).HasColumnName("accepted_fact_id");

        builder.HasOne<StateFact>()
            .WithMany()
            .HasForeignKey(proposal => new { proposal.AcceptedFactId, proposal.CampaignId })
            .HasPrincipalKey(fact => new { fact.Id, fact.CampaignId })
            .HasConstraintName("fk_state_proposals_accepted_fact")
            .OnDelete(DeleteBehavior.Cascade);

        // The migration creates it as ON DELETE SET NULL (matched_entity_id), which EF cannot express: deleting an entity
        // leaves its proposals unmatched, in their campaign.
        builder.HasOne<StateEntity>()
            .WithMany()
            .HasForeignKey(proposal => new { proposal.MatchedEntityId, proposal.CampaignId })
            .HasPrincipalKey(entity => new { entity.Id, entity.CampaignId })
            .HasConstraintName("fk_state_proposals_matched_entity")
            .OnDelete(DeleteBehavior.ClientNoAction);
    }
}

internal sealed class StateProposalRunConfiguration : IEntityTypeConfiguration<StateProposalRun>
{
    public void Configure(EntityTypeBuilder<StateProposalRun> builder)
    {
        builder.ToTable("state_proposal_runs", table =>
        {
            table.HasCheckConstraint("ck_state_proposal_runs_state", $"state IN ({SnakeCaseEnumConverter<StateProposalRunState>.SqlList})");
            table.HasCheckConstraint("ck_state_proposal_runs_attempts", "attempts >= 0");
            table.HasCheckConstraint(
                "ck_state_proposal_runs_claim",
                "(state = 'processing') = (claim_id IS NOT NULL) AND (claim_id IS NULL) = (lease_expires_at IS NULL)");
            table.HasCheckConstraint("ck_state_proposal_runs_error", "(state = 'failed') = (error_code IS NOT NULL)");
        });

        builder.HasKey(run => run.Id);
        builder.HasIndex(run => run.SourceVersionId).IsUnique();
        builder.HasIndex(run => new { run.State, run.NextAttemptAt });

        builder.Property(run => run.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(run => run.CampaignId).HasColumnName("campaign_id");
        builder.Property(run => run.SourceId).HasColumnName("source_id");
        builder.Property(run => run.SourceVersionId).HasColumnName("source_version_id");
        builder.Property(run => run.State).HasColumnName("state").HasColumnType("varchar(16)")
            .HasConversion(new SnakeCaseEnumConverter<StateProposalRunState>());
        builder.Property(run => run.Attempts).HasColumnName("attempts");
        builder.Property(run => run.NextAttemptAt).HasColumnName("next_attempt_at");
        builder.Property(run => run.LeaseExpiresAt).HasColumnName("lease_expires_at");
        builder.Property(run => run.ClaimId).HasColumnName("claim_id");
        builder.Property(run => run.ErrorCode).HasColumnName("error_code").HasColumnType("varchar(64)");
        builder.Property(run => run.CreatedAt).HasColumnName("created_at");
        builder.Property(run => run.UpdatedAt).HasColumnName("updated_at");
    }
}

internal sealed class SeenSourceVersionConfiguration : IEntityTypeConfiguration<SeenSourceVersion>
{
    public void Configure(EntityTypeBuilder<SeenSourceVersion> builder)
    {
        builder.ToTable("state_seen_source_versions");
        builder.HasKey(seen => seen.SourceVersionId);

        builder.Property(seen => seen.SourceVersionId).HasColumnName("source_version_id").ValueGeneratedNever();
        builder.Property(seen => seen.CampaignId).HasColumnName("campaign_id");
        builder.Property(seen => seen.SourceId).HasColumnName("source_id");
        builder.Property(seen => seen.SeenAt).HasColumnName("seen_at");
    }
}

internal sealed class StateActivationConfiguration : IEntityTypeConfiguration<StateActivation>
{
    public void Configure(EntityTypeBuilder<StateActivation> builder)
    {
        builder.ToTable("state_activation", table => table.HasCheckConstraint("ck_state_activation_single", "id = 1"));
        builder.HasKey(activation => activation.Id);

        builder.Property(activation => activation.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(activation => activation.EnabledAt).HasColumnName("enabled_at");
    }
}

/// <summary>The cited fragment's columns, the same in facts and proposals.</summary>
internal static class CitedFragmentColumns
{
    public static void Map(ComplexPropertyBuilder<CitedFragment> fragment)
    {
        fragment.Property(cited => cited.ChunkId).HasColumnName("chunk_id");
        fragment.Property(cited => cited.SourceTitle).HasColumnName("source_title").HasColumnType("varchar(120)");
        fragment.Property(cited => cited.HeadingPath).HasColumnName("heading_path");
        fragment.Property(cited => cited.StartLine).HasColumnName("start_line");
        fragment.Property(cited => cited.EndLine).HasColumnName("end_line");
        fragment.Property(cited => cited.Text).HasColumnName("text");
    }
}
