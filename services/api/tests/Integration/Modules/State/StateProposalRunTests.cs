using Api.Common.Ai;
using Api.Modules.State.Application;
using Api.Modules.State.Domain;
using Api.Modules.State.Infrastructure.Proposals;
using Api.SharedKernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using static Integration.Modules.State.StateApi;

namespace Integration.Modules.State;

/// <summary>Which versions get a run, and how a run ends, against PostgreSQL (`03`, StateProposalRun; ADR-009).</summary>
public sealed class StateProposalRunTests : IAsyncLifetime
{
    private StateApi _api = null!;
    private string _campaignId = null!;

    public async Task InitializeAsync()
    {
        _api = await StateApi.StartAsync();
        _campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task APublishedVersionGetsOneRunHoweverManyTimesItIsSeen()
    {
        var sourceId = await _api.PublishAsync(_campaignId, "Mirela murió.");

        (await _api.ObserveAsync(_campaignId, sourceId)).Should().BeTrue();
        (await _api.ObserveAsync(_campaignId, sourceId)).Should().BeFalse();
        (await _api.ReconcileAsync()).Should().Be(0);

        var run = (await RunsAsync()).Should().ContainSingle().Subject;
        run.Should().BeEquivalentTo(new
        {
            CampaignId = Guid.Parse(_campaignId),
            SourceId = Guid.Parse(sourceId),
            State = StateProposalRunState.Queued,
            Attempts = 0
        });
    }

    [Theory]
    [InlineData("preparation", 5)]
    [InlineData("unknown", 5)]
    [InlineData("occurred", null)]
    public async Task ASourceThatDoesNotQualifyIsSeenWithoutARunAndAMetadataEditStartsNone(string status, int? session)
    {
        var sourceId = await _api.PublishAsync(_campaignId, "Mirela murió.", knowledgeStatus: status, sessionNumber: session);

        (await _api.ReconcileAsync()).Should().Be(1);
        await _api.EditAsync(_campaignId, sourceId, new { knowledgeStatus = "canon", sessionNumber = 5 });
        (await _api.ObserveAsync(_campaignId, sourceId)).Should().BeFalse();

        (await RunsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task OnlySourcesOfUpTo50KbProposeOnTheirOwn()
    {
        // «ñ» takes two bytes, so the limit is measured in bytes, not characters.
        await _api.PublishAsync(_campaignId, new string('ñ', 25_600), title: "Justa");
        await _api.PublishAsync(_campaignId, new string('ñ', 25_600) + "a", title: "Larga");

        (await _api.ReconcileAsync()).Should().Be(2);

        (await RunsAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task ASourcePublishedBeforeStateWasEnabledProposesOnlyOnceUpdated()
    {
        var sourceId = await _api.PublishAsync(_campaignId, "Mirela murió.");
        await _api.QueryAsync(db => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE state_activation SET enabled_at = {DateTimeOffset.UtcNow}"));

        (await _api.ReconcileAsync()).Should().Be(0);
        (await _api.ObserveAsync(_campaignId, sourceId)).Should().BeFalse();
        (await RunsAsync()).Should().BeEmpty();

        await _api.UpdateAsync(_campaignId, sourceId, "Mirela murió en Puerto Gris.");
        (await _api.ReconcileAsync()).Should().Be(1);
        (await RunsAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task AClaimedRunIsClaimedAgainOnlyOnceItsLeaseExpires()
    {
        await QueueRunAsync("Mirela murió.");
        var now = DateTimeOffset.UtcNow;

        var first = (await ClaimAsync(now)).Run;
        var second = (await ClaimAsync(now)).Run;
        var reclaimed = (await ClaimAsync(now + TimeSpan.FromHours(1))).Run;

        first!.Attempts.Should().Be(1);
        second.Should().BeNull("the lease is still valid");
        reclaimed!.Attempts.Should().Be(2);
        reclaimed.ClaimId.Should().NotBe(first.ClaimId);
        (await _api.QueryAsync(db => new Api.Modules.State.Infrastructure.Persistence.StateProposalRepository(db)
            .RenewAsync(first, now, CancellationToken.None))).Should().BeFalse("the first claim was taken over");
    }

    [Fact]
    public async Task ClaimingSkipsARunLockedByAnotherWorkerInsteadOfWaiting()
    {
        await QueueRunAsync("Uno murió.");
        await QueueRunAsync("Dos murió.");

        var (first, second, third) = await _api.QueryAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var locked = await db.Runs.FromSqlRaw("SELECT * FROM state_proposal_runs ORDER BY created_at LIMIT 1 FOR UPDATE").AsNoTracking().SingleAsync();
            var claimed = (await ClaimAsync(DateTimeOffset.UtcNow).WaitAsync(TimeSpan.FromSeconds(10))).Run;
            var none = (await ClaimAsync(DateTimeOffset.UtcNow).WaitAsync(TimeSpan.FromSeconds(10))).Run;
            return (locked, claimed, none);
        });

        second!.RunId.Should().NotBe(first.Id);
        third.Should().BeNull("the only other run is locked");
    }

    [Fact]
    public async Task TheLeaseIsRenewedBeforeEachRequest()
    {
        await QueueRunAsync(string.Join("\n\n", Enumerable.Repeat(string.Concat(Enumerable.Repeat("La marea sube. ", 120)), 8)));
        var leases = new List<bool>();
        _api.Reply = _ =>
        {
            leases.Add(_api.QueryAsync(db => db.Runs.AllAsync(run => run.LeaseExpiresAt > DateTimeOffset.UtcNow)).GetAwaiter().GetResult());
            _api.QueryAsync(db => db.Database.ExecuteSqlRawAsync(
                "UPDATE state_proposal_runs SET lease_expires_at = now() - interval '1 minute'")).GetAwaiter().GetResult();
            return Proposes();
        };

        (await _api.RunNextAsync()).Should().BeTrue();

        leases.Should().HaveCountGreaterThan(1).And.OnlyContain(valid => valid);
    }

    [Fact]
    public async Task AnUnavailableProviderIsRetriedUpToTheLimitAndStoresNothing()
    {
        await QueueRunAsync("Mirela murió.");
        _api.Reply = _ => AiErrors.Unavailable;

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            (await _api.RunNextAsync()).Should().BeTrue();
            var run = (await RunsAsync()).Single();
            run.Attempts.Should().Be(attempt);
            run.State.Should().Be(attempt < 3 ? StateProposalRunState.Queued : StateProposalRunState.Failed);
        }

        (await _api.RunNextAsync()).Should().BeFalse();
        (await RunsAsync()).Single().ErrorCode.Should().Be("state_proposals_unavailable");
        (await ProposalsAsync()).Should().BeEmpty();
    }

    public static TheoryData<string, Error?> PermanentFailures => new()
    {
        { "rejected", AiErrors.Rejected },
        { "truncated", AiErrors.Truncated },
        { "unreadable", null }
    };

    [Theory]
    [MemberData(nameof(PermanentFailures))]
    public async Task ARejectedCutOrUnreadableReplyFailsTheRunWithoutRetries(string _, Error? error)
    {
        await QueueRunAsync("Mirela murió.");
        _api.Reply = _ => error is null ? new ChatReply("fake-chat", "No puedo ayudar con eso.") : error;

        (await _api.RunNextAsync()).Should().BeTrue();

        (await RunsAsync()).Single().Should().BeEquivalentTo(
            new { State = StateProposalRunState.Failed, Attempts = 1, ErrorCode = "state_proposals_failed" });
        (await ProposalsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task ARunThatCrashedOnItsLastAttemptFailsInsteadOfBeingClaimedAgain()
    {
        await QueueRunAsync("Mirela murió.");
        await _api.QueryAsync(db => db.Database.ExecuteSqlRawAsync(
            "UPDATE state_proposal_runs SET state = 'processing', attempts = 3, claim_id = gen_random_uuid(), lease_expires_at = now() - interval '1 hour'"));

        (await _api.RunNextAsync()).Should().BeFalse();

        (await RunsAsync()).Single().Should().BeEquivalentTo(
            new { State = StateProposalRunState.Failed, ErrorCode = "state_proposals_unavailable", LeaseExpiresAt = (DateTimeOffset?)null });
    }

    [Fact]
    public async Task ARunWhoseSourceWasRemovedUpdatedOrReclassifiedIsDiscardedWithoutAskingTheModel()
    {
        var removed = await QueueRunAsync("Uno murió.");
        var updated = await QueueRunAsync("Dos murió.");
        var reclassified = await QueueRunAsync("Tres murió.");
        await _api.RemoveAsync(_campaignId, removed);
        await _api.UpdateAsync(_campaignId, updated, "Dos vive.");
        await _api.EditAsync(_campaignId, reclassified, new { knowledgeStatus = "preparation" });

        for (var run = 0; run < 3; run++)
        {
            (await _api.RunNextAsync()).Should().BeTrue();
        }

        (await RunsAsync()).Should().BeEmpty();
        (await ProposalsAsync()).Should().BeEmpty();
        _api.Chat.Prompts.Should().BeEmpty();
    }

    [Fact]
    public async Task ASourceRemovedWhileTheModelReadsStoresNothing()
    {
        var sourceId = await QueueRunAsync("Mirela murió.");
        _api.Reply = _ =>
        {
            _api.RemoveAsync(_campaignId, sourceId).GetAwaiter().GetResult();
            return Proposes(Change("Mirela Vos", "estado", "muerta"));
        };

        (await _api.RunNextAsync()).Should().BeTrue();

        (await RunsAsync()).Should().BeEmpty();
        (await ProposalsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task ASessionCorrectedWhileTheModelReadsIsTheOneProposed()
    {
        var sourceId = await QueueRunAsync("Mirela murió.");
        _api.Reply = _ =>
        {
            _api.EditAsync(_campaignId, sourceId, new { sessionNumber = 7, knowledgeStatus = "canon" }).GetAwaiter().GetResult();
            return Proposes(Change("Mirela Vos", "estado", "muerta"));
        };

        (await _api.RunNextAsync()).Should().BeTrue();

        (await ProposalsAsync()).Should().ContainSingle().Which.Should().BeEquivalentTo(
            new { SessionNumber = 7, KnowledgeStatus = StateKnowledgeStatus.Canon });
    }

    [Fact]
    public async Task AWorkerThatLostItsClaimStoresNothing()
    {
        await QueueRunAsync("Mirela murió.");
        _api.Reply = _ =>
        {
            _api.QueryAsync(db => db.Database.ExecuteSqlRawAsync("UPDATE state_proposal_runs SET claim_id = gen_random_uuid()")).GetAwaiter().GetResult();
            return Proposes(Change("Mirela Vos", "estado", "muerta"));
        };

        (await _api.RunNextAsync()).Should().BeTrue();

        (await RunsAsync()).Single().State.Should().Be(StateProposalRunState.Processing, "the run belongs to the other worker");
        (await ProposalsAsync()).Should().BeEmpty();
    }

    private async Task<string> QueueRunAsync(string text)
    {
        var sourceId = await _api.PublishAsync(_campaignId, text);
        (await _api.ObserveAsync(_campaignId, sourceId)).Should().BeTrue();
        return sourceId;
    }

    private Task<ProposalRunClaim> ClaimAsync(DateTimeOffset now) => _api.QueryAsync(db =>
        new StateProposalRunQueue(db).ClaimNextAsync(now, TimeSpan.FromMinutes(5), maxAttempts: 3, CancellationToken.None));

    private Task<List<StateProposalRun>> RunsAsync() => _api.QueryAsync(db => db.Runs.AsNoTracking().ToListAsync());

    private Task<List<StateProposal>> ProposalsAsync() => _api.QueryAsync(db => db.Proposals.AsNoTracking().ToListAsync());
}
