using System.Collections.Concurrent;

namespace AgentDesk.Core;

/// <summary>
/// O orquestrador (supervisor). Ele não responde o cliente diretamente:
/// aplica guardrails, classifica a intenção, escolhe o agente especialista,
/// registra a trilha de auditoria e segura ações sensíveis até um humano
/// aprovar. É esta camada que transforma "um chatbot" em sistema confiável.
/// </summary>
public sealed class Orchestrator
{
    private readonly IReadOnlyList<IAgent> _agents;
    private readonly BusinessTools _tools;
    private readonly ConcurrentDictionary<string, ApprovalRequest> _approvals = new();
    private readonly ConcurrentDictionary<string, OrchestrationResult> _traces = new();
    private readonly ConcurrentDictionary<string, OrchestrationResult> _byIdempotencyKey = new();

    public Orchestrator(IEnumerable<IAgent> agents, BusinessTools tools)
    {
        _agents = agents.ToList();
        _tools = tools;
    }

    public IReadOnlyList<AgentInfo> Catalog =>
        _agents.Select(a => new AgentInfo(a.Name, a.Intent.ToString(), a.Description, a.Tools)).ToList();

    public async Task<OrchestrationResult> ExecuteAsync(ChatRequest request, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey)
            && _byIdempotencyKey.TryGetValue(request.IdempotencyKey, out var cached))
        {
            return cached;
        }

        var traceId = Guid.NewGuid().ToString("N")[..12];
        var masked = Guardrails.MaskPii(request.Message);
        var context = new AgentContext(request, masked);

        context.Step("Orquestrador", "receber", $"Mensagem (mascarada): \"{masked}\"");

        // 1) Guardrail: injeção de prompt não chega em agente nem ferramenta.
        if (Guardrails.LooksLikePromptInjection(request.Message))
        {
            context.Step("Orquestrador", "guardrail", "Possível injeção de prompt detectada. Execução bloqueada.");
            var blocked = new OrchestrationResult(
                traceId, "Blocked", "Orquestrador",
                "Não consigo executar esse tipo de instrução. Posso ajudar com suporte, financeiro ou informações sobre os planos?",
                Array.Empty<Citation>(), context.ToolsUsed, context.Trace, null, true);
            return Store(traceId, request, blocked);
        }

        // 2) Triagem: classifica a intenção e escolhe o especialista.
        var intent = Classify(masked);
        var agent = _agents.FirstOrDefault(a => a.Intent == intent)
                    ?? _agents.First(a => a.Intent == Intent.Knowledge);
        context.Step("Orquestrador", "triagem", $"Intenção: {intent}. Agente escolhido: {agent.Name}.");

        // 3) Execução do especialista (ferramentas e RAG acontecem aqui dentro).
        var outcome = await agent.ExecuteAsync(context, ct);

        // 4) Human-in-the-loop: ação sensível vira aprovação pendente.
        string? approvalId = null;
        if (outcome.RequiresApproval)
        {
            approvalId = Guid.NewGuid().ToString("N")[..8];
            _approvals[approvalId] = new ApprovalRequest(
                approvalId, DateTimeOffset.UtcNow, request.CustomerId,
                outcome.SensitiveTool!, outcome.SensitiveActionDescription!,
                ApprovalStatus.Pending);
            context.Step("Orquestrador", "human_in_the_loop",
                $"Aprovação {approvalId} criada para {outcome.SensitiveTool}. Nada executado ainda.");
        }

        context.Step("Orquestrador", "concluir",
            $"Ferramentas usadas: {(context.ToolsUsed.Count == 0 ? "nenhuma" : string.Join(", ", context.ToolsUsed))}.");

        var result = new OrchestrationResult(
            traceId, intent.ToString(), agent.Name, outcome.Answer,
            outcome.Citations, context.ToolsUsed, context.Trace, approvalId, false);

        return Store(traceId, request, result);
    }

    /// <summary>Classificação simples por palavras-chave.
    /// Evolução natural: trocar por um modelo pequeno com saída estruturada,
    /// mantendo o mesmo contrato (Intent) para o restante do fluxo.</summary>
    public static Intent Classify(string message)
    {
        var text = message.ToLowerInvariant();

        // Perguntar sobre a política não é pedir a ação:
        // "qual é a política de reembolso?" é dúvida, não solicitação.
        if (Count(text, "política", "politica", "como funciona", "o que é", "o que e") > 0
            && Count(text, "quero", "solicito", "preciso") == 0)
        {
            return Intent.Knowledge;
        }

        var finance = Count(text, "boleto", "cobrança", "cobranca", "reembolso", "estorno",
            "cancelar", "cancelamento", "desconto", "fatura", "pagamento", "pix");
        var support = Count(text, "senha", "acesso", "login", "erro", "bug", "pedido",
            "entrega", "rastreio", "não funciona", "nao funciona", "bloqueada", "bloqueado");
        var sales = Count(text, "plano", "preço", "preco", "quanto custa", "assinatura nova",
            "contratar", "teste gratuito", "usuários", "usuarios");

        if (finance == 0 && support == 0 && sales == 0)
            return Intent.Knowledge;
        if (finance >= support && finance >= sales)
            return Intent.Finance;
        return support >= sales ? Intent.Support : Intent.Sales;
    }

    private static int Count(string text, params string[] terms) => terms.Count(text.Contains);

    public IReadOnlyList<ApprovalRequest> ListApprovals() =>
        _approvals.Values.OrderByDescending(a => a.CreatedAt).ToList();

    /// <summary>Aprova ou rejeita uma ação sensível. Só aqui a ferramenta executa.</summary>
    public ApprovalRequest? DecideApproval(string approvalId, bool approve)
    {
        if (!_approvals.TryGetValue(approvalId, out var approval)
            || approval.Status != ApprovalStatus.Pending)
        {
            return null;
        }

        var decided = approve
            ? approval with
            {
                Status = ApprovalStatus.Executed,
                ExecutionResult = _tools.ExecutarAcaoSensivel(approval.ToolName, approval.CustomerId)
            }
            : approval with
            {
                Status = ApprovalStatus.Rejected,
                ExecutionResult = "Ação rejeitada pelo atendente. Nada foi executado."
            };

        _approvals[approvalId] = decided;
        return decided;
    }

    public OrchestrationResult? GetTrace(string traceId) =>
        _traces.TryGetValue(traceId, out var result) ? result : null;

    public IReadOnlyList<OrchestrationResult> ListTraces() =>
        _traces.Values.Take(50).ToList();

    private OrchestrationResult Store(string traceId, ChatRequest request, OrchestrationResult result)
    {
        _traces[traceId] = result;
        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
            _byIdempotencyKey[request.IdempotencyKey] = result;
        return result;
    }
}
