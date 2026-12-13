using System.Reflection;
using System.Text.Json;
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
            await RestoreNullableEnumsAsync(schema, payload, context, cancellationToken);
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

    /// <summary>
    /// A payload schema inlines the types it contains, and an inlined nullable enum has lost its <c>null</c>
    /// (<see cref="NullableEnumSchemaTransformer"/> removes it from the shared enum). Each such property becomes
    /// <c>oneOf: [null, enum]</c>, as it is in the component schemas.
    /// </summary>
    private static async Task RestoreNullableEnumsAsync(
        IOpenApiSchema schema, Type type, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (schema is not OpenApiSchema { Properties: { } properties })
        {
            return;
        }

        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (!properties.TryGetValue(JsonNamingPolicy.CamelCase.ConvertName(property.Name), out var propertySchema))
            {
                continue;
            }

            if (Nullable.GetUnderlyingType(property.PropertyType) is { IsEnum: true } nullableEnum)
            {
                var enumSchema = await context.GetOrCreateSchemaAsync(nullableEnum, cancellationToken: cancellationToken);
                context.Document!.AddComponent(nullableEnum.Name, enumSchema);
                properties[JsonNamingPolicy.CamelCase.ConvertName(property.Name)] = new OpenApiSchema
                {
                    OneOf = [new OpenApiSchema { Type = JsonSchemaType.Null }, new OpenApiSchemaReference(nullableEnum.Name, context.Document)]
                };
                continue;
            }

            var element = property.PropertyType.IsGenericType && property.PropertyType.GetGenericArguments() is [var item]
                ? item
                : property.PropertyType;
            if (element.IsClass && element != typeof(string) && element.Namespace?.StartsWith("Api.", StringComparison.Ordinal) == true)
            {
                await RestoreNullableEnumsAsync(propertySchema is OpenApiSchema { Items: { } items } ? items : propertySchema, element, context, cancellationToken);
            }
        }
    }
}
