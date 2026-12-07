using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Financas.Contracts;

namespace Financas.Services.Nexo;

internal static class ApresentacaoChie
{
    private static readonly CultureInfo Pt = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly Regex Referencias = new(@"\[\[c[0-9]+:[0-9]+\]\]");
    private static readonly Regex Lista = new(@"^\s*(?:[-+•]|[0-9]+[.)])\s+", RegexOptions.Multiline);
    private static readonly Regex Markdown = new(@"[\\*_#`•~|]");
    private static readonly Regex Link = new(@"!?\[([^\]\r\n]+)\]\([^\)\r\n]+\)");
    private static readonly Regex TagHtml = new(@"</?[a-zA-Z][^>\r\n]*>");
    private static readonly Regex RotuloFala = new(@"^dados registrados(?:\s*[:.—-]\s*|$)", RegexOptions.IgnoreCase);
    private static readonly Regex Frases = new(@"(?<=[.!?…])\s+");
    private static readonly Regex CaracteresMarkdown = new(@"[\\*_#`\[\]<>]");

    internal static string ResumoParaModelo(string id, FormattableString resumo)
    {
        var referencias = Enumerable.Range(1, resumo.ArgumentCount).Select(indice => (object)Referencia(id, indice)).ToArray();
        return string.Format(Pt, resumo.Format, referencias);
    }

    internal static MensagemNexo MontarResposta(MensagemNexo mensagem, EscolhaNexo escolha,
        IReadOnlyList<KeyValuePair<string, ConsultaNexo>> consultas)
    {
        var valores = consultas.SelectMany(consulta => consulta.Value.ResumoFalado.GetArguments()
                .Select((valor, indice) => KeyValuePair.Create(Referencia(consulta.Key, indice + 1), Convert.ToString(valor, Pt) ?? "")))
            .ToDictionary(par => par.Key, par => par.Value, StringComparer.Ordinal);

        var paraTela = ResolverTexto(escolha.DisplayText, valores, paraFala: false);
        var paraFala = LimparFala(ResolverTexto(escolha.SpokenText, valores, paraFala: true));
        if (paraFala.Length == 0)
            paraFala = consultas.Count == 0
                ? FalaLegada(mensagem)
                : LimparFala(string.Join(' ', consultas.Select(consulta => consulta.Value.ResumoFalado.ToString(Pt))));

        return mensagem with
        {
            DisplayText = ComporTela(paraTela ?? mensagem.Texto, mensagem.Blocos),
            SpokenText = paraFala
        };
    }

    internal static string ParaTela(MensagemNexo mensagem) =>
        mensagem.DisplayText ?? ComporTela(mensagem.Texto, mensagem.Blocos);

    internal static string ParaFala(MensagemNexo mensagem)
    {
        var fala = LimparFala(mensagem.SpokenText);
        return fala.Length > 0 ? fala : FalaLegada(mensagem);
    }

    internal static string ParaWhatsApp(MensagemNexo mensagem)
    {
        var blocos = mensagem.Blocos.Select(bloco =>
            string.Join('\n', bloco.Linhas.Select(linha => linha.Replace(" · ", ", ")).Prepend($"*{Titulo(bloco)}*")));
        return string.Join("\n\n", blocos.Prepend(mensagem.Texto).Where(texto => !string.IsNullOrWhiteSpace(texto)));
    }

    internal static string LimparFala(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return "";

        var fala = string.Join(' ', texto.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(LimparLinha).Where(linha => linha.Length > 0));
        return Pontuar(string.Join(' ', Frases.Split(fala).Take(3)));
    }

    private static string FalaLegada(MensagemNexo mensagem)
    {
        if (mensagem.Blocos.Count == 0)
            return LimparFala(mensagem.Texto);

        var linhas = mensagem.Texto.Split('\n').Concat(mensagem.Blocos.SelectMany(bloco => bloco.Linhas))
            .Select(linha => linha.Trim()).Where(linha => !linha.StartsWith('#')).Select(Pontuar);
        return LimparFala(string.Join('\n', linhas));
    }

    private static string ComporTela(string texto, IReadOnlyList<BlocoNexo> blocos)
    {
        var detalhes = blocos.Select(bloco =>
        {
            var rotulo = bloco.Tipo switch { "estimativa" => "Estimativa", "recomendacao" => "Recomendação", _ => "Dados registrados" };
            var linhas = string.Join('\n', bloco.Linhas.Select(linha => $"- {EscaparMarkdown(linha)}"));
            return $"### {rotulo}\n**{EscaparMarkdown(bloco.Titulo)}**\n\n{linhas}";
        });
        return string.Join("\n\n", detalhes.Prepend(texto).Where(trecho => !string.IsNullOrWhiteSpace(trecho)));
    }

    private static string? ResolverTexto(string? texto, IReadOnlyDictionary<string, string> valores, bool paraFala)
    {
        if (string.IsNullOrWhiteSpace(texto) || texto.Length > (paraFala ? 600 : 2400))
            return null;

        var referencias = Referencias.Matches(texto);
        var semReferencias = Lista.Replace(Referencias.Replace(texto, ""), "");
        if (semReferencias.Any(char.IsDigit) || semReferencias.Contains("R$", StringComparison.OrdinalIgnoreCase) ||
            semReferencias.Contains("[[", StringComparison.Ordinal) || semReferencias.Contains("]]", StringComparison.Ordinal) ||
            referencias.Any(referencia => !valores.ContainsKey(referencia.Value)) ||
            (paraFala && valores.Count > 0 && referencias.Count == 0))
            return null;

        return Referencias.Replace(texto.Trim(), referencia => paraFala
            ? valores[referencia.Value]
            : EscaparMarkdown(valores[referencia.Value]));
    }

    private static string LimparLinha(string linha)
    {
        var texto = TagHtml.Replace(Link.Replace(Lista.Replace(linha, ""), "$1"), "");
        texto = Markdown.Replace(texto, "").Replace(" · ", ", ").Trim();
        var limpo = new StringBuilder(texto.Length);
        foreach (var runa in texto.EnumerateRunes())
        {
            if (Rune.IsDigit(runa))
                limpo.Append((char)('0' + (int)Rune.GetNumericValue(runa)));
            else if (Rune.GetUnicodeCategory(runa) is not (UnicodeCategory.OtherSymbol or UnicodeCategory.Format) &&
                runa.Value is not (0xFE0E or 0xFE0F or 0x20E3 or (>= 0x1F3FB and <= 0x1F3FF)))
                limpo.Append(runa.ToString());
        }

        texto = string.Join(' ', limpo.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        texto = RotuloFala.Replace(texto, "");
        if (texto.Contains("diferença entre receitas e despesas", StringComparison.OrdinalIgnoreCase))
            return "";

        return NumerosPorExtensoChie.Normalizar(texto);
    }

    private static string Pontuar(string texto) =>
        texto.Length == 0 || ".!?…".Contains(texto[^1]) ? texto : texto + ".";

    private static string Referencia(string id, int indice) => $"[[{id}:{indice}]]";

    private static string EscaparMarkdown(string texto) =>
        CaracteresMarkdown.Replace(texto.Replace('\r', ' ').Replace('\n', ' '), @"\$&");

    private static string Titulo(BlocoNexo bloco) => bloco.Tipo switch
    {
        "estimativa" => $"Estimativa de {bloco.Titulo}",
        "recomendacao" => $"Sugestão. {bloco.Titulo}",
        _ => bloco.Titulo
    };
}
