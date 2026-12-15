using Api.Modules.Campaigns;
using Api.Modules.Sources;
using Api.Modules.Chat;
using Api.Modules.State;
using Api.Common.Ai.Infrastructure;
using Api.Common.Persistence;
using Api.Common.Presentation.ExceptionHandling;
using Api.Common.Presentation.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<UnexpectedExceptionHandler>();
builder.Services.AddControllers();
builder.Services.AddOpenApi(options =>
{
    options.AddSchemaTransformer<ProblemDetailsSchemaTransformer>();
    options.AddSchemaTransformer<NullableEnumSchemaTransformer>();
    options.AddOperationTransformer<ServerSentEventsOperationTransformer>();
});
builder.Services.AddMediatR(configuration => configuration.RegisterServicesFromAssemblyContaining<Program>());
builder.Services.AddCampaignsModule(builder.Configuration);
builder.Services.AddSourcesModule(builder.Configuration);
builder.Services.AddChatModule(builder.Configuration);
builder.Services.AddStateModule(builder.Configuration);
builder.Services.AddAiProvider(builder.Configuration);

var app = builder.Build();

if (args is [ModuleDatabases.MigrateCommand])
{
    await app.Services.MigrateModuleDatabasesAsync();
    await app.DisposeAsync(); // flushes buffered telemetry before the process exits
    return;
}

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("/openapi/v1.json", "Lorekeeper API v1"));
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapControllers();

app.Run();

public partial class Program;
