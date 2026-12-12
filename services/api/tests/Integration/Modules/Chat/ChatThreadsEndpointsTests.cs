using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Api.Modules.Chat.Infrastructure.Persistence;
using FluentAssertions;
using Integration.Modules.Sources;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Integration.Modules.Chat;

public sealed class ChatThreadsEndpointsTests : IAsyncLifetime
{
    private const string UnknownId = "00000000-0000-4000-8000-000000000001";
    private SourcesApi _api = null!;

    public async Task InitializeAsync() => _api = await SourcesApi.StartAsync(runWorker: false);

    public async Task DisposeAsync() => await _api.DisposeAsync();

    private HttpClient Client => _api.Client;

    [Fact]
    public async Task A_new_thread_is_empty_and_has_no_title()
    {
        var campaignId = await _api.CreateCampaignAsync("Costa de hierro");

        using var response = await Client.PostAsync($"/api/campaigns/{campaignId}/chat/threads", null);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var thread = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        response.Headers.Location!.ToString().Should().Be($"/api/campaigns/{campaignId}/chat/threads/{thread["id"]}");
        thread["campaignId"]!.GetValue<string>().Should().Be(campaignId);
        thread["title"].Should().BeNull();
        thread["turns"]!.AsArray().Should().BeEmpty();
        thread["lastActivityAt"]!.GetValue<DateTimeOffset>().Should().Be(thread["createdAt"]!.GetValue<DateTimeOffset>());

        var read = await Client.GetFromJsonAsync<JsonObject>($"/api/campaigns/{campaignId}/chat/threads/{thread["id"]}");
        read!.ToJsonString().Should().Be(thread.ToJsonString());
    }

    [Fact]
    public async Task Threads_are_listed_by_latest_activity_first()
    {
        var campaignId = await _api.CreateCampaignAsync("Costa de hierro");
        var older = await CreateThreadAsync(campaignId);
        var newer = await CreateThreadAsync(campaignId);
        await ExecuteAsync(
            "UPDATE chat_threads SET last_activity_at = now() + interval '1 hour' WHERE id = @id",
            ("id", Guid.Parse(older)));

        var list = await Client.GetFromJsonAsync<JsonObject>($"/api/campaigns/{campaignId}/chat/threads");

        list!["threads"]!.AsArray().Select(thread => thread!["id"]!.GetValue<string>()).Should().Equal(older, newer);
    }

    [Fact]
    public async Task Renaming_trims_the_title_and_keeps_the_last_activity()
    {
        var campaignId = await _api.CreateCampaignAsync("Costa de hierro");
        var threadId = await CreateThreadAsync(campaignId);
        var before = await GetThreadAsync(campaignId, threadId);

        using var response = await Client.PatchAsJsonAsync(
            $"/api/campaigns/{campaignId}/chat/threads/{threadId}", new { title = "  Mirela y el puerto  " });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var summary = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        summary["title"]!.GetValue<string>().Should().Be("Mirela y el puerto");
        summary["lastActivityAt"]!.GetValue<DateTimeOffset>().Should().Be(before["lastActivityAt"]!.GetValue<DateTimeOffset>());
        summary.ContainsKey("turns").Should().BeFalse();
        (await GetThreadAsync(campaignId, threadId))["title"]!.GetValue<string>().Should().Be("Mirela y el puerto");
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("a\0b")]
    [InlineData(null)]
    public async Task An_invalid_title_is_rejected(string? title)
    {
        var campaignId = await _api.CreateCampaignAsync("Costa de hierro");
        var threadId = await CreateThreadAsync(campaignId);

        using var response = await Client.PatchAsJsonAsync($"/api/campaigns/{campaignId}/chat/threads/{threadId}", new { title });

        await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest, "chat_thread_title_invalid");
    }

    [Fact]
    public async Task A_title_of_120_characters_is_accepted_and_121_is_rejected()
    {
        var campaignId = await _api.CreateCampaignAsync("Costa de hierro");
        var threadId = await CreateThreadAsync(campaignId);
        var route = $"/api/campaigns/{campaignId}/chat/threads/{threadId}";

        using var longest = await Client.PatchAsJsonAsync(route, new { title = new string('ñ', 120) });
        using var tooLong = await Client.PatchAsJsonAsync(route, new { title = new string('ñ', 121) });

        longest.StatusCode.Should().Be(HttpStatusCode.OK);
        await ShouldBeProblemAsync(tooLong, HttpStatusCode.BadRequest, "chat_thread_title_invalid");
    }

    [Fact]
    public async Task Deleting_a_thread_deletes_its_turns_and_citations()
    {
        var campaignId = await _api.CreateCampaignAsync("Costa de hierro");
        var threadId = await CreateThreadAsync(campaignId);
        var turnId = await InsertTurnAsync(campaignId, threadId, ordinal: 1, state: "completed");
        await InsertCitationAsync(campaignId, turnId);

        using var response = await Client.DeleteAsync($"/api/campaigns/{campaignId}/chat/threads/{threadId}");

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var missing = await Client.GetAsync($"/api/campaigns/{campaignId}/chat/threads/{threadId}");
        await ShouldBeProblemAsync(missing, HttpStatusCode.NotFound, "chat_thread_not_found");
        await using var scope = _api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        (await db.Turns.CountAsync()).Should().Be(0);
        (await db.Citations.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task A_thread_holds_at_most_one_streaming_turn()
    {
        var campaignId = await _api.CreateCampaignAsync("Costa de hierro");
        var threadId = await CreateThreadAsync(campaignId);
        await InsertTurnAsync(campaignId, threadId, ordinal: 1, state: "completed");
        await InsertTurnAsync(campaignId, threadId, ordinal: 2, state: "streaming");

        var second = () => InsertTurnAsync(campaignId, threadId, ordinal: 3, state: "streaming");

        (await second.Should().ThrowAsync<PostgresException>()).Which.ConstraintName
            .Should().Be("ux_chat_turns_one_streaming_per_thread");
    }

    [Theory]
    [InlineData("completed", null, null)]
    [InlineData("completed", "cited", "ai_provider_unavailable")]
    [InlineData("failed", "cited", "ai_provider_unavailable")]
    [InlineData("streaming", "cited", null)]
    public async Task A_turn_carries_only_what_its_state_allows(string state, string? grounding, string? errorCode)
    {
        var campaignId = await _api.CreateCampaignAsync("Costa de hierro");
        var threadId = await CreateThreadAsync(campaignId);

        var insert = () => ExecuteAsync(
            """
            INSERT INTO chat_turns (id, thread_id, campaign_id, ordinal, question, state, grounding, error_code, created_at, completed_at)
            VALUES (@id, @thread, @campaign, 1, '¿Quién es Mirela?', @state, @grounding, @error, now(),
                    CASE WHEN @state = 'streaming' THEN NULL ELSE now() END)
            """,
            ("id", Guid.NewGuid()), ("thread", Guid.Parse(threadId)), ("campaign", Guid.Parse(campaignId)), ("state", state),
            ("grounding", (object?)grounding ?? DBNull.Value), ("error", (object?)errorCode ?? DBNull.Value));

        (await insert.Should().ThrowAsync<PostgresException>()).Which.ConstraintName.Should().Be("ck_chat_turns_lifecycle");
    }

    [Fact]
    public async Task A_failed_turn_returns_neither_its_partial_answer_nor_its_citations()
    {
        var campaignId = await _api.CreateCampaignAsync("Costa de hierro");
        var threadId = await CreateThreadAsync(campaignId);
        var failed = await InsertTurnAsync(campaignId, threadId, ordinal: 1, state: "failed", answer: "Mirela es [1].", errorCode: "ai_response_truncated");
        await InsertCitationAsync(campaignId, failed);
        var completed = await InsertTurnAsync(campaignId, threadId, ordinal: 2, state: "completed", answer: "Mirela es la capitana [1].", grounding: "cited");
        await InsertCitationAsync(campaignId, completed);

        var turns = (await GetThreadAsync(campaignId, threadId))["turns"]!.AsArray();

        turns.Select(turn => turn!["ordinal"]!.GetValue<int>()).Should().Equal(1, 2);
        turns[0]!["state"]!.GetValue<string>().Should().Be("failed");
        turns[0]!["answer"].Should().BeNull();
        turns[0]!["grounding"].Should().BeNull();
        turns[0]!["citations"]!.AsArray().Should().BeEmpty();
        turns[0]!["errorCode"]!.GetValue<string>().Should().Be("ai_response_truncated");

        turns[1]!["answer"]!.GetValue<string>().Should().Be("Mirela es la capitana [1].");
        turns[1]!["grounding"]!.GetValue<string>().Should().Be("cited");
        turns[1]!["errorCode"].Should().BeNull();
        var citation = turns[1]!["citations"]!.AsArray().Single()!;
        citation["number"]!.GetValue<int>().Should().Be(1);
        citation["role"]!.GetValue<string>().Should().Be("cited");
        citation["knowledgeStatus"]!.GetValue<string>().Should().Be("occurred");
        citation["sessionNumber"]!.GetValue<int>().Should().Be(2);
        citation["headingPath"]!.AsArray().Select(node => node!.GetValue<string>()).Should().Equal("Sesión 2", "El puerto");
        citation["text"]!.GetValue<string>().Should().Be("Mirela capitanea la Gaviota.");
    }

    [Fact]
    public async Task A_thread_of_another_campaign_is_not_found()
    {
        var mine = await _api.CreateCampaignAsync("Costa de hierro");
        var other = await _api.CreateCampaignAsync("Mar de ceniza");
        var threadId = await CreateThreadAsync(other);
        var route = $"/api/campaigns/{mine}/chat/threads/{threadId}";

        using var get = await Client.GetAsync(route);
        using var rename = await Client.PatchAsJsonAsync(route, new { title = "Ajeno" });
        using var delete = await Client.DeleteAsync(route);

        await ShouldBeProblemAsync(get, HttpStatusCode.NotFound, "chat_thread_not_found");
        await ShouldBeProblemAsync(rename, HttpStatusCode.NotFound, "chat_thread_not_found");
        await ShouldBeProblemAsync(delete, HttpStatusCode.NotFound, "chat_thread_not_found");
        (await Client.GetFromJsonAsync<JsonObject>($"/api/campaigns/{mine}/chat/threads"))!["threads"]!.AsArray().Should().BeEmpty();
        (await GetThreadAsync(other, threadId))["title"].Should().BeNull();
    }

    [Fact]
    public async Task Campaign_errors_come_before_thread_errors()
    {
        using var invalidCampaign = await Client.GetAsync("/api/campaigns/not-a-uuid/chat/threads/not-a-uuid");
        using var unknownCampaign = await Client.PostAsync($"/api/campaigns/{UnknownId}/chat/threads", null);

        await ShouldBeProblemAsync(invalidCampaign, HttpStatusCode.BadRequest, "campaign_id_invalid");
        await ShouldBeProblemAsync(unknownCampaign, HttpStatusCode.NotFound, "campaign_not_found");
    }

    [Fact]
    public async Task A_malformed_or_unknown_thread_id_is_reported()
    {
        var campaignId = await _api.CreateCampaignAsync("Costa de hierro");

        using var malformed = await Client.DeleteAsync($"/api/campaigns/{campaignId}/chat/threads/not-a-uuid");
        using var unknown = await Client.GetAsync($"/api/campaigns/{campaignId}/chat/threads/{UnknownId}");

        await ShouldBeProblemAsync(malformed, HttpStatusCode.BadRequest, "chat_thread_id_invalid");
        await ShouldBeProblemAsync(unknown, HttpStatusCode.NotFound, "chat_thread_not_found");
    }

    private async Task<string> CreateThreadAsync(string campaignId)
    {
        using var response = await Client.PostAsync($"/api/campaigns/{campaignId}/chat/threads", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<string>();
    }

    private async Task<JsonObject> GetThreadAsync(string campaignId, string threadId) =>
        (await Client.GetFromJsonAsync<JsonObject>($"/api/campaigns/{campaignId}/chat/threads/{threadId}"))!;

    // Turns and citations have no write endpoint until the turn lifecycle (block 06, slice 4c), so the tests write rows directly.
    private async Task<Guid> InsertTurnAsync(
        string campaignId, string threadId, int ordinal, string state,
        string? answer = null, string? grounding = null, string? errorCode = null)
    {
        var id = Guid.NewGuid();
        grounding ??= state == "completed" ? "cited" : null;
        errorCode ??= state == "failed" ? "ai_provider_unavailable" : null;
        await ExecuteAsync(
            """
            INSERT INTO chat_turns (id, thread_id, campaign_id, ordinal, question, state, answer, grounding, error_code, model, created_at, completed_at)
            VALUES (@id, @thread, @campaign, @ordinal, '¿Quién es Mirela?', @state, @answer, @grounding, @error, 'fake-chat', now(),
                    CASE WHEN @state = 'streaming' THEN NULL ELSE now() END)
            """,
            ("id", id), ("thread", Guid.Parse(threadId)), ("campaign", Guid.Parse(campaignId)), ("ordinal", ordinal), ("state", state),
            ("answer", (object?)answer ?? DBNull.Value), ("grounding", (object?)grounding ?? DBNull.Value), ("error", (object?)errorCode ?? DBNull.Value));
        return id;
    }

    private Task InsertCitationAsync(string campaignId, Guid turnId) =>
        ExecuteAsync(
            """
            INSERT INTO chat_citations (id, turn_id, campaign_id, position, number, role, source_id, source_version_id, chunk_id,
                                        source_title, knowledge_status, session_number, heading_path, start_line, end_line, text)
            VALUES (@id, @turn, @campaign, 0, 1, 'cited', @source, @version, @chunk,
                    'Sesión 2', 'occurred', 2, ARRAY['Sesión 2', 'El puerto'], 3, 4, 'Mirela capitanea la Gaviota.')
            """,
            ("id", Guid.NewGuid()), ("turn", turnId), ("campaign", Guid.Parse(campaignId)),
            ("source", Guid.NewGuid()), ("version", Guid.NewGuid()), ("chunk", Guid.NewGuid()));

    private async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        var connection = (NpgsqlConnection)scope.ServiceProvider.GetRequiredService<ChatDbContext>().Database.GetDbConnection();
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }

    private static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.Should().Be(status);
        var problem = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        problem["code"]!.GetValue<string>().Should().Be(code, problem.ToJsonString());
    }
}
