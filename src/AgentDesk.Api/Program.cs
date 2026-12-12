using System.Text.Json.Serialization;
using AgentDesk.Core;

var builder = WebApplication.CreateBuilder(args);

// Enums como texto no JSON ("Pending", "Executed"), não como número.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Sem pacotes externos: a demo roda com `dotnet run` e nada mais.
// O modelo é mock por padrão; defina LLM_BASE_URL / LLM_API_KEY / LLM_MODEL
// para usar um provedor real compatível com o formato OpenAI.
builder.Services.AddSingleton<KnowledgeBase>();
builder.Services.AddSingleton<BusinessTools>();
builder.Services.AddSingleton<IChatModel>(_ => OpenAiCompatibleChatModel.FromEnvironment());
builder.Services.AddSingleton<IAgent, KnowledgeAgent>();
builder.Services.AddSingleton<IAgent, SupportAgent>();
builder.Services.AddSingleton<IAgent, FinanceAgent>();
builder.Services.AddSingleton<IAgent, SalesAgent>();
builder.Services.AddSingleton<Orchestrator>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/health", (IChatModel model) => Results.Ok(new
{
    status = "ok",
    model = model.Name,
    utc = DateTimeOffset.UtcNow
}));

app.MapGet("/api/agents", (Orchestrator orchestrator) => Results.Ok(orchestrator.Catalog));

app.MapPost("/api/chat", async (ChatRequest request, Orchestrator orchestrator, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.Message))
        return Results.BadRequest(new { error = "Informe a mensagem." });

    var result = await orchestrator.ExecuteAsync(request, ct);
    return Results.Ok(result);
});

app.MapGet("/api/approvals", (Orchestrator orchestrator) => Results.Ok(orchestrator.ListApprovals()));

app.MapPost("/api/approvals/{id}/approve", (string id, Orchestrator orchestrator) =>
{
    var decided = orchestrator.DecideApproval(id, approve: true);
    return decided is null
        ? Results.NotFound(new { error = "Aprovação não encontrada ou já decidida." })
        : Results.Ok(decided);
});

app.MapPost("/api/approvals/{id}/reject", (string id, Orchestrator orchestrator) =>
{
    var decided = orchestrator.DecideApproval(id, approve: false);
    return decided is null
        ? Results.NotFound(new { error = "Aprovação não encontrada ou já decidida." })
        : Results.Ok(decided);
});

app.MapGet("/api/traces/{id}", (string id, Orchestrator orchestrator) =>
{
    var trace = orchestrator.GetTrace(id);
    return trace is null ? Results.NotFound() : Results.Ok(trace);
});

app.MapGet("/api/docs", () => Results.Ok(new
{
    endpoints = new[]
    {
        "GET  /api/health",
        "GET  /api/agents",
        "POST /api/chat            { message, customerId?, idempotencyKey? }",
        "GET  /api/approvals",
        "POST /api/approvals/{id}/approve",
        "POST /api/approvals/{id}/reject",
        "GET  /api/traces/{id}"
    }
}));

app.Run();
