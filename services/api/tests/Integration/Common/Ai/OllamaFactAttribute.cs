using Api.Common.Ai;
using Microsoft.Extensions.Configuration;

namespace Integration.Common.Ai;

/// <summary>
/// Runs only when <see cref="EndpointVariable"/> names a running Ollama, such as <c>http://localhost:11434/v1</c>.
/// CI has no Ollama, so there these tests report as skipped, never as passed.
/// </summary>
public sealed class OllamaFactAttribute : FactAttribute
{
    public const string EndpointVariable = "LOREKEEPER_OLLAMA_ENDPOINT";

    public OllamaFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(EndpointVariable)))
        {
            Skip = $"Set {EndpointVariable} to run against a local Ollama.";
        }
    }

    /// <summary>Another environment variable the test needs; without it the test is skipped too.</summary>
    public string? AlsoRequires
    {
        get;
        set
        {
            field = value;
            if (Skip is null && value is not null && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(value)))
            {
                Skip = $"Set {value} to run this test.";
            }
        }
    }

    /// <summary>The API's own AI settings (<c>appsettings.json</c>) pointed at the Ollama in <see cref="EndpointVariable"/>.</summary>
    public static AiOptions Options()
    {
        var options = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json", optional: false)
            .Build()
            .GetSection(AiOptions.SectionName)
            .Get<AiOptions>() ?? throw new InvalidOperationException("appsettings.json has no Ai section.");

        if (Environment.GetEnvironmentVariable(EndpointVariable) is { Length: > 0 } endpoint)
        {
            options.Endpoint = new Uri(endpoint);
        }

        return options;
    }
}
