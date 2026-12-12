namespace AgentDesk.Core;

/// <summary>Intenção identificada pela triagem do orquestrador.</summary>
public enum Intent
{
    Knowledge,
    Support,
    Finance,
    Sales
}

public enum ApprovalStatus
{
    Pending,
    Approved,
    Rejected,
    Executed
}

/// <summary>Pedido que entra no orquestrador.</summary>
/// <param name="Message">Mensagem do cliente.</param>
/// <param name="CustomerId">Identificador do cliente (demo).</param>
/// <param name="IdempotencyKey">
/// Chave opcional: repetir o mesmo pedido com a mesma chave devolve o
/// resultado original, sem executar ferramentas de novo.
/// </param>
public sealed record ChatRequest(
    string Message,
    string CustomerId = "cliente-demo",
    string? IdempotencyKey = null);

/// <summary>Um passo registrado na trilha de auditoria (trace).</summary>
public sealed record TraceStep(
    DateTimeOffset At,
    string Actor,
    string Action,
    string Detail,
    long ElapsedMs);

/// <summary>Fonte citada por uma resposta baseada em conhecimento (RAG).</summary>
public sealed record Citation(string DocumentId, string Title, string Snippet, double Score);

/// <summary>Ação sensível aguardando aprovação humana (human-in-the-loop).</summary>
public sealed record ApprovalRequest(
    string Id,
    DateTimeOffset CreatedAt,
    string CustomerId,
    string ToolName,
    string Description,
    ApprovalStatus Status,
    string? ExecutionResult = null);

/// <summary>Resultado completo de uma execução do orquestrador.</summary>
public sealed record OrchestrationResult(
    string TraceId,
    string Intent,
    string Agent,
    string Answer,
    IReadOnlyList<Citation> Citations,
    IReadOnlyList<string> ToolsUsed,
    IReadOnlyList<TraceStep> Trace,
    string? ApprovalId,
    bool Blocked);

public sealed record AgentInfo(string Name, string Intent, string Description, IReadOnlyList<string> Tools);

/// <summary>Contexto compartilhado entre orquestrador, agentes e ferramentas.</summary>
public sealed class AgentContext
{
    private readonly List<TraceStep> _trace = new();
    private readonly List<string> _toolsUsed = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    public AgentContext(ChatRequest request, string maskedMessage)
    {
        Request = request;
        MaskedMessage = maskedMessage;
    }

    public ChatRequest Request { get; }
    public string MaskedMessage { get; }
    public IReadOnlyList<TraceStep> Trace => _trace;
    public IReadOnlyList<string> ToolsUsed => _toolsUsed;

    public void Step(string actor, string action, string detail) =>
        _trace.Add(new TraceStep(DateTimeOffset.UtcNow, actor, action, detail, _clock.ElapsedMilliseconds));

    public void ToolUsed(string toolName)
    {
        if (!_toolsUsed.Contains(toolName))
            _toolsUsed.Add(toolName);
    }
}

/// <summary>Saída de um agente especialista.</summary>
public sealed record AgentOutcome(
    string Answer,
    IReadOnlyList<Citation> Citations,
    string? SensitiveTool = null,
    string? SensitiveActionDescription = null)
{
    public bool RequiresApproval => SensitiveTool is not null;
}

public interface IAgent
{
    string Name { get; }
    Intent Intent { get; }
    string Description { get; }
    IReadOnlyList<string> Tools { get; }
    Task<AgentOutcome> ExecuteAsync(AgentContext context, CancellationToken ct = default);
}
