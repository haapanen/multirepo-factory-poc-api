using Microsoft.EntityFrameworkCore;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using TodoApi;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<TodoDb>(o => o.UseNpgsql(
    builder.Configuration.GetConnectionString("todos")
    ?? throw new InvalidOperationException("ConnectionStrings:todos is not configured.")));

builder.Logging.AddOpenTelemetry(o => o.IncludeFormattedMessage = true);
var otel = builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddAspNetCoreInstrumentation(o => o.Filter = c => c.Request.Path != "/health").AddNpgsql())
    .WithMetrics(m => m.AddAspNetCoreInstrumentation());
if (builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"] is { Length: > 0 }) otel.UseOtlpExporter();

var app = builder.Build();

// Fine for a single demo instance; a real deployment would migrate in a separate step.
await using (var scope = app.Services.CreateAsyncScope())
    await scope.ServiceProvider.GetRequiredService<TodoDb>().Database.MigrateAsync();

app.MapTodos();
app.MapPeople();
app.MapGet("/health", () => "ok");

// SERVICE_SOURCE is set by the orchestrator, so the UI can show which build is answering.
app.MapGet("/api/info", (IConfiguration config) => new { source = config["SERVICE_SOURCE"] ?? "standalone" });

app.Run();
