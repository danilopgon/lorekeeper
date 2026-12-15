using Api.Modules.Sources.Application;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.State.Application.FindStateEvidence;

/// <summary>
/// The accepted facts a question may be about, best first, for Chat to use as evidence (US-08.6, `05`, Accepted facts in
/// Chat): only current facts that need no review.
/// </summary>
public sealed record FindStateEvidenceQuery(Guid CampaignId, string Text, int Limit) : IRequest<Result<IReadOnlyList<StateEvidence>>>;

/// <summary>A fact with its own citation. <paramref name="DecidedAt"/> is when the GM last accepted, corrected, kept or cited it again.</summary>
public sealed record StateEvidence(
    Guid FactId, string Entity, string Key, string Value, bool Edited, DateTimeOffset DecidedAt, StateEvidenceSource Source);

/// <summary>The fragment the fact was accepted from, as the fact keeps it, with the fact's session and status.</summary>
public sealed record StateEvidenceSource(
    Guid SourceId,
    Guid SourceVersionId,
    Guid ChunkId,
    string SourceTitle,
    KnowledgeStatusDto KnowledgeStatus,
    int SessionNumber,
    IReadOnlyList<string> HeadingPath,
    int StartLine,
    int EndLine,
    string Text);

public sealed class FindStateEvidenceHandler(StateView view) : IRequestHandler<FindStateEvidenceQuery, Result<IReadOnlyList<StateEvidence>>>
{
    public async Task<Result<IReadOnlyList<StateEvidence>>> Handle(FindStateEvidenceQuery query, CancellationToken cancellationToken)
    {
        var facts = RelevantFacts.In(query.Text, await view.ListUsableFactsAsync(query.CampaignId, cancellationToken));
        return facts.Take(query.Limit).Select(found => new StateEvidence(
            found.Fact.Id,
            found.Entity.Name,
            found.Fact.Key,
            found.Fact.Value,
            found.Fact.Edited,
            found.Fact.UpdatedAt,
            new StateEvidenceSource(
                found.Fact.SourceId,
                found.Fact.SourceVersionId,
                found.Fact.Fragment.ChunkId,
                found.Fact.Fragment.SourceTitle,
                StateView.ToDto(found.Fact.KnowledgeStatus),
                found.Fact.SessionNumber,
                found.Fact.Fragment.HeadingPath,
                found.Fact.Fragment.StartLine,
                found.Fact.Fragment.EndLine,
                found.Fact.Fragment.Text))).ToList();
    }
}
