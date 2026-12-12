namespace AgentDesk.Core;

public sealed record KnowledgeDocument(string Id, string Title, string Content);

/// <summary>
/// Base de conhecimento com busca por relevância de termos.
/// É o "R" do RAG em versão didática e sem dependências: em produção,
/// troque <see cref="Search"/> por embeddings + banco vetorial
/// (ex.: pgvector, Azure AI Search) mantendo o mesmo contrato de citação.
/// </summary>
public sealed class KnowledgeBase
{
    private readonly IReadOnlyList<KnowledgeDocument> _documents = new[]
    {
        new KnowledgeDocument("doc-reembolso", "Política de reembolso",
            "Reembolsos podem ser solicitados em até 30 dias após a compra. " +
            "Após a aprovação, o valor volta para o meio de pagamento original em até 7 dias úteis. " +
            "Pedidos de reembolso sempre passam por aprovação de um atendente humano."),
        new KnowledgeDocument("doc-senha", "Recuperação de senha e acesso",
            "Para recuperar a senha, use a opção 'Esqueci minha senha' na tela de login. " +
            "O link de redefinição vale por 30 minutos. Se a conta estiver bloqueada após " +
            "cinco tentativas, aguarde 15 minutos ou abra um chamado de suporte."),
        new KnowledgeDocument("doc-planos", "Planos e preços",
            "O plano Essencial custa R$ 49 por mês e atende até 3 usuários. " +
            "O plano Profissional custa R$ 119 por mês, com usuários ilimitados, " +
            "relatórios avançados e suporte prioritário. Ambos têm 14 dias de teste gratuito."),
        new KnowledgeDocument("doc-boleto", "Boleto e cobrança",
            "A segunda via do boleto fica disponível na área financeira da conta. " +
            "Boletos vencidos podem ser pagos com multa de 2% e juros de 1% ao mês. " +
            "Pagamentos via Pix são confirmados em poucos minutos."),
        new KnowledgeDocument("doc-entrega", "Prazo de entrega e rastreio",
            "O prazo padrão de entrega é de 3 a 7 dias úteis, conforme a região. " +
            "O código de rastreio é enviado por e-mail assim que o pedido é despachado."),
        new KnowledgeDocument("doc-cancelamento", "Cancelamento de assinatura",
            "A assinatura pode ser cancelada a qualquer momento, sem multa. " +
            "O acesso continua até o fim do período já pago. Cancelamentos passam " +
            "por confirmação de um atendente para evitar cancelamento acidental.")
    };

    public IReadOnlyList<Citation> Search(string query, int top = 2)
    {
        var terms = Tokenize(query);
        if (terms.Count == 0)
            return Array.Empty<Citation>();

        return _documents
            .Select(doc =>
            {
                var haystack = Tokenize(doc.Title + " " + doc.Content);
                var hits = terms.Count(haystack.Contains);
                var score = Math.Round((double)hits / terms.Count, 3);
                return new Citation(doc.Id, doc.Title, doc.Content, score);
            })
            .Where(c => c.Score > 0)
            .OrderByDescending(c => c.Score)
            .Take(top)
            .ToList();
    }

    private static HashSet<string> Tokenize(string text)
    {
        var stop = new HashSet<string>
        {
            "a", "o", "e", "de", "do", "da", "em", "para", "com", "que", "eu",
            "meu", "minha", "um", "uma", "os", "as", "no", "na", "por", "se",
            "como", "qual", "quero", "preciso", "sobre", "ao", "à"
        };

        return text.ToLowerInvariant()
            .Split(new[] { ' ', ',', '.', '?', '!', ';', ':', '(', ')', '\n', '\r', '\t' },
                   StringSplitOptions.RemoveEmptyEntries)
            .Select(Normalize)
            .Where(t => t.Length > 2 && !stop.Contains(t))
            .ToHashSet();
    }

    private static string Normalize(string term) =>
        term.Replace("á", "a").Replace("à", "a").Replace("ã", "a")
            .Replace("é", "e").Replace("ê", "e").Replace("í", "i")
            .Replace("ó", "o").Replace("ô", "o").Replace("õ", "o")
            .Replace("ú", "u").Replace("ç", "c");
}

/// <summary>
/// Ferramentas de negócio que os agentes podem chamar. Cada ferramenta
/// declara o escopo necessário; o orquestrador só libera a chamada se o
/// agente tiver esse escopo — o modelo nunca chama a ferramenta direto.
/// Aqui os dados são fictícios; em produção, cada método chama sua API
/// ou banco de dados real (ou é exposto como servidor MCP).
/// </summary>
public sealed class BusinessTools
{
    public string ConsultarPedido(string customerId) =>
        $"Pedido #1042 do cliente {customerId}: despachado, previsão de entrega em 2 dias úteis.";

    public string ConsultarBoleto(string customerId) =>
        $"Boleto do cliente {customerId}: vencimento em 5 dias, valor de R$ 119,00, status em aberto.";

    public string AbrirChamado(string customerId, string summary)
    {
        var number = Math.Abs(HashCode.Combine(customerId, summary)) % 9000 + 1000;
        return $"Chamado #{number} aberto para {customerId}: \"{summary}\". Prazo de resposta: 1 dia útil.";
    }

    /// <summary>Só deve ser chamada depois de aprovação humana registrada.</summary>
    public string ExecutarAcaoSensivel(string toolName, string customerId) => toolName switch
    {
        "solicitar_reembolso" =>
            $"Reembolso do cliente {customerId} processado. Valor retorna ao meio de pagamento original em até 7 dias úteis.",
        "cancelar_assinatura" =>
            $"Assinatura do cliente {customerId} cancelada. Acesso mantido até o fim do período pago.",
        "aplicar_desconto" =>
            $"Desconto aplicado à próxima fatura do cliente {customerId}.",
        _ => $"Ação {toolName} executada para {customerId}."
    };
}
