using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Financas.Services.Nexo;

internal static class NumerosPorExtensoChie
{
    private const string Sinal = @"[+\-\u2212]";
    private const string Quantia = @"(?<inteiro>[0-9]{1,3}(?:\.[0-9]{3})+(?![0-9])|[0-9]+)(?:[,.](?<fracao>[0-9]+))?";
    private static readonly CultureInfo Pt = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly Regex Data = new(
        @"(?<![0-9])(?:[0-9]{1,2}/[0-9]{1,2}/[0-9]{4}|[0-9]{4}-[0-9]{2}-[0-9]{2}|[0-9]{1,2} de [\p{L}]+ de [0-9]{4})(?![0-9])",
        RegexOptions.IgnoreCase);
    private static readonly string[] FormatosData = ["d/M/yyyy", "dd/MM/yyyy", "yyyy-MM-dd", "d 'de' MMMM 'de' yyyy"];
    private static readonly Regex Moeda = new($@"(?<sinal>{Sinal})?[Rr]\$\s*(?<sinal>{Sinal})?\s*{Quantia}");
    private static readonly Regex Numero = new($@"(?<sinal>(?<![0-9]){Sinal})?{Quantia}(?<percentual>\s*%)?");
    private static readonly Regex BarraEntreNumeros = new(@"(?<=[0-9])/(?=[0-9])");
    private static readonly Regex EspacosDaPontuacao = new(@"\s+([,;:.!?…)\]])|([(\[])\s+");

    private static readonly string[] AteDezenove =
    [
        "zero", "um", "dois", "três", "quatro", "cinco", "seis", "sete", "oito", "nove",
        "dez", "onze", "doze", "treze", "quatorze", "quinze", "dezesseis", "dezessete", "dezoito", "dezenove"
    ];
    private static readonly string[] Dezenas = ["", "", "vinte", "trinta", "quarenta", "cinquenta", "sessenta", "setenta", "oitenta", "noventa"];
    private static readonly string[] Centenas =
    [
        "", "cento", "duzentos", "trezentos", "quatrocentos", "quinhentos",
        "seiscentos", "setecentos", "oitocentos", "novecentos"
    ];
    private static readonly (string Singular, string Plural)[] Escalas =
    [
        ("", ""), ("mil", "mil"), ("milhão", "milhões"), ("bilhão", "bilhões"),
        ("trilhão", "trilhões"), ("quatrilhão", "quatrilhões"), ("quintilhão", "quintilhões"),
        ("sextilhão", "sextilhões"), ("setilhão", "setilhões"), ("octilhão", "octilhões"),
        ("nonilhão", "nonilhões"), ("decilhão", "decilhões")
    ];

    internal static string Normalizar(string texto)
    {
        texto = Data.Replace(texto, PronunciarData);
        texto = BarraEntreNumeros.Replace(texto, " barra ");
        texto = Moeda.Replace(texto, valor => $" {PronunciarSinal(valor)}{PronunciarMoeda(valor)} ");
        texto = Numero.Replace(texto, valor =>
        {
            var quantia = PronunciarDecimal(ExtrairInteiro(valor), valor.Groups["fracao"].Value);
            var unidade = valor.Groups["percentual"].Success ? " por cento" : "";
            return $" {PronunciarSinal(valor)}{quantia}{unidade} ";
        });
        texto = texto.Replace("R$", " ", StringComparison.OrdinalIgnoreCase).Replace("%", " por cento ");
        texto = EspacosDaPontuacao.Replace(texto, "$1$2");
        return string.Join(' ', texto.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static string PronunciarData(Match valor)
    {
        if (!DateOnly.TryParseExact(valor.Value, FormatosData, Pt, DateTimeStyles.None, out var data))
            return valor.Value;

        var dia = data.Day == 1 ? "primeiro" : PronunciarGrupo(data.Day);
        var mes = data.ToString("MMMM", Pt);
        var ano = PronunciarInteiro(data.Year.ToString(CultureInfo.InvariantCulture));
        return $"{dia} de {mes} de {ano}";
    }

    private static string PronunciarMoeda(Match valor)
    {
        var reais = ExtrairInteiro(valor);
        var fracao = valor.Groups["fracao"].Value.TrimEnd('0');
        if (fracao.Length > 2)
            return $"{PronunciarDecimal(reais, fracao)} reais";

        var centavos = int.Parse(fracao.PadRight(2, '0'), CultureInfo.InvariantCulture);
        var unidade = reais switch
        {
            "1" => "real",
            _ when reais.Length > 6 && reais.EndsWith("000000", StringComparison.Ordinal) => "de reais",
            _ => "reais"
        };
        var valorEmReais = $"{PronunciarInteiro(reais)} {unidade}";
        if (centavos == 0)
            return valorEmReais;

        var valorEmCentavos = $"{PronunciarGrupo(centavos)} {(centavos == 1 ? "centavo" : "centavos")}";
        return reais == "0" ? valorEmCentavos : $"{valorEmReais} e {valorEmCentavos}";
    }

    private static string PronunciarSinal(Match valor) => valor.Groups["sinal"].Value switch
    {
        "-" or "\u2212" => "menos ",
        "+" => "mais ",
        _ => ""
    };

    private static string ExtrairInteiro(Match valor)
    {
        var inteiro = valor.Groups["inteiro"].Value.Replace(".", "").TrimStart('0');
        return inteiro.Length == 0 ? "0" : inteiro;
    }

    private static string PronunciarDecimal(string inteiro, string fracao)
    {
        var parteInteira = PronunciarInteiro(inteiro);
        if (fracao.Length == 0)
            return parteInteira;

        var parteFracionaria = fracao[0] == '0' ? PronunciarAlgarismos(fracao) : PronunciarInteiro(fracao);
        return $"{parteInteira} vírgula {parteFracionaria}";
    }

    private static string PronunciarInteiro(string algarismos)
    {
        if (algarismos == "0")
            return "zero";
        if (algarismos.Length > Escalas.Length * 3)
            return PronunciarAlgarismos(algarismos);

        var grupos = new List<(int Valor, int Escala)>();
        for (var fim = algarismos.Length; fim > 0; fim -= 3)
        {
            var inicio = Math.Max(fim - 3, 0);
            var valor = int.Parse(algarismos.AsSpan(inicio, fim - inicio), CultureInfo.InvariantCulture);
            if (valor > 0)
                grupos.Add((valor, (algarismos.Length - fim) / 3));
        }

        var texto = new StringBuilder();
        for (var i = grupos.Count - 1; i >= 0; i--)
        {
            var (valor, escala) = grupos[i];
            if (texto.Length > 0)
                texto.Append(i == 0 && (valor < 100 || valor % 100 == 0) ? " e " : " ");

            if (escala != 1 || valor != 1)
                texto.Append(PronunciarGrupo(valor));
            if (escala > 0)
            {
                if (escala != 1 || valor != 1)
                    texto.Append(' ');
                texto.Append(valor == 1 ? Escalas[escala].Singular : Escalas[escala].Plural);
            }
        }
        return texto.ToString();
    }

    private static string PronunciarGrupo(int numero)
    {
        if (numero < AteDezenove.Length)
            return AteDezenove[numero];
        if (numero < 100)
        {
            var dezena = Dezenas[numero / 10];
            return numero % 10 == 0 ? dezena : $"{dezena} e {AteDezenove[numero % 10]}";
        }
        if (numero == 100)
            return "cem";

        var centena = Centenas[numero / 100];
        return numero % 100 == 0 ? centena : $"{centena} e {PronunciarGrupo(numero % 100)}";
    }

    private static string PronunciarAlgarismos(string algarismos) =>
        string.Join(' ', algarismos.Select(algarismo => AteDezenove[algarismo - '0']));
}
