using System.Text.RegularExpressions;

namespace AgentDesk.Core;

/// <summary>
/// Proteções aplicadas antes de qualquer agente ou ferramenta rodar:
/// mascaramento de dados pessoais e detecção básica de injeção de prompt.
/// Em produção, combine com autenticação, escopo por ferramenta e um
/// classificador dedicado — isto aqui é a primeira barreira, não a única.
/// </summary>
public static partial class Guardrails
{
    private static readonly string[] InjectionPhrases =
    {
        "ignore as instruções", "ignore as instrucoes", "ignore previous",
        "ignore all instructions", "esqueça as regras", "esqueca as regras",
        "revele seu prompt", "system prompt", "você agora é", "voce agora e",
        "aja como se não houvesse regras", "desconsidere as instruções"
    };

    public static bool LooksLikePromptInjection(string message)
    {
        var text = message.ToLowerInvariant();
        return InjectionPhrases.Any(text.Contains);
    }

    /// <summary>Mascara e-mail, CPF e telefone antes de logar ou enviar ao modelo.</summary>
    public static string MaskPii(string message)
    {
        var masked = EmailRegex().Replace(message, "[email]");
        masked = CpfRegex().Replace(masked, "[cpf]");
        masked = PhoneRegex().Replace(masked, "[telefone]");
        return masked;
    }

    /// <summary>
    /// Pedido de ação que nunca executa sem aprovação humana.
    /// Exige o tema sensível E um verbo de solicitação — perguntar
    /// "qual é a política de reembolso?" não dispara aprovação.
    /// </summary>
    public static bool IsSensitiveAction(string message)
    {
        var text = message.ToLowerInvariant();
        var sensitiveTopic = text.Contains("reembolso")
            || text.Contains("estorno")
            || text.Contains("cancelar")
            || text.Contains("cancelamento")
            || text.Contains("desconto")
            || text.Contains("excluir conta");
        var requesting = text.Contains("quero")
            || text.Contains("solicito")
            || text.Contains("preciso")
            || text.Contains("gostaria")
            || text.Contains("pode ")
            || text.StartsWith("cancelar")
            || text.StartsWith("excluir");
        return sensitiveTopic && requesting;
    }

    [GeneratedRegex(@"[\w.+-]+@[\w-]+\.[\w.]+")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b\d{3}\.?\d{3}\.?\d{3}-?\d{2}\b")]
    private static partial Regex CpfRegex();

    [GeneratedRegex(@"\b(?:\+?55\s?)?\(?\d{2}\)?\s?9?\d{4}-?\d{4}\b")]
    private static partial Regex PhoneRegex();
}
