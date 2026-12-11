using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Api.Common.Persistence;

public static class DatabaseTracing
{
    /// <summary>
    /// Traces database commands only inside an operation (a request or an ingestion job), so the worker's
    /// idle polling does not produce a root trace every second. Pooled physical opens are rare and would only add
    /// parentless spans, so they are not traced.
    /// </summary>
    public static NpgsqlDbContextOptionsBuilder TraceOnlyWithinOperations(this NpgsqlDbContextOptionsBuilder npgsql) =>
        npgsql.ConfigureDataSource(dataSource => dataSource.ConfigureTracing(tracing => tracing
            .ConfigureCommandFilter(_ => Activity.Current is not null)
            .ConfigureBatchFilter(_ => Activity.Current is not null)
            .EnablePhysicalOpenTracing(false)));
}
