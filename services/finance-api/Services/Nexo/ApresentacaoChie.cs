using Financas.Contracts;

namespace Financas.Services.Nexo;

internal static class ApresentacaoChie
{
    internal static string ParaWhatsApp(MensagemNexo mensagem)
    {
        var blocos = mensagem.Blocos.Select(bloco =>
            string.Join('\n', bloco.Linhas.Select(linha => linha.Replace(" · ", ", ")).Prepend($"*{Titulo(bloco)}*")));
        return string.Join("\n\n", blocos.Prepend(mensagem.Texto).Where(texto => !string.IsNullOrWhiteSpace(texto)));
    }

    internal static string ParaFala(MensagemNexo mensagem)
    {
        var trechos = mensagem.Blocos.SelectMany(bloco => bloco.Linhas.Prepend(Titulo(bloco))).Prepend(mensagem.Texto);
        return string.Join(' ', string.Join('\n', trechos).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(LimparLinha).Where(linha => linha.Length > 0)
            .Select(linha => ".!?…".Contains(linha[^1]) ? linha : linha + "."));
    }

    private static string LimparLinha(string linha)
    {
        var texto = linha.Replace("**", "").Replace("*", "").Replace("#", "").Replace("•", " ")
            .Replace("`", "").Replace(" · ", ", ").Trim();
        if (texto.StartsWith("- ", StringComparison.Ordinal))
            texto = texto[2..];
        return string.Join(' ', texto.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static string Titulo(BlocoNexo bloco) => bloco.Tipo switch
    {
        "estimativa" => $"Estimativa de {bloco.Titulo}",
        "recomendacao" => $"Sugestão. {bloco.Titulo}",
        _ => bloco.Titulo
    };
}
