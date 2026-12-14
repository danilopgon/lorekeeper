using System.Net;
using System.Text.Json.Nodes;
using Api.Common.Ai;
using Api.Modules.Chat.Infrastructure.Persistence;
using Api.Modules.Chat.Infrastructure.Turns;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Integration.Modules.Chat;

/// <summary>Asking and retrying over SSE (`06`, Chat), with the runner, PostgreSQL and a scripted chat model.</summary>
public sealed class ChatTurnsEndpointsTests : IAsyncLifetime
{
    private const string UnknownId = "00000000-0000-4000-8000-000000000001";
    private ChatApi _api = null!;

    public async Task InitializeAsync() => _api = await ChatApi.StartAsync();

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Asking_streams_the_cited_answer_and_stores_the_turn()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        var sourceId = await _api.PublishAsync(campaignId, "Sesión 2", "Tomás muere en el río.");
        var threadId = await _api.CreateThreadAsync(campaignId);
        _api.Chat.Script = ScriptedChatModel.Reply("Tomás muere ", "en el río [F1]. Lo ", "lloran [F1].");

        var events = await _api.AskToEndAsync(campaignId, threadId, "  ¿Está vivo Tomás?  ");

        events.Select(item => item.Name).Should().Equal("turn-started", "citation", "answer-delta", "answer-delta", "turn-completed");
        events.Should().OnlyContain(item => item.Data["campaignId"]!.GetValue<string>() == campaignId
            && item.Data["threadId"]!.GetValue<string>() == threadId);

        var started = events[0].Data["turn"]!.AsObject();
        (started["state"]!.GetValue<string>(), started["ordinal"]!.GetValue<int>(), started["question"]!.GetValue<string>())
            .Should().Be(("streaming", 1, "¿Está vivo Tomás?"));
        started["answer"].Should().BeNull();

        var citation = events[1].Data["citation"]!.AsObject();
        (citation["number"]!.GetValue<int>(), citation["role"]!.GetValue<string>(), citation["sourceId"]!.GetValue<string>())
            .Should().Be((1, "cited", sourceId));
        (citation["sourceTitle"]!.GetValue<string>(), citation["sessionNumber"]!.GetValue<int>(), citation["text"]!.GetValue<string>())
            .Should().Be(("Sesión 2", 2, "Tomás muere en el río."));
        events[2].Data["text"]!.GetValue<string>().Should().Be("Tomás muere en el río [1].");
        events[3].Data["text"]!.GetValue<string>().Should().Be(" Lo lloran [1].");

        var completed = events[4].Data["turn"]!.AsObject();
        (completed["state"]!.GetValue<string>(), completed["grounding"]!.GetValue<string>(), completed["answer"]!.GetValue<string>())
            .Should().Be(("completed", "cited", "Tomás muere en el río [1]. Lo lloran [1]."));
        completed["citations"]!.AsArray().Should().ContainSingle()
            .Which!["id"]!.GetValue<string>().Should().Be(citation["id"]!.GetValue<string>());

        var thread = await _api.GetThreadAsync(campaignId, threadId);
        thread["title"]!.GetValue<string>().Should().Be("¿Está vivo Tomás?");
        thread["turns"]!.AsArray().Should().ContainSingle().Which!.ToJsonString().Should().Be(completed.ToJsonString());
        thread["lastActivityAt"]!.GetValue<DateTimeOffset>().Should().Be(started["createdAt"]!.GetValue<DateTimeOffset>());
    }

    [Fact]
    public async Task An_answer_that_marks_a_contradiction_stores_its_citation_numbers_on_the_turn()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        await _api.PublishAsync(campaignId, "Sesión 2", "Tomás muere en el río.");
        await _api.PublishAsync(campaignId, "Sesión 3", "Tomás sobrevive al río.");
        var threadId = await _api.CreateThreadAsync(campaignId);
        _api.Chat.Script = ScriptedChatModel.Reply("Las notas se contradicen sobre Tomás [F2][F1]. Tomás muere [F1].");

        var events = await _api.AskToEndAsync(campaignId, threadId, "¿Está vivo Tomás?");

        events[0].Data["turn"]!["contradiction"]!.AsArray().Should().BeEmpty();
        var completed = events[^1].Data["turn"]!.AsObject();
        completed["contradiction"]!.AsArray().Select(number => number!.GetValue<int>()).Should().Equal(1, 2);

        var thread = await _api.GetThreadAsync(campaignId, threadId);
        thread["turns"]![0]!["contradiction"]!.ToJsonString().Should().Be("[1,2]");

        // Only a completed, cited turn may hold a contradiction (`03`): the database refuses it on any other.
        var turnId = completed["id"]!.GetValue<string>();
        var failing = () => ExecuteAsync(
            "UPDATE chat_turns SET state = 'failed', grounding = NULL, error_code = 'ai_provider_unavailable' WHERE id = @id",
            ("id", Guid.Parse(turnId)));
        (await failing.Should().ThrowAsync<PostgresException>()).Which.ConstraintName.Should().Be("ck_chat_turns_contradiction");
    }

    [Fact]
    public async Task An_answer_with_no_valid_citation_becomes_the_limitation_with_the_closest_fragments_before_it_completes()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        await _api.PublishAsync(campaignId, "Sesión 2", "Tomás muere en el río.");
        var threadId = await _api.CreateThreadAsync(campaignId);
        _api.Chat.Script = ScriptedChatModel.Reply("Mirela es la reina [F9].");

        var events = await _api.AskToEndAsync(campaignId, threadId, "¿Quién es Mirela?");

        events.Select(item => item.Name).Should().Equal("turn-started", "answer-delta", "citation", "turn-completed");
        events[1].Data["text"]!.GetValue<string>().Should().Be("Las notas no lo dicen.");
        events[2].Data["citation"]!["role"]!.GetValue<string>().Should().Be("closest");
        events[2].Data["citation"]!["number"].Should().BeNull();
        events[3].Data["turn"]!["grounding"]!.GetValue<string>().Should().Be("limitation");
        events[3].Data["turn"]!["contradiction"]!.AsArray().Should().BeEmpty();
    }

    [Fact]
    public async Task A_follow_up_carries_the_last_completed_turns_and_leaves_failed_ones_out()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        await _api.PublishAsync(campaignId, "Sesión 2", "Tomás el barquero muere en el río.");
        var threadId = await _api.CreateThreadAsync(campaignId);

        _api.Chat.Script = ScriptedChatModel.Reply("Tomás es el barquero [F1].");
        await _api.AskToEndAsync(campaignId, threadId, "¿Quién es el barquero?");
        _api.Chat.Script = ScriptedChatModel.Fails(AiErrors.Unavailable);
        await _api.AskToEndAsync(campaignId, threadId, "¿Cuánto cobra?");
        _api.Chat.Script = ScriptedChatModel.Reply("Muere en el río [F1].");
        var events = await _api.AskToEndAsync(campaignId, threadId, "¿Y qué le pasó?");

        events[^1].Data["turn"]!["ordinal"]!.GetValue<int>().Should().Be(3);
        var turns = _api.Chat.Prompts[^1].Turns;
        turns.Should().HaveCount(3);
        (turns[0].Text, turns[1].Text).Should().Be(("¿Quién es el barquero?", "Tomás es el barquero."));
        turns[2].Text.Should().EndWith("Pregunta: ¿Y qué le pasó?");
    }

    [Fact]
    public async Task Each_campaign_answers_only_from_its_own_notes_even_when_names_overlap()
    {
        var port = await _api.CreateCampaignAsync("Puerto Gris");
        var portNote = await _api.PublishAsync(port, "Personajes", "Mirela es la tabernera del puerto.");
        var court = await _api.CreateCampaignAsync("Corte de Ostra");
        await _api.PublishAsync(court, "Personajes", "Mirela es la reina de Ostra y odia el puerto.");
        var threadId = await _api.CreateThreadAsync(port);
        _api.Chat.Script = ScriptedChatModel.Reply("Mirela es la tabernera [F1][F2].");

        var events = await _api.AskToEndAsync(port, threadId, "¿Quién es Mirela?");

        var prompt = _api.Chat.Prompts[^1].Turns[^1].Text;
        prompt.Should().Contain("Mirela es la tabernera del puerto.").And.NotContain("reina de Ostra");
        prompt.Should().NotContain("id=\"F2\"");
        events.Where(item => item.Name == "citation")
            .Should().ContainSingle().Which.Data["citation"]!["sourceId"]!.GetValue<string>().Should().Be(portNote);
    }

    [Fact]
    public async Task An_invalid_question_is_rejected_before_the_stream_and_leaves_the_thread_untouched()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        var threadId = await _api.CreateThreadAsync(campaignId);

        foreach (var body in new object?[] { new { question = "   " }, new { question = new string('a', 1001) }, new { }, null })
        {
            await using var stream = await _api.AskAsync(campaignId, threadId, body);

            stream.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await stream.ProblemAsync())["code"]!.GetValue<string>().Should().Be("chat_question_invalid");
        }

        var thread = await _api.GetThreadAsync(campaignId, threadId);
        thread["title"].Should().BeNull();
        thread["turns"]!.AsArray().Should().BeEmpty();
    }

    [Fact]
    public async Task Asking_in_an_unknown_thread_or_campaign_is_not_found()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        var other = await _api.CreateCampaignAsync("Otra");
        var threadId = await _api.CreateThreadAsync(other);

        await using var unknown = await _api.AskAsync(campaignId, UnknownId, "¿Quién?");
        await using var foreign = await _api.AskAsync(campaignId, threadId, "¿Quién?");
        await using var invalid = await _api.AskAsync(campaignId, "no-es-un-id", "¿Quién?");
        await using var noCampaign = await _api.AskAsync(UnknownId, threadId, "¿Quién?");

        (await unknown.ProblemAsync())["code"]!.GetValue<string>().Should().Be("chat_thread_not_found");
        (await foreign.ProblemAsync())["code"]!.GetValue<string>().Should().Be("chat_thread_not_found");
        (await invalid.ProblemAsync())["code"]!.GetValue<string>().Should().Be("chat_thread_id_invalid");
        (await noCampaign.ProblemAsync())["code"]!.GetValue<string>().Should().Be("campaign_not_found");
    }

    [Fact]
    public async Task A_second_question_while_one_streams_is_a_conflict()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        await _api.PublishAsync(campaignId, "Sesión 2", "Tomás muere en el río.");
        var threadId = await _api.CreateThreadAsync(campaignId);
        var gate = new TaskCompletionSource();
        _api.Chat.Script = ScriptedChatModel.Gated(gate.Task, "Tomás muere [F1]. ", "Fin [F1].");

        await using var first = await _api.AskAsync(campaignId, threadId, "¿Está vivo Tomás?");
        (await first.ReadAsync()).Name.Should().Be("turn-started");
        await using var second = await _api.AskAsync(campaignId, threadId, "¿Y Mirela?");

        second.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await second.ProblemAsync())["code"]!.GetValue<string>().Should().Be("chat_turn_in_progress");

        gate.SetResult();
        (await first.ReadToEndAsync())[^1].Name.Should().Be("turn-completed");
        (await _api.GetThreadAsync(campaignId, threadId))["turns"]!.AsArray().Should().ContainSingle();
    }

    [Fact]
    public async Task Concurrent_questions_to_one_thread_start_one_turn()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        await _api.PublishAsync(campaignId, "Sesión 2", "Tomás muere en el río.");
        var threadId = await _api.CreateThreadAsync(campaignId);
        var gate = new TaskCompletionSource();
        _api.Chat.Script = ScriptedChatModel.Gated(gate.Task, "Tomás muere [F1]. ", "Fin [F1].");

        var streams = await Task.WhenAll(Enumerable.Range(0, 4).Select(index => _api.AskAsync(campaignId, threadId, $"Pregunta {index}")));

        streams.Count(stream => stream.StatusCode == HttpStatusCode.OK).Should().Be(1);
        streams.Count(stream => stream.StatusCode == HttpStatusCode.Conflict).Should().Be(3);
        gate.SetResult();
        foreach (var stream in streams)
        {
            await stream.DisposeAsync();
        }

        await _api.WaitForRunnerAsync();
        (await _api.GetThreadAsync(campaignId, threadId))["turns"]!.AsArray().Should().ContainSingle();
    }

    [Fact]
    public async Task A_failed_turn_shows_no_answer_and_a_retry_replaces_it_keeping_its_question_and_ordinal()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        await _api.PublishAsync(campaignId, "Sesión 2", "Tomás muere en el río.");
        var threadId = await _api.CreateThreadAsync(campaignId);
        _api.Chat.Script = (_, cancellationToken) => FailAfterText(cancellationToken);

        var failed = await _api.AskToEndAsync(campaignId, threadId, "¿Está vivo Tomás?");

        failed.Select(item => item.Name).Should().Equal("turn-started", "citation", "answer-delta", "turn-failed");
        failed[^1].Data["errorCode"]!.GetValue<string>().Should().Be("ai_response_truncated");
        var turnId = failed[^1].Data["turnId"]!.GetValue<string>();
        var stored = (await _api.GetThreadAsync(campaignId, threadId))["turns"]![0]!.AsObject();
        (stored["state"]!.GetValue<string>(), stored["errorCode"]!.GetValue<string>()).Should().Be(("failed", "ai_response_truncated"));
        stored["answer"].Should().BeNull();
        stored["citations"]!.AsArray().Should().BeEmpty();
        var before = await _api.GetThreadAsync(campaignId, threadId);

        _api.Chat.Script = ScriptedChatModel.Reply("Tomás muere en el río [F1].");
        await using var retry = await _api.RetryAsync(campaignId, threadId, turnId);
        var events = await retry.ReadToEndAsync();

        events.Select(item => item.Name).Should().Equal("turn-started", "citation", "answer-delta", "turn-completed");
        var turn = events[^1].Data["turn"]!.AsObject();
        (turn["id"]!.GetValue<string>(), turn["ordinal"]!.GetValue<int>(), turn["question"]!.GetValue<string>())
            .Should().Be((turnId, 1, "¿Está vivo Tomás?"));
        turn["citations"]!.AsArray().Should().ContainSingle();
        var after = await _api.GetThreadAsync(campaignId, threadId);
        after["turns"]!.AsArray().Should().ContainSingle().Which!.ToJsonString().Should().Be(turn.ToJsonString());
        after["lastActivityAt"]!.GetValue<DateTimeOffset>().Should().BeAfter(before["lastActivityAt"]!.GetValue<DateTimeOffset>());
        (await CountAsync("SELECT count(*) FROM chat_citations")).Should().Be(1);
    }

    [Fact]
    public async Task Only_the_last_failed_turn_can_be_retried()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        await _api.PublishAsync(campaignId, "Sesión 2", "Tomás muere en el río.");
        var threadId = await _api.CreateThreadAsync(campaignId);
        _api.Chat.Script = ScriptedChatModel.Fails(AiErrors.Unavailable);
        var failedId = (await _api.AskToEndAsync(campaignId, threadId, "¿Primera?"))[^1].Data["turnId"]!.GetValue<string>();
        _api.Chat.Script = ScriptedChatModel.Reply("Tomás muere [F1].");
        var completedId = (await _api.AskToEndAsync(campaignId, threadId, "¿Segunda?"))[^1].Data["turn"]!["id"]!.GetValue<string>();

        await using var notLast = await _api.RetryAsync(campaignId, threadId, failedId);
        await using var notFailed = await _api.RetryAsync(campaignId, threadId, completedId);
        await using var unknown = await _api.RetryAsync(campaignId, threadId, UnknownId);
        await using var invalid = await _api.RetryAsync(campaignId, threadId, "no-es-un-id");

        (notLast.StatusCode, (await notLast.ProblemAsync())["code"]!.GetValue<string>()).Should().Be((HttpStatusCode.Conflict, "chat_retry_unavailable"));
        (await notFailed.ProblemAsync())["code"]!.GetValue<string>().Should().Be("chat_retry_unavailable");
        (unknown.StatusCode, (await unknown.ProblemAsync())["code"]!.GetValue<string>()).Should().Be((HttpStatusCode.NotFound, "chat_turn_not_found"));
        (invalid.StatusCode, (await invalid.ProblemAsync())["code"]!.GetValue<string>()).Should().Be((HttpStatusCode.BadRequest, "chat_turn_id_invalid"));
    }

    [Fact]
    public async Task A_retry_while_the_turn_streams_again_is_a_conflict()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        await _api.PublishAsync(campaignId, "Sesión 2", "Tomás muere en el río.");
        var threadId = await _api.CreateThreadAsync(campaignId);
        _api.Chat.Script = ScriptedChatModel.Fails(AiErrors.Unavailable);
        var turnId = (await _api.AskToEndAsync(campaignId, threadId, "¿Está vivo Tomás?"))[^1].Data["turnId"]!.GetValue<string>();
        var gate = new TaskCompletionSource();
        _api.Chat.Script = ScriptedChatModel.Gated(gate.Task, "Tomás muere [F1]. ", "Fin [F1].");

        await using var first = await _api.RetryAsync(campaignId, threadId, turnId);
        (await first.ReadAsync()).Name.Should().Be("turn-started");
        await using var second = await _api.RetryAsync(campaignId, threadId, turnId);

        (second.StatusCode, (await second.ProblemAsync())["code"]!.GetValue<string>()).Should().Be((HttpStatusCode.Conflict, "chat_turn_in_progress"));
        gate.SetResult();
        (await first.ReadToEndAsync())[^1].Name.Should().Be("turn-completed");
    }

    [Fact]
    public async Task An_unexpected_error_while_answering_fails_the_turn_as_interrupted()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        await _api.PublishAsync(campaignId, "Sesión 2", "Tomás muere en el río.");
        var threadId = await _api.CreateThreadAsync(campaignId);
        _api.Chat.Script = (_, cancellationToken) => Throws(cancellationToken);

        var events = await _api.AskToEndAsync(campaignId, threadId, "¿Está vivo Tomás?");

        events.Select(item => item.Name).Should().Equal("turn-started", "citation", "answer-delta", "turn-failed");
        events[^1].Data["errorCode"]!.GetValue<string>().Should().Be("chat_turn_interrupted");
        var turn = (await _api.GetThreadAsync(campaignId, threadId))["turns"]![0]!.AsObject();
        (turn["state"]!.GetValue<string>(), turn["errorCode"]!.GetValue<string>()).Should().Be(("failed", "chat_turn_interrupted"));
    }

    [Fact]
    public async Task A_question_the_embedding_provider_cannot_embed_fails_with_its_code()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        var threadId = await _api.CreateThreadAsync(campaignId);
        _api.Embeddings.Failure = AiErrors.Rejected;

        var events = await _api.AskToEndAsync(campaignId, threadId, "¿Está vivo Tomás?");

        events.Select(item => item.Name).Should().Equal("turn-started", "turn-failed");
        events[^1].Data["errorCode"]!.GetValue<string>().Should().Be("ai_provider_rejected");
        _api.Chat.Prompts.Should().BeEmpty();
    }

    [Fact]
    public async Task Closing_the_request_does_not_stop_the_turn()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        await _api.PublishAsync(campaignId, "Sesión 2", "Tomás muere en el río.");
        var threadId = await _api.CreateThreadAsync(campaignId);
        var gate = new TaskCompletionSource();
        _api.Chat.Script = ScriptedChatModel.Gated(gate.Task, "Tomás muere [F1]. Lo ", "lloran [F1].");

        await using (var stream = await _api.AskAsync(campaignId, threadId, "¿Está vivo Tomás?"))
        {
            (await stream.ReadAsync()).Name.Should().Be("turn-started");
        }

        var streaming = await _api.WaitForTurnAsync(campaignId, threadId, turn => turn["answer"] is not null);
        (streaming["state"]!.GetValue<string>(), streaming["answer"]!.GetValue<string>()).Should().Be(("streaming", "Tomás muere [1]."));
        streaming["citations"]!.AsArray().Should().ContainSingle("a stored number always has its citation");

        gate.SetResult();
        var completed = await _api.WaitForTurnAsync(campaignId, threadId, turn => turn["state"]!.GetValue<string>() != "streaming");
        (completed["state"]!.GetValue<string>(), completed["answer"]!.GetValue<string>()).Should().Be(("completed", "Tomás muere [1]. Lo lloran [1]."));
    }

    [Fact]
    public async Task Deleting_a_thread_while_it_answers_ends_its_stream_without_errors()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        await _api.PublishAsync(campaignId, "Sesión 2", "Tomás muere en el río.");
        var threadId = await _api.CreateThreadAsync(campaignId);
        var gate = new TaskCompletionSource();
        _api.Chat.Script = ScriptedChatModel.Gated(gate.Task, "Tomás muere [F1]. ", "Lo lloran [F1].");

        await using var stream = await _api.AskAsync(campaignId, threadId, "¿Está vivo Tomás?");
        (await stream.ReadAsync()).Name.Should().Be("turn-started");
        using (var deleted = await _api.Client.DeleteAsync($"/api/campaigns/{campaignId}/chat/threads/{threadId}"))
        {
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        gate.SetResult();
        var events = await stream.ReadToEndAsync();

        events[^1].Name.Should().Be("turn-failed");
        events[^1].Data["errorCode"]!.GetValue<string>().Should().Be("chat_turn_interrupted");
        await _api.WaitForRunnerAsync();
        (await CountAsync("SELECT count(*) FROM chat_turns")).Should().Be(0);
        (await CountAsync("SELECT count(*) FROM chat_citations")).Should().Be(0);
    }

    [Fact]
    public async Task At_start_turns_left_streaming_fail_as_interrupted()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        var threadId = await _api.CreateThreadAsync(campaignId);
        await ExecuteAsync(
            """
            INSERT INTO chat_turns (id, thread_id, campaign_id, ordinal, question, state, answer, created_at)
            VALUES (gen_random_uuid(), @thread, @campaign, 1, '¿Quién es Mirela?', 'streaming', 'Mirela atiende [1].', now())
            """,
            ("thread", Guid.Parse(threadId)), ("campaign", Guid.Parse(campaignId)));
        var recovery = new ChatTurnRecovery(
            _api.Sources.Services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger<ChatTurnRecovery>.Instance);

        (await recovery.RecoverAsync(CancellationToken.None)).Should().Be(1);

        var turn = (await _api.GetThreadAsync(campaignId, threadId))["turns"]![0]!.AsObject();
        (turn["state"]!.GetValue<string>(), turn["errorCode"]!.GetValue<string>()).Should().Be(("failed", "chat_turn_interrupted"));
        turn["completedAt"].Should().NotBeNull();
        turn["answer"].Should().BeNull();
    }

    private static async IAsyncEnumerable<ChatStreamUpdate> FailAfterText(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        yield return new ChatTextDelta("Tomás muere [F1]. Y ");
        yield return new ChatStreamFailed(AiErrors.Truncated);
    }

    private static async IAsyncEnumerable<ChatStreamUpdate> Throws(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        yield return new ChatTextDelta("Tomás muere [F1]. Y ");
        throw new InvalidOperationException("A bug in the answer path.");
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var scope = _api.Sources.Services.CreateAsyncScope();
        var connection = (NpgsqlConnection)scope.ServiceProvider.GetRequiredService<ChatDbContext>().Database.GetDbConnection();
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var scope = _api.Sources.Services.CreateAsyncScope();
        var connection = (NpgsqlConnection)scope.ServiceProvider.GetRequiredService<ChatDbContext>().Database.GetDbConnection();
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }
}

/// <summary>A turn past its timeout fails as the provider being unavailable (`05`), in its own API to set the timeout.</summary>
public sealed class ChatTurnTimeoutTests : IAsyncLifetime
{
    private ChatApi _api = null!;

    public async Task InitializeAsync() => _api = await ChatApi.StartAsync(turnTimeout: TimeSpan.FromMilliseconds(500));

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task A_turn_that_runs_past_its_timeout_fails_as_unavailable()
    {
        var campaignId = await _api.CreateCampaignAsync("Corona de Ceniza");
        await _api.PublishAsync(campaignId, "Sesión 2", "Tomás muere en el río.");
        var threadId = await _api.CreateThreadAsync(campaignId);
        _api.Chat.Script = ScriptedChatModel.Gated(new TaskCompletionSource().Task, "Tomás muere [F1]. ", "Nunca llega [F1].");

        var events = await _api.AskToEndAsync(campaignId, threadId, "¿Está vivo Tomás?");

        events[^1].Name.Should().Be("turn-failed");
        events[^1].Data["errorCode"]!.GetValue<string>().Should().Be("ai_provider_unavailable");
        var turn = (await _api.GetThreadAsync(campaignId, threadId))["turns"]![0]!.AsObject();
        (turn["state"]!.GetValue<string>(), turn["errorCode"]!.GetValue<string>()).Should().Be(("failed", "ai_provider_unavailable"));
    }
}
