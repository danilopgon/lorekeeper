using System.Threading.Channels;
using Api.Common.Ai;
using Api.Common.Persistence;
using Api.Modules.Chat.Application.Answering;
using Api.Modules.Chat.Domain;
using ChatTurn = Api.Modules.Chat.Domain.ChatTurn;
using Api.Modules.Sources.Application;
using Api.Modules.Sources.Application.RetrieveEvidence;
using Api.Modules.Sources.Application.SearchSources;
using Api.Modules.State.Application.FindStateEvidence;
using Api.SharedKernel;
using MediatR;
using Microsoft.Extensions.Options;

namespace Api.Modules.Chat.Application.AnswerChatTurn;

/// <summary>Answers one streaming turn and publishes its events to <paramref name="Events"/>.</summary>
public sealed record AnswerChatTurnCommand(ChatTurnWork Turn, ChannelWriter<ChatTurnMessage> Events) : IRequest<Result<AnswerChatTurnOutcome>>;

public enum AnswerChatTurnOutcome
{
    Completed,
    Failed,

    /// <summary>The thread or turn was deleted, or the turn no longer streams; nothing more was written or published.</summary>
    Gone
}

/// <summary>
/// Retrieval, generation and output validation of one turn (`05`, Grounded answers and Fusion). Each batch of
/// sentences is stored with the citations it introduces before it is published, so a reload never shows a number
/// without its citation.
/// </summary>
public sealed class AnswerChatTurnHandler(
    IChatRepository chats,
    ISender sender,
    IChatModel chatModel,
    IOptions<AiOptions> aiOptions,
    TimeProvider timeProvider) : IRequestHandler<AnswerChatTurnCommand, Result<AnswerChatTurnOutcome>>
{
    /// <summary>Always a success: every failure of the turn is its outcome, stored and published as <c>turn-failed</c>.</summary>
    public async Task<Result<AnswerChatTurnOutcome>> Handle(AnswerChatTurnCommand command, CancellationToken cancellationToken) =>
        await AnswerAsync(command, cancellationToken);

    private async Task<AnswerChatTurnOutcome> AnswerAsync(AnswerChatTurnCommand command, CancellationToken cancellationToken)
    {
        var work = command.Turn;
        var turn = await chats.FindTurnAsync(work.CampaignId, work.TurnId, cancellationToken);
        if (turn is null || turn.State != ChatTurnState.Streaming)
        {
            return AnswerChatTurnOutcome.Gone;
        }

        var publisher = new Publisher(command.Events, work);
        var contextOptions = new AnswerContextOptions { ContextTokens = aiOptions.Value.ChatContextTokens };
        var earlier = await chats.CompletedTurnsBeforeAsync(
            work.CampaignId, work.ThreadId, turn.Ordinal, contextOptions.EarlierTurns, cancellationToken);

        // A follow-up searches with the previous question too (`05`, Fusion): the last completed turn's, as failed
        // turns are left out of the conversation.
        var search = earlier.Count == 0 ? turn.Question : $"{earlier[^1].Question} {turn.Question}";
        var evidence = await sender.Send(new RetrieveEvidenceQuery(work.CampaignId, search), cancellationToken);
        if (!evidence.IsSuccess)
        {
            return await FailAsync(turn, evidence.Error!.Code, publisher, cancellationToken);
        }

        var facts = await sender.Send(new FindStateEvidenceQuery(work.CampaignId, search, contextOptions.Facts), cancellationToken);
        if (!facts.IsSuccess)
        {
            return await FailAsync(turn, facts.Error!.Code, publisher, cancellationToken);
        }

        var context = AnswerContextBuilder.Build(
            turn.Question, [.. earlier.Select(previous => new EarlierTurn(previous.Question, previous.Answer ?? ""))], evidence.Value!, contextOptions, [.. facts.Value!.Select(ToEvidence)]);
        var answer = new AnswerStream(context.Fragments);
        var citations = new List<ChatCitation>();

        await foreach (var update in chatModel.StreamAsync(context.Prompt, cancellationToken))
        {
            switch (update)
            {
                case ChatTextDelta delta:
                    var events = answer.Push(delta.Text);
                    if (events.Count == 0)
                    {
                        continue;
                    }

                    AddCitations(turn, events, citations);
                    turn.Streamed(answer.Answer);
                    if (await chats.SaveChangesAsync(cancellationToken) != ChatSaveOutcome.Saved)
                    {
                        return AnswerChatTurnOutcome.Gone;
                    }

                    publisher.Publish(events, citations);
                    break;

                case ChatStreamFailed failed:
                    return await FailAsync(turn, failed.Error.Code, publisher, cancellationToken);

                case ChatStreamCompleted completed:
                    var (last, outcome) = answer.Complete();
                    AddCitations(turn, last, citations);
                    turn.Complete(outcome.Answer, outcome.Grounding, outcome.Contradiction, completed.Model, timeProvider.GetUtcNow());
                    if (await chats.SaveChangesAsync(cancellationToken) != ChatSaveOutcome.Saved)
                    {
                        return AnswerChatTurnOutcome.Gone;
                    }

                    ChatTelemetry.Completed(outcome);
                    publisher.Publish(last, citations);
                    publisher.Completed(ChatTurnMapping.ToDto(turn, citations));
                    return AnswerChatTurnOutcome.Completed;
            }
        }

        // The port ends every stream with a completion or a failure; a stream without either breaks its contract.
        return await FailAsync(turn, AiErrors.InvalidResponse.Code, publisher, cancellationToken);
    }

    private async Task<AnswerChatTurnOutcome> FailAsync(
        ChatTurn turn, string errorCode, Publisher publisher, CancellationToken cancellationToken)
    {
        turn.Fail(errorCode, timeProvider.GetUtcNow());
        if (await chats.SaveChangesAsync(cancellationToken) != ChatSaveOutcome.Saved)
        {
            return AnswerChatTurnOutcome.Gone;
        }

        ChatTelemetry.Failed(errorCode);
        publisher.Failed(errorCode);
        return AnswerChatTurnOutcome.Failed;
    }

    /// <summary>Citations go in display order: cited fragments as their numbers appear, then closest fragments by rank.</summary>
    private void AddCitations(ChatTurn turn, IReadOnlyList<AnswerEvent> events, List<ChatCitation> citations)
    {
        foreach (var cited in events.OfType<AnswerCitationEvent>())
        {
            var citation = ChatCitation.Create(turn, citations.Count, cited.Citation.Number, cited.Citation.Role, Snapshot(cited.Citation.Fragment));
            citations.Add(citation);
            chats.Add(citation);
        }
    }

    private static FactEvidence ToEvidence(StateEvidence fact) => new(
        fact.FactId,
        fact.Entity,
        fact.Key,
        fact.Value,
        fact.Edited,
        fact.DecidedAt,
        new RetrievedChunk(
            fact.Source.ChunkId,
            fact.Source.SourceId,
            fact.Source.SourceVersionId,
            fact.Source.SourceTitle,
            fact.Source.KnowledgeStatus,
            fact.Source.SessionNumber,
            fact.Source.HeadingPath,
            fact.Source.StartLine,
            fact.Source.EndLine,
            fact.Source.Text));

    /// <summary>A fragment cut to fit the budget is cited as the prompt showed it: its own end line and text (`05`). A fact is cited with the fragment it was accepted from.</summary>
    private static ChatCitationSnapshot Snapshot(PackedFragment fragment)
    {
        var chunk = fragment.Chunk;
        return new ChatCitationSnapshot(
            chunk.SourceId,
            chunk.SourceVersionId,
            chunk.ChunkId,
            chunk.SourceTitle,
            SnakeCaseEnumConverter<KnowledgeStatusDto>.Name(chunk.KnowledgeStatus),
            chunk.SessionNumber,
            chunk.HeadingPath,
            chunk.StartLine,
            fragment.EndLine,
            fragment.Fact is null ? fragment.Text : chunk.Text,
            fragment.Fact is { } fact ? new ChatCitedFact(fact.FactId, fact.Entity, fact.Key, fact.Value, fact.Edited) : null);
    }

    private sealed class Publisher(ChannelWriter<ChatTurnMessage> events, ChatTurnWork work)
    {
        private readonly string _campaignId = CanonicalUuid.Format(work.CampaignId);
        private readonly string _threadId = CanonicalUuid.Format(work.ThreadId);
        private readonly string _turnId = CanonicalUuid.Format(work.TurnId);

        /// <summary>Each citation event carries the stored citation, so its id is the one a reload returns.</summary>
        public void Publish(IReadOnlyList<AnswerEvent> answerEvents, IReadOnlyList<ChatCitation> stored)
        {
            foreach (var answerEvent in answerEvents)
            {
                switch (answerEvent)
                {
                    case AnswerCitationEvent cited:
                        var citation = stored.Single(candidate => candidate.ChunkId == cited.Citation.Fragment.Chunk.ChunkId
                            && candidate.Number == cited.Citation.Number);
                        Write(ChatTurnEventNames.Citation, new ChatCitationEventDto(_campaignId, _threadId, _turnId, ChatTurnMapping.ToDto(citation)));
                        break;
                    case AnswerTextEvent text:
                        Write(ChatTurnEventNames.AnswerDelta, new ChatAnswerDeltaEventDto(_campaignId, _threadId, _turnId, text.Text));
                        break;
                }
            }
        }

        public void Completed(ChatTurnDto turn) =>
            Write(ChatTurnEventNames.TurnCompleted, new ChatTurnCompletedEventDto(_campaignId, _threadId, turn));

        public void Failed(string errorCode) =>
            Write(ChatTurnEventNames.TurnFailed, new ChatTurnFailedEventDto(_campaignId, _threadId, _turnId, errorCode));

        // The channel is unbounded, so a write never waits for a reader that may be gone.
        private void Write(string name, object data) => events.TryWrite(new ChatTurnMessage(name, data));
    }
}
