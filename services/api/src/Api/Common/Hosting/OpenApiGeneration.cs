using System.Reflection;

namespace Api.Common.Hosting;

/// <summary>The build starts the app to write the OpenAPI document; that run must not do a running API's background work.</summary>
public static class OpenApiGeneration
{
    public static bool IsRunning => Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
}
