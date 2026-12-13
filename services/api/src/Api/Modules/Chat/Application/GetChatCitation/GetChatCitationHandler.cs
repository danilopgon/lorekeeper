using Api.Common.Persistence;
using Api.Modules.Chat.Domain;
using Api.Modules.Sources.Application.ResolveCitedSource;
using Api.SharedKernel;
using MediatR;

namespace Api.Modules.Chat.Application.GetChatCitation;

public sealed record GetChatCitationQuery(string CampaignId, string CitationId) : IRequest<Result<ChatCitationViewDto>>;

public sealed class GetChatCitationHandler(ChatLookup lookup, IChatQueries chats, ISender sender)
    : IRequestHandler<GetChatCitationQuery, Result<ChatCitationViewDto>>
{
    public async Task<Result<ChatCitationViewDto>> Handle(GetChatCitationQuery query, CancellationToken cancellationToken)
    {
        var campaignId = await lookup.FindCampaignAsync(query.CampaignId, cancellationToken);
        if (!campaignId.IsSuccess)
        {
            return campaignId.Error!;
        }

        var citationId = ChatCitationErrors.ParseId(query.CitationId);
        if (!citationId.IsSuccess)
        {
            return citationId.Error!;
        }

        if (await chats.GetCitationAsync(campaignId.Value, citationId.Value, cancellationToken) is not { } citation)
        {
            return ChatCitationErrors.NotFound;
        }

        var source = await sender.Send(
            new ResolveCitedSourceQuery(citation.CampaignId, citation.SourceId, citation.SourceVersionId, citation.ChunkId, citation.HeadingPath),
            cancellationToken);
        if (!source.IsSuccess)
        {
            return source.Error!;
        }

        return new ChatCitationViewDto(
            ChatTurnMapping.ToDto(citation),
            source.Value.State switch
            {
                CitedSourceState.Available => ChatCitationSourceStateDto.Available,
                CitedSourceState.Updated => ChatCitationSourceStateDto.Updated,
                CitedSourceState.Removed => ChatCitationSourceStateDto.Removed,
                _ => throw new InvalidOperationException($"Unknown cited source state {source.Value.State}.")
            },
            source.Value.Current is { } current
                ? new ChatCitationLocationDto(
                    CanonicalUuid.Format(current.SourceId), CanonicalUuid.Format(current.ChunkId), current.StartLine, current.EndLine)
                : null);
    }
}
