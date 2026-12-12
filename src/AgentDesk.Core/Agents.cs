namespace AgentDesk.Core;

/// <summary>
/// Agente de conhecimento: responde com RAG e cita as fontes.
/// Se a base não cobre a pergunta, ele admite — não inventa.
/// </summary>
public sealed class KnowledgeAgent : IAgent
{
    private readonly KnowledgeBase _knowledge;
    private readonly IChatModel _model;

    public KnowledgeAgent(KnowledgeBase knowledge, IChatModel model)
    {
        _knowledge = knowledge;
        _model = model;
    }

    public string Name => "Agente de Conhecimento";
    public Intent Intent => Intent.Knowledge;
    public string Description => "Responde dúvidas gerais consultando a base de conhecimento (RAG) e citando fontes.";
    public IReadOnlyList<string> Tools => new[] { "buscar_conhecimento" };

    public async Task<AgentOutcome> ExecuteAsync(AgentContext context, CancellationToken ct = default)
    {
        var citations = _knowledge.Search(context.MaskedMessage);
        context.ToolUsed("buscar_conhecimento");
        context.Step(Name, "buscar_conhecimento",
            citations.Count == 0
                ? "Nenhum documento relevante encontrado."
                : $"Documentos: {string.Join(", ", citations.Select(c => c.DocumentId))}");

        var contextText = string.Join("\n", citations.Select(c => $"- {c.Snippet}"));
        var answer = await _model.CompleteAsync(
            "Você é um atendente. Responda apenas com base no contexto. " +
            "Se o contexto não responder, diga que não sabe e ofereça abrir um chamado.",
            $"Pergunta: {context.MaskedMessage}\nContexto:\n{contextText}",
            ct);

        context.Step(Name, "responder", $"Modelo {_model.Name} gerou a resposta com {citations.Count} fonte(s).");
        return new AgentOutcome(answer, citations);
    }
}

/// <summary>Agente de suporte: consulta pedido e abre chamado quando preciso.</summary>
public sealed class SupportAgent : IAgent
{
    private readonly BusinessTools _tools;
    private readonly KnowledgeBase _knowledge;

    public SupportAgent(BusinessTools tools, KnowledgeBase knowledge)
    {
        _tools = tools;
        _knowledge = knowledge;
    }

    public string Name => "Agente de Suporte";
    public Intent Intent => Intent.Support;
    public string Description => "Trata acesso, erros e pedidos; abre chamado com resumo quando não resolve sozinho.";
    public IReadOnlyList<string> Tools => new[] { "consultar_pedido", "abrir_chamado", "buscar_conhecimento" };

    public Task<AgentOutcome> ExecuteAsync(AgentContext context, CancellationToken ct = default)
    {
        var text = context.MaskedMessage.ToLowerInvariant();
        var citations = _knowledge.Search(context.MaskedMessage);

        if (text.Contains("pedido") || text.Contains("entrega") || text.Contains("rastreio"))
        {
            var order = _tools.ConsultarPedido(context.Request.CustomerId);
            context.ToolUsed("consultar_pedido");
            context.Step(Name, "consultar_pedido", order);
            return Task.FromResult(new AgentOutcome(order, citations));
        }

        if (citations.Count > 0 && (text.Contains("senha") || text.Contains("acesso") || text.Contains("login")))
        {
            context.ToolUsed("buscar_conhecimento");
            context.Step(Name, "buscar_conhecimento", $"Documento: {citations[0].DocumentId}");
            return Task.FromResult(new AgentOutcome(citations[0].Snippet, citations));
        }

        var ticket = _tools.AbrirChamado(context.Request.CustomerId, context.MaskedMessage);
        context.ToolUsed("abrir_chamado");
        context.Step(Name, "abrir_chamado", ticket);
        return Task.FromResult(new AgentOutcome(
            $"Não consegui resolver isso sozinho, então registrei para a equipe: {ticket}", citations));
    }
}

/// <summary>
/// Agente financeiro: consulta boleto livremente, mas reembolso,
/// cancelamento e desconto viram pedido de aprovação humana.
/// Ele propõe a ação — quem executa é o fluxo de aprovação.
/// </summary>
public sealed class FinanceAgent : IAgent
{
    private readonly BusinessTools _tools;
    private readonly KnowledgeBase _knowledge;

    public FinanceAgent(BusinessTools tools, KnowledgeBase knowledge)
    {
        _tools = tools;
        _knowledge = knowledge;
    }

    public string Name => "Agente Financeiro";
    public Intent Intent => Intent.Finance;
    public string Description => "Consulta cobranças e propõe ações financeiras sensíveis para aprovação humana.";
    public IReadOnlyList<string> Tools => new[] { "consultar_boleto", "solicitar_reembolso", "cancelar_assinatura", "aplicar_desconto" };

    public Task<AgentOutcome> ExecuteAsync(AgentContext context, CancellationToken ct = default)
    {
        var text = context.MaskedMessage.ToLowerInvariant();
        var citations = _knowledge.Search(context.MaskedMessage);

        if (Guardrails.IsSensitiveAction(text))
        {
            var (tool, description) =
                text.Contains("reembolso") || text.Contains("estorno")
                    ? ("solicitar_reembolso", $"Reembolso solicitado pelo cliente {context.Request.CustomerId}")
                : text.Contains("desconto")
                    ? ("aplicar_desconto", $"Desconto solicitado pelo cliente {context.Request.CustomerId}")
                    : ("cancelar_assinatura", $"Cancelamento solicitado pelo cliente {context.Request.CustomerId}");

            context.Step(Name, "propor_acao_sensivel",
                $"{tool}: aguardando aprovação humana antes de executar.");

            var policy = citations.Count > 0 ? $" Pela nossa política: {citations[0].Snippet}" : string.Empty;
            return Task.FromResult(new AgentOutcome(
                $"Entendi. Esse tipo de ação precisa da confirmação de um atendente, " +
                $"então registrei o pedido para aprovação e nada foi executado ainda.{policy}",
                citations, tool, description));
        }

        var bill = _tools.ConsultarBoleto(context.Request.CustomerId);
        context.ToolUsed("consultar_boleto");
        context.Step(Name, "consultar_boleto", bill);
        return Task.FromResult(new AgentOutcome(bill, citations));
    }
}

/// <summary>Agente comercial: planos, preços e condições.</summary>
public sealed class SalesAgent : IAgent
{
    private readonly KnowledgeBase _knowledge;

    public SalesAgent(KnowledgeBase knowledge) => _knowledge = knowledge;

    public string Name => "Agente Comercial";
    public Intent Intent => Intent.Sales;
    public string Description => "Explica planos, preços e condições comerciais a partir da base oficial.";
    public IReadOnlyList<string> Tools => new[] { "buscar_conhecimento" };

    public Task<AgentOutcome> ExecuteAsync(AgentContext context, CancellationToken ct = default)
    {
        var citations = _knowledge.Search(context.MaskedMessage + " planos preços");
        context.ToolUsed("buscar_conhecimento");
        context.Step(Name, "buscar_conhecimento",
            citations.Count == 0 ? "Sem documento comercial." : $"Documento: {citations[0].DocumentId}");

        var answer = citations.Count > 0
            ? citations[0].Snippet
            : "Posso te passar os planos atuais: Essencial e Profissional, ambos com 14 dias de teste gratuito.";

        return Task.FromResult(new AgentOutcome(answer, citations));
    }
}
