using System.Net.Sockets;
using Npgsql;

namespace Api.Common;

/// <summary>Failures of the database or the network that a background job retries (ADR-009).</summary>
public static class TransientFailure
{
    public static bool Is(Exception exception) => exception switch
    {
        NpgsqlException { IsTransient: true } => true,
        TimeoutException or SocketException or HttpRequestException => true,
        _ when exception.InnerException is not null => Is(exception.InnerException),
        _ => false
    };
}
