using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Financas.Contracts;
using Financas.Data;
using Financas.Models;
using Microsoft.EntityFrameworkCore;

namespace Financas.Services.Nexo;

public class FerramentasNexo(FinancasDbContext db, ConsultasPlanejamento planejamento)
{
    private const string Movimentacoes = "consultar_movimentacoes";
    private const string Comparacao = "comparar_periodos";
    private const string Planejamento = "consultar_planejamento";
    private const string Projecao = "projetar_mes";
    private const string Economia = "simular_economia";
    private const int LimiteItens = 6;
    private static readonly CultureInfo Pt = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static readonly object[] Definicoes =
    [
        Definir(Movimentacoes, "Consulta movimentações registradas. Saldo sem datas é o saldo acumulado dos registros.",
            ("inicio", Opcional("string", "Início inclusivo em AAAA-MM-DD ou null para todo o histórico.")),
            ("fim", Opcional("string", "Fim inclusivo em AAAA-MM-DD ou null para hoje.")),
            ("categoria", Opcional("string", "Nome exato de uma categoria, quando identificada pelo usuário.")),
            ("busca", Opcional("string", "Palavra ou trecho informado pelo usuário para buscar em descrições ou categorias.")),
            ("detalhe", Escolher("resumo", "receitas", "despesas", "saldo", "categorias", "lancamentos"))),
        Definir(Comparacao, "Compara receitas, despesas e saldos. O período A é a referência e B é o período analisado.",
            ("inicioA", Opcional("string", "Primeiro dia do período A em AAAA-MM-DD.")),
            ("fimA", Opcional("string", "Último dia do período A em AAAA-MM-DD.")),
            ("inicioB", Opcional("string", "Primeiro dia do período B em AAAA-MM-DD.")),
            ("fimB", Opcional("string", "Último dia do período B em AAAA-MM-DD ou null para hoje.")),
            ("categoria", Opcional("string", "Nome exato de uma categoria, se solicitado."))),
        Definir(Planejamento, "Consulta orçamentos, próximos vencimentos de despesas recorrentes ou progresso das metas.",
            ("area", Escolher("orcamentos", "recorrencias", "metas")),
            ("mes", Opcional("string", "Mês em AAAA-MM. Com null, usa o mês atual para orçamentos e lista os demais registros."))),
        Definir(Projecao, "Estima as despesas e o saldo das movimentações ao fim do mês atual a partir do ritmo de gastos registrado."),
        Definir(Economia, "Sugere uma área de revisão e estima quanto uma redução hipotética de despesas teria economizado no período.",
            ("inicio", Opcional("string", "Primeiro dia em AAAA-MM-DD. Use o início do mês atual quando não houver outro período.")),
            ("fim", Opcional("string", "Último dia em AAAA-MM-DD ou null para hoje.")),
            ("categoria", Opcional("string", "Nome exato da categoria. Com null, analisa a categoria com mais despesas.")),
            ("percentual", Opcional("number", "Percentual de redução maior que zero e de até 100. Null simula 10%.")))
    ];

    internal async Task<ConsultaNexo> ExecutarAsync(
        Guid usuarioId, DateOnly hoje, string nome, string argumentos, CancellationToken ct)
    {
        return nome switch
        {
            Movimentacoes => await ConsultarMovimentacoesAsync(usuarioId, hoje, Ler<FiltroMovimentacoes>(argumentos), ct),
            Comparacao => await CompararAsync(usuarioId, hoje, Ler<FiltroComparacao>(argumentos), ct),
            Planejamento => await ConsultarPlanejamentoAsync(usuarioId, hoje, Ler<FiltroPlanejamento>(argumentos), ct),
            Projecao => await ProjetarMesAsync(usuarioId, hoje, argumentos, ct),
            Economia => await SimularEconomiaAsync(usuarioId, hoje, Ler<FiltroEconomia>(argumentos), ct),
            _ => throw new ArgumentosNexoException("Ferramenta desconhecida.")
        };
    }

    private async Task<ConsultaNexo> ConsultarMovimentacoesAsync(
        Guid usuarioId, DateOnly hoje, FiltroMovimentacoes filtro, CancellationToken ct)
    {
        var periodo = LerPeriodo(filtro.Inicio, filtro.Fim, hoje);
        var categoria = LimparFiltro(filtro.Categoria);
        var busca = LimparFiltro(filtro.Busca);
        var titulo = periodo.Rotulo;
        if (categoria is not null) titulo += $" · {categoria}";
        if (busca is not null) titulo += $" · Busca por “{busca}”";

        var consulta = Filtrar(usuarioId, periodo, categoria, busca);
        if (filtro.Detalhe == "lancamentos")
        {
            var itens = await consulta.OrderByDescending(t => t.Data).ThenBy(t => t.Id).Take(LimiteItens)
                .Select(t => new { t.Descricao, t.Valor, t.Tipo, t.Data }).ToListAsync(ct);
            return Listar(titulo, itens, $"Não encontrei lançamentos nesse período.", "Últimos lançamentos",
                t => $"{Data(DateOnly.FromDateTime(t.Data))} · {t.Tipo} · {t.Descricao} · {Moeda(t.Valor)}",
                t => $"O lançamento mais recente foi {t.Descricao}, no valor de {Moeda(t.Valor)}.");
        }

        var resumo = await ResumirAsync(consulta, ct);
        if (filtro.Detalhe == "categorias")
        {
            var categorias = await CategoriasAsync(consulta, LimiteItens, ct);
            return Listar(titulo, categorias, $"Não encontrei despesas nesse período.", "Principais categorias de despesas",
                grupo => $"{grupo.Nome} · {Moeda(grupo.Total)} · {Contagem(grupo.Quantidade)}" +
                    (resumo.Despesas > 0 ? $" · {Percentual(grupo.Total / resumo.Despesas * 100)} dos gastos" : ""),
                grupo => $"Seu maior gasto foi em {grupo.Nome}, com {Moeda(grupo.Total)} no período.");
        }

        (List<string> Dados, FormattableString Fala) resposta = filtro.Detalhe switch
        {
            "receitas" => ([$"Receitas registradas de {Moeda(resumo.Receitas)} em {Contagem(resumo.Entradas)}."],
                $"Você recebeu {Moeda(resumo.Receitas)} nesse período."),
            "despesas" => ([$"Despesas registradas de {Moeda(resumo.Despesas)} em {Contagem(resumo.Saidas)}."],
                $"Você gastou {Moeda(resumo.Despesas)} nesse período."),
            "saldo" => ([$"O saldo dos lançamentos é de {Moeda(resumo.Saldo)}."],
                periodo.Inicio is null && periodo.Fim == hoje
                    ? (FormattableString)$"Seu saldo hoje está em {Moeda(resumo.Saldo)}."
                    : $"Seu saldo nesse período ficou em {Moeda(resumo.Saldo)}."),
            "resumo" => (LinhasResumo(resumo),
                $"Nesse período, você recebeu {Moeda(resumo.Receitas)} e gastou {Moeda(resumo.Despesas)}. O saldo ficou em {Moeda(resumo.Saldo)}."),
            _ => throw new ArgumentosNexoException("Escolha um detalhe de movimentações válido.")
        };
        if (resumo.Quantidade == 0)
            return new([new("dados", titulo, ["Não encontrei movimentações nesse período."])], false,
                $"Não encontrei movimentações nesse período.");
        if (filtro.Detalhe == "saldo")
            resposta.Dados.Add("Esse valor corresponde à diferença entre receitas e despesas registradas no Finanças.");
        return new([new("dados", titulo, resposta.Dados)], true, resposta.Fala);
    }

    private async Task<ConsultaNexo> CompararAsync(
        Guid usuarioId, DateOnly hoje, FiltroComparacao filtro, CancellationToken ct)
    {
        if (filtro.InicioA is null || filtro.FimA is null || filtro.InicioB is null)
            throw new ArgumentosNexoException("Informe o início dos dois períodos e o fim do período de referência.");

        var referencia = LerPeriodo(filtro.InicioA, filtro.FimA, hoje);
        var analise = LerPeriodo(filtro.InicioB, filtro.FimB, hoje);
        var categoria = LimparFiltro(filtro.Categoria);
        var anterior = await ResumirAsync(Filtrar(usuarioId, referencia, categoria), ct);
        var atual = await ResumirAsync(Filtrar(usuarioId, analise, categoria), ct);
        var titulo = $"{referencia.Rotulo} e {analise.Rotulo}";
        if (categoria is not null) titulo += $" · {categoria}";
        if (anterior.Quantidade == 0 && atual.Quantidade == 0)
            return new([new("dados", titulo, ["Não encontrei movimentações nos períodos comparados."])], false,
                $"Não encontrei movimentações nos dois períodos.");

        List<string> linhas =
        [
            Variacao("Receitas", anterior.Receitas, atual.Receitas),
            Variacao("Despesas", anterior.Despesas, atual.Despesas),
            Variacao("Saldo dos lançamentos", anterior.Saldo, atual.Saldo, usarPercentual: false)
        ];
        if (anterior.Quantidade == 0) linhas.Add("O período de referência está sem movimentações registradas.");
        if (atual.Quantidade == 0) linhas.Add("O período analisado está sem movimentações registradas.");
        return new([new("dados", titulo, linhas)], true,
            $"Você gastou {Moeda(anterior.Despesas)} no primeiro período e {Moeda(atual.Despesas)} no segundo. As receitas foram de {Moeda(anterior.Receitas)} e {Moeda(atual.Receitas)}, respectivamente. O saldo passou de {Moeda(anterior.Saldo)} para {Moeda(atual.Saldo)}.");
    }

    private async Task<ConsultaNexo> ConsultarPlanejamentoAsync(
        Guid usuarioId, DateOnly hoje, FiltroPlanejamento filtro, CancellationToken ct)
    {
        DateOnly? mes = filtro.Mes is null ? null : LerData($"{filtro.Mes}-01");
        if (filtro.Area == "orcamentos")
        {
            var inicio = mes ?? PrimeiroDia(hoje);
            var fim = inicio.AddMonths(1);
            var limite = hoje < inicio ? inicio : hoje < fim ? hoje.AddDays(1) : fim;
            var itens = await planejamento.OrcamentosAsync(usuarioId, inicio.ToDateTime(TimeOnly.MinValue),
                limite.ToDateTime(TimeOnly.MinValue), ct);
            var selecionados = itens.OrderByDescending(item => item.PercentualUsado).Take(LimiteItens).ToArray();
            return Listar(inicio.ToString("MMMM 'de' yyyy", Pt), selecionados,
                $"Você ainda não tem orçamentos cadastrados.", "Orçamentos com maior uso",
                item => $"{item.Categoria} · {Moeda(item.GastoNoMes)} de {Moeda(item.LimiteMensal)} usados ({Percentual(item.PercentualUsado)}).",
                item => $"Em {item.Categoria}, você usou {Moeda(item.GastoNoMes)} do limite de {Moeda(item.LimiteMensal)}.");
        }

        if (filtro.Area == "recorrencias")
        {
            var itens = await planejamento.RecorrenciasAsync(usuarioId, ct);
            var selecionados = itens.Where(item => NoMes(DateOnly.FromDateTime(item.ProximoVencimento), mes))
                .Take(LimiteItens).ToArray();
            return Listar("Vencimentos cadastrados", selecionados,
                $"Não encontrei despesas recorrentes para a consulta.", "Despesas recorrentes",
                item => $"{item.Descricao} · {Moeda(item.Valor)} · Vencimento em {Data(DateOnly.FromDateTime(item.ProximoVencimento))}.",
                item => $"A próxima conta da lista é {item.Descricao}, de {Moeda(item.Valor)}, com vencimento em {Data(DateOnly.FromDateTime(item.ProximoVencimento))}.");
        }

        if (filtro.Area == "metas")
        {
            var itens = await planejamento.MetasAsync(usuarioId, ct);
            var selecionados = itens.Where(item => mes is null || (item.Prazo is { } prazo && NoMes(DateOnly.FromDateTime(prazo), mes)))
                .Take(LimiteItens).ToArray();
            return Listar("Progresso cadastrado", selecionados, $"Não encontrei metas para a consulta.", "Metas de economia",
                item => $"{item.Nome} · {Moeda(item.ValorGuardado)} guardados de {Moeda(item.ValorAlvo)}" +
                    (item.Prazo is { } prazo ? $" · Prazo em {Data(DateOnly.FromDateTime(prazo))}." : "."),
                item => $"Para a meta {item.Nome}, você já guardou {Moeda(item.ValorGuardado)} de {Moeda(item.ValorAlvo)}.");
        }

        throw new ArgumentosNexoException("Escolha orçamentos, recorrências ou metas.");
    }

    private async Task<ConsultaNexo> ProjetarMesAsync(Guid usuarioId, DateOnly hoje, string argumentos, CancellationToken ct)
    {
        Ler<SemArgumentos>(argumentos);
        var inicio = PrimeiroDia(hoje);
        var periodo = new Periodo(inicio, hoje);
        var resumo = await ResumirAsync(Filtrar(usuarioId, periodo), ct);
        var diasDoMes = DateTime.DaysInMonth(hoje.Year, hoje.Month);
        List<string> dados = resumo.Quantidade > 0 ? LinhasResumo(resumo) : ["Não encontrei movimentações neste mês."];
        var atual = new BlocoNexo("dados", periodo.Rotulo, dados);

        if (hoje.Day == diasDoMes || resumo.Saidas == 0)
        {
            var texto = hoje.Day == diasDoMes
                ? "Hoje é o último dia do mês. Os lançamentos de hoje ainda podem mudar."
                : "Ainda não há despesas registradas neste mês para estimar o ritmo de gastos.";
            FormattableString fala = hoje.Day == diasDoMes
                ? (FormattableString)$"Hoje é o último dia do mês. Ainda podem entrar novos lançamentos."
                : $"Ainda não há gastos registrados para estimar o fechamento deste mês.";
            return new([atual, new("estimativa", "Fechamento do mês", [texto])], resumo.Quantidade > 0, fala);
        }

        var despesas = Math.Round(resumo.Despesas / hoje.Day * diasDoMes, 2, MidpointRounding.AwayFromZero);
        var saldoEstimado = resumo.Receitas - despesas;
        return new([atual, new("estimativa", "Fechamento do mês",
        [
            $"Se o ritmo diário de gastos continuar, as despesas podem fechar em {Moeda(despesas)}.",
            $"Mantendo apenas as receitas já registradas, o saldo estimado do mês é de {Moeda(saldoEstimado)}.",
            $"Usei as despesas dos primeiros {hoje.Day} dias e mantive a mesma média para os dias restantes. Novos lançamentos podem mudar o resultado."
        ])], true,
            $"Se você continuar gastando nesse ritmo, suas despesas podem fechar em {Moeda(despesas)}. Com as receitas já registradas, o saldo estimado é de {Moeda(saldoEstimado)}.");
    }

    private async Task<ConsultaNexo> SimularEconomiaAsync(
        Guid usuarioId, DateOnly hoje, FiltroEconomia filtro, CancellationToken ct)
    {
        var periodo = LerPeriodo(filtro.Inicio ?? PrimeiroDia(hoje).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), filtro.Fim, hoje);
        var categoria = LimparFiltro(filtro.Categoria);
        var percentual = filtro.Percentual ?? 10m;
        if (percentual is <= 0 or > 100)
            throw new ArgumentosNexoException("Informe um percentual maior que zero e de até 100.");

        var categorias = await CategoriasAsync(Filtrar(usuarioId, periodo, categoria), 1, ct);
        if (categorias.Count == 0)
            return new([new("dados", periodo.Rotulo, ["Não encontrei despesas para simular uma economia."])], false,
                $"Não encontrei gastos para simular uma economia.");

        var grupo = categorias[0];
        var economia = Math.Round(grupo.Total * (percentual / 100), 2, MidpointRounding.AwayFromZero);
        return new(
        [
            new("dados", periodo.Rotulo, [$"As despesas registradas em {grupo.Nome} somaram {Moeda(grupo.Total)}."]),
            new("estimativa", "Cenário de redução", [$"Uma redução hipotética de {Percentual(percentual)} nessas despesas teria poupado {Moeda(economia)} no período."]),
            new("recomendacao", "Onde revisar", [$"Confira os lançamentos de {grupo.Nome} e veja quais despesas podem ser reduzidas sem comprometer gastos essenciais."])
        ], true,
            $"Se você tivesse reduzido em {Percentual(percentual)} seus gastos com {grupo.Nome}, teria economizado {Moeda(economia)} nesse período.");
    }

    private IQueryable<Transacao> Filtrar(Guid usuarioId, Periodo periodo, string? categoria = null, string? busca = null)
    {
        var fimExclusivo = periodo.Fim.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var consulta = db.Transacoes.AsNoTracking().Where(t => t.UsuarioId == usuarioId && t.Data < fimExclusivo);
        if (periodo.Inicio is { } primeiroDia)
        {
            var inicio = primeiroDia.ToDateTime(TimeOnly.MinValue);
            consulta = consulta.Where(t => t.Data >= inicio);
        }
        if (categoria is not null)
        {
            var filtro = categoria.ToLowerInvariant();
            consulta = consulta.Where(t => (t.Categoria ?? "Sem categoria").ToLower() == filtro);
        }
        if (busca is not null)
        {
            var filtro = busca.ToLowerInvariant();
            consulta = consulta.Where(t => t.Descricao.ToLower().Contains(filtro) ||
                (t.Categoria != null && t.Categoria.ToLower().Contains(filtro)));
        }
        return consulta;
    }

    private static async Task<Resumo> ResumirAsync(IQueryable<Transacao> consulta, CancellationToken ct)
    {
        var totais = await consulta.GroupBy(t => t.Tipo)
            .Select(grupo => new { Tipo = grupo.Key, Total = grupo.Sum(t => t.Valor), Quantidade = grupo.Count() })
            .ToListAsync(ct);
        var receitas = totais.SingleOrDefault(t => t.Tipo == TipoTransacao.Receita);
        var despesas = totais.SingleOrDefault(t => t.Tipo == TipoTransacao.Despesa);
        return new(receitas?.Total ?? 0, despesas?.Total ?? 0, receitas?.Quantidade ?? 0, despesas?.Quantidade ?? 0);
    }

    private static Task<List<Categoria>> CategoriasAsync(IQueryable<Transacao> consulta, int limite, CancellationToken ct) =>
        consulta.Where(t => t.Tipo == TipoTransacao.Despesa)
            .GroupBy(t => t.Categoria ?? "Sem categoria")
            .Select(grupo => new { Nome = grupo.Key, Total = grupo.Sum(t => t.Valor), Quantidade = grupo.Count() })
            .Where(grupo => grupo.Total > 0)
            .OrderByDescending(grupo => grupo.Total).ThenBy(grupo => grupo.Nome).Take(limite)
            .Select(grupo => new Categoria(grupo.Nome, grupo.Total, grupo.Quantidade)).ToListAsync(ct);

    private static List<string> LinhasResumo(Resumo resumo) =>
    [
        $"Receitas registradas de {Moeda(resumo.Receitas)}.",
        $"Despesas registradas de {Moeda(resumo.Despesas)}.",
        $"Saldo dos lançamentos de {Moeda(resumo.Saldo)}."
    ];

    private static string Variacao(string nome, decimal anterior, decimal atual, bool usarPercentual = true)
    {
        var diferenca = atual - anterior;
        var variacao = usarPercentual && anterior > 0 ? $" ({Percentual(diferenca / anterior * 100)})" : "";
        return $"{nome} de {Moeda(anterior)} no período de referência e {Moeda(atual)} no período analisado. Diferença de {Moeda(diferenca)}{variacao}.";
    }

    private static ConsultaNexo Listar<T>(string titulo, IReadOnlyList<T> itens, FormattableString vazio, string tipo,
        Func<T, string> formatar, Func<T, FormattableString> resumir) =>
        itens.Count == 0
            ? new([new("dados", titulo, [vazio.ToString(Pt)])], false, vazio)
            : new([new("dados", $"{tipo} · {titulo}", itens.Select(formatar).ToList())], true, resumir(itens[0]));

    private static Periodo LerPeriodo(string? inicio, string? fim, DateOnly hoje)
    {
        DateOnly? primeiroDia = inicio is null ? null : LerData(inicio);
        var ultimoDia = fim is null ? hoje : LerData(fim);
        if (primeiroDia > ultimoDia || primeiroDia > hoje)
            throw new ArgumentosNexoException("Use um período ordenado que inclua datas até hoje.");
        return new(primeiroDia, ultimoDia > hoje ? hoje : ultimoDia);
    }

    private static DateOnly LerData(string texto) =>
        DateOnly.TryParseExact(texto, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var data) &&
        data.Year is >= 1000 and < 9999 ? data : throw new ArgumentosNexoException("Use uma data válida em AAAA-MM-DD.");

    private static bool NoMes(DateOnly data, DateOnly? mes) => mes is null || PrimeiroDia(data) == mes;
    private static DateOnly PrimeiroDia(DateOnly data) => new(data.Year, data.Month, 1);
    private static string Data(DateOnly data) => data.ToString("dd/MM/yyyy", Pt);
    private static string Moeda(decimal valor) => valor.ToString("C2", Pt);
    private static string Percentual(decimal valor) => $"{valor.ToString("0.##", Pt)}%";
    private static string Contagem(int quantidade) => $"{quantidade} {(quantidade == 1 ? "lançamento" : "lançamentos")}";

    private static string? LimparFiltro(string? filtro)
    {
        if (filtro?.Length > 100)
            throw new ArgumentosNexoException("Use até 100 caracteres para filtrar movimentações.");
        return string.IsNullOrWhiteSpace(filtro) ? null : filtro.Trim();
    }

    private static T Ler<T>(string argumentos) =>
        argumentos.Length <= 1600 && JsonSerializer.Deserialize<T>(argumentos, Json) is { } filtro
            ? filtro : throw new ArgumentosNexoException("Os argumentos da ferramenta estão inválidos.");

    private static object Definir(string name, string description, params (string Nome, object Schema)[] campos) => new
    {
        type = "function",
        function = new
        {
            name,
            description,
            parameters = new
            {
                type = "object",
                properties = campos.ToDictionary(campo => campo.Nome, campo => campo.Schema),
                required = campos.Select(campo => campo.Nome).ToArray(),
                additionalProperties = false
            }
        }
    };

    private static object Opcional(string tipo, string descricao) => new { type = new[] { tipo, "null" }, description = descricao };
    private static object Escolher(params string[] opcoes) => new { type = "string", @enum = opcoes };

    private sealed record FiltroMovimentacoes(string? Inicio, string? Fim, string? Categoria, string? Busca, string Detalhe);
    private sealed record FiltroComparacao(string? InicioA, string? FimA, string? InicioB, string? FimB, string? Categoria);
    private sealed record FiltroPlanejamento(string Area, string? Mes);
    private sealed record FiltroEconomia(string? Inicio, string? Fim, string? Categoria, decimal? Percentual);
    private sealed record SemArgumentos;
    private sealed record Categoria(string Nome, decimal Total, int Quantidade);

    private readonly record struct Periodo(DateOnly? Inicio, DateOnly Fim)
    {
        public string Rotulo => Inicio is { } inicio ? $"{Data(inicio)} a {Data(Fim)}" : $"Até {Data(Fim)}";
    }

    private readonly record struct Resumo(decimal Receitas, decimal Despesas, int Entradas, int Saidas)
    {
        public decimal Saldo => Receitas - Despesas;
        public int Quantidade => Entradas + Saidas;
    }
}

internal sealed record ConsultaNexo(IReadOnlyList<BlocoNexo> Blocos, bool TemRegistros, FormattableString ResumoFalado);
internal sealed class ArgumentosNexoException(string message) : Exception(message);
