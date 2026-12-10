using FluentAssertions;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Integration;

public sealed class PostgresImageTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage(TestPostgres.Image)
        .Build();

    [Fact]
    public async Task TestImageProvidesThePgvectorExtension()
    {
        await using var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        await connection.OpenAsync();
        await using var create = new NpgsqlCommand("CREATE EXTENSION IF NOT EXISTS vector", connection);
        await create.ExecuteNonQueryAsync();
        await using var distance = new NpgsqlCommand("SELECT '[1,0]'::vector <-> '[0,0]'::vector", connection);

        var result = await distance.ExecuteScalarAsync();

        result.Should().Be(1.0);
    }

    public Task InitializeAsync() => _postgres.StartAsync();

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();
}
