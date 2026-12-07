using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Financas.Services.Nexo;

public sealed class GroqOptions
{
    public string? ApiKey { get; set; }
    public string BaseUrl { get; set; } = "https://api.groq.com/openai/v1";
    public string Model { get; set; } = "openai/gpt-oss-120b";
}

public sealed class GeminiOptions
{
    public string? ApiKey { get; set; }
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta/openai/";
    public string Model { get; set; } = "gemini-3.8-flash";
}

internal enum ProvedorChie
{
    Groq,
    Gemini
}

public sealed class ModeloNexo(
    HttpClient http, IOptions<GroqOptions> groq, IOptions<GeminiOptions> gemini, ILogger<ModeloNexo> logger)
{
    private const int LimiteTokens = 4096;
    internal async Task<SaidaModeloNexo> GerarAsync(
        ProvedorChie provedor, string instrucoes, IReadOnlyList<object> entradas, CancellationToken ct)
    {
        var usarGroq = provedor == ProvedorChie.Groq;
        var (baseUrl, modelo, chave) = usarGroq
            ? (groq.Value.BaseUrl, groq.Value.Model, groq.Value.ApiKey)
            : (gemini.Value.BaseUrl, gemini.Value.Model, gemini.Value.ApiKey);
        if (string.IsNullOrWhiteSpace(chave))
            throw new NexoIndisponivelException($"A Chie está indisponível. O provedor {provedor} precisa ser configurado.");

        var endpoint = ResolverEndpoint(baseUrl);
        var payload = new Dictionary<string, object>
        {
            ["model"] = modelo.Trim(),
            ["messages"] = entradas.Prepend(new { role = "system", content = instrucoes }),
            ["tools"] = FerramentasNexo.Definicoes,
            ["tool_choice"] = "auto",
            [usarGroq ? "max_completion_tokens" : "max_tokens"] = LimiteTokens
        };
        if (usarGroq)
        {
            // O GPT-OSS na Groq não aceita response_format junto com ferramentas.
            payload["parallel_tool_calls"] = false;
            payload["reasoning_effort"] = "low";
        }
        else
        {
            payload["response_format"] = new { type = "json_object" };
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", chave.Trim());

        try
        {
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                var codigo = (int)response.StatusCode;
                logger.LogWarning("O provedor {Provedor} da Chie retornou HTTP {StatusCode}.", provedor, codigo);
                throw new NexoIndisponivelException(permiteFallback: usarGroq && (codigo is 429 or >= 500 and <= 599));
            }

            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            return LerSaida(document.RootElement);
        }
        catch (Exception erro) when (erro is HttpRequestException or IOException or JsonException or
            KeyNotFoundException or InvalidOperationException)
        {
            logger.LogWarning("Falha na comunicação com o provedor {Provedor} da Chie ({Tipo}).",
                provedor, erro.GetType().Name);
            throw new NexoIndisponivelException();
        }
    }

    private static Uri ResolverEndpoint(string baseUrl)
    {
        if (!Uri.TryCreate(baseUrl?.Trim(), UriKind.Absolute, out var url) ||
            url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length > 0)
        {
            throw new NexoIndisponivelException("A Chie está indisponível. Configure uma URL HTTPS válida para o serviço de IA.");
        }

        const string rota = "/chat/completions";
        var caminho = url.AbsolutePath.TrimEnd('/');
        return new UriBuilder(url)
        {
            Path = caminho.EndsWith(rota, StringComparison.Ordinal) ? caminho : caminho + rota,
            Fragment = string.Empty
        }.Uri;
    }

    private static SaidaModeloNexo LerSaida(JsonElement raiz)
    {
        var escolha = raiz.GetProperty("choices").EnumerateArray().FirstOrDefault();
        var mensagem = escolha.GetProperty("message");
        if (LerCampo(mensagem, "role") != "assistant")
            throw new JsonException();

        var motivo = LerCampo(escolha, "finish_reason");
        if (motivo == "stop")
            return new([], LerEscolha(LerCampo(mensagem, "content")));
        if (motivo != "tool_calls")
            throw new NexoIndisponivelException();

        var chamadas = mensagem.GetProperty("tool_calls").EnumerateArray().Select(LerChamada).ToArray();
        if (chamadas.Length == 0)
            throw new JsonException();

        return new(chamadas, null, mensagem.Clone());
    }

    private static EscolhaNexo LerEscolha(string conteudo)
    {
        var json = conteudo.Trim();
        var quebra = json.IndexOf('\n');
        if (quebra >= 0 && json.EndsWith("```", StringComparison.Ordinal) &&
            json[..quebra].TrimEnd().ToLowerInvariant() is "```" or "```json")
            json = json[(quebra + 1)..^3];

        using var documento = JsonDocument.Parse(json);
        var objeto = documento.RootElement;
        var tipo = LerCampo(objeto, "tipo");
        var consultas = objeto.GetProperty("consultas").Deserialize<string[]>() ?? throw new JsonException();
        return new(tipo, consultas, LerTextoOpcional("displayText"), LerTextoOpcional("spokenText"));

        string? LerTextoOpcional(string campo) =>
            objeto.TryGetProperty(campo, out var valor) && valor.ValueKind == JsonValueKind.String ? valor.GetString() : null;
    }

    private static ChamadaNexo LerChamada(JsonElement chamada)
    {
        if (LerCampo(chamada, "type") != "function")
            throw new JsonException();

        var funcao = chamada.GetProperty("function");
        return new(LerCampo(chamada, "id"), LerCampo(funcao, "name"), LerCampo(funcao, "arguments"));
    }

    private static string LerCampo(JsonElement item, string campo) =>
        item.GetProperty(campo).GetString() ?? throw new JsonException();
}

internal sealed record ChamadaNexo(string Id, string Nome, string Argumentos);
internal sealed record EscolhaNexo(string Tipo, string[] Consultas, string? DisplayText, string? SpokenText);
internal sealed record SaidaModeloNexo(
    IReadOnlyList<ChamadaNexo> Chamadas,
    EscolhaNexo? Escolha,
    JsonElement? MensagemComFerramentas = null);

internal sealed class NexoIndisponivelException(
    string message = "A Chie está temporariamente indisponível. Tente novamente em instantes.",
    bool permiteFallback = false) : Exception(message)
{
    internal bool PermiteFallback { get; } = permiteFallback;
}
