using System.Text.Json.Serialization;
using Microsoft.OpenApi;
using SagaFlow.Api.Middleware;
using SagaFlow.Application;
using SagaFlow.Application.Serialization;
using SagaFlow.Infrastructure;
using SagaFlow.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<SagaExceptionHandler>();
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = SagaJson.Options.PropertyNamingPolicy;
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase));
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "SagaFlow API",
        Version = "v1",
        Description = "Distributed saga and compensation orchestrator with crash-safe checkpoints, idempotent steps, and reverse-order compensation."
    });
});

builder.Services.AddSagaFlowApplication();
builder.Services.AddSagaFlowInfrastructure(builder.Configuration);

var app = builder.Build();

await DatabaseInitializer.InitializeAsync(app.Services).ConfigureAwait(false);

app.UseExceptionHandler();
app.UseSwagger();
app.UseSwaggerUI();

app.MapControllers();
app.MapHealthChecks("/health");
app.MapGet("/", () => Results.Redirect("/swagger"));

app.Run();

public partial class Program;
