using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Api.Common.Presentation.OpenApi;

internal sealed class ServerSentEventsOperationTransformer : IOpenApiOperationTransformer
{
    public async Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor is not ControllerActionDescriptor action
            || action.MethodInfo.GetCustomAttributes(typeof(ServerSentEventsAttribute), inherit: false) is not [ServerSentEventsAttribute events])
        {
            return;
        }

        var payloads = new List<IOpenApiSchema>();
        foreach (var payload in events.Payloads)
        {
            var schema = await context.GetOrCreateSchemaAsync(payload, cancellationToken: cancellationToken);
            context.Document!.AddComponent(payload.Name, schema);
            payloads.Add(new OpenApiSchemaReference(payload.Name, context.Document));
        }

        operation.Responses ??= new OpenApiResponses();
        operation.Responses["200"] = new OpenApiResponse
        {
            Description = "Server-sent events",
            Content = new Dictionary<string, OpenApiMediaType>
            {
                ["text/event-stream"] = new() { Schema = new OpenApiSchema { OneOf = payloads } }
            }
        };
    }
}
