using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace AgentDesk.Core;

/// <summary>
/// Abstração do modelo de linguagem. O restante do sistema não sabe
/// (nem precisa saber) qual provedor está por trás — é o mesmo papel
/// que o IChatClient do Microsoft.Extensions.AI cumpre no ecossistema .NET.
/// </summary>
public interface IChatModel
{
    string Name { get; }
    Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default);
}

/// <summary>
/// Modelo determinístico para rodar a demo sem chave de API e sem custo.
/// Ele monta a resposta a partir do contexto recebido, do mesmo jeito que
/// um LLM faria com o contexto do RAG — só que sem "inventar" nada.
/// </summary>
public sealed class MockChatModel : IChatModel
{
    public string Name => "mock-deterministico";

    public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
    {
        // O userPrompt chega no formato "Pergunta: ...\nContexto:\n- trecho..."
        var contextMarker = "Contexto:\n";
        var index = userPrompt.IndexOf(contextMarker, StringComparison.Ordinal);
        if (index < 0)
            return Task.FromResult("Não encontrei essa informação na base de conhecimento. Posso abrir um chamado para um atendente?");

        var context = userPrompt[(index + contextMarker.Length)..].Trim();
        var firstSnippet = context.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()?.TrimStart('-', ' ') ?? string.Empty;

        return Task.FromResult(firstSnippet.Length == 0
            ? "Não encontrei essa informação na base de conhecimento. Posso abrir um chamado para um atendente?"
            : firstSnippet);
    }
}

/// <summary>
/// Cliente para qualquer API compatível com o formato OpenAI
/// (OpenAI, Azure OpenAI via gateway, Ollama, etc.).
/// Configure com as variáveis de ambiente:
///   LLM_BASE_URL  ex.: https://api.openai.com/v1
///   LLM_API_KEY   sua chave (nunca commite no repositório)
///   LLM_MODEL     ex.: gpt-4o-mini
/// Sem essas variáveis, a aplicação usa o <see cref="MockChatModel"/>.
/// </summary>
public sealed class OpenAiCompatibleChatModel : IChatModel
{
    private readonly HttpClient _http = new();
    private readonly string _baseUrl;
    private readonly string _apiKey;
    private readonly string _model;

    public OpenAiCompatibleChatModel(string baseUrl, string apiKey, string model)
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _apiKey = apiKey;
        _model = model;
    }

    public string Name => _model;

    public async Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default)
    {
        var payload = JsonSerializer.Serialize(new
        {
            model = _model,
            temperature = 0.2,
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            }
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/chat/completions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var response = await _http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? string.Empty;
    }

    public static IChatModel FromEnvironment()
    {
        var baseUrl = Environment.GetEnvironmentVariable("LLM_BASE_URL");
        var apiKey = Environment.GetEnvironmentVariable("LLM_API_KEY");
        var model = Environment.GetEnvironmentVariable("LLM_MODEL");

        return !string.IsNullOrWhiteSpace(baseUrl)
               && !string.IsNullOrWhiteSpace(apiKey)
               && !string.IsNullOrWhiteSpace(model)
            ? new OpenAiCompatibleChatModel(baseUrl, apiKey, model)
            : new MockChatModel();
    }
}
