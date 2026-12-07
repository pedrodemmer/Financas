using System.Text.Json;
using Financas.Contracts;

namespace Financas.Services.Nexo;

public sealed class AssistenteNexo(ModeloNexo modelo, FerramentasNexo ferramentas, TimeProvider relogio)
{
    private const int LimiteConsultas = 8;
    private static readonly TimeZoneInfo Fuso = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal async Task<TurnoNexo> ResponderAsync(
        Guid usuarioId, string pergunta, IReadOnlyList<TurnoNexo> historico, CancellationToken ct,
        bool isVoiceMode = false)
    {
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        prazo.CancelAfter(TimeSpan.FromSeconds(25));
        var hoje = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(relogio.GetUtcNow(), Fuso).DateTime);
        var instrucoes = PromptChie.Montar(hoje, isVoiceMode);

        try
        {
            try
            {
                return await ResponderComProvedorAsync(
                    ProvedorChie.Groq, usuarioId, pergunta, historico, hoje, instrucoes, prazo.Token);
            }
            catch (NexoIndisponivelException erro) when (erro.PermiteFallback)
            {
                // As mensagens intermediárias de ferramentas pertencem ao provedor que as emitiu.
                return await ResponderComProvedorAsync(
                    ProvedorChie.Gemini, usuarioId, pergunta, historico, hoje, instrucoes, prazo.Token);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new NexoIndisponivelException("A Chie levou mais tempo do que o esperado. Tente novamente.");
        }
    }

    private async Task<TurnoNexo> ResponderComProvedorAsync(
        ProvedorChie provedor, Guid usuarioId, string pergunta, IReadOnlyList<TurnoNexo> historico,
        DateOnly hoje, string instrucoes, CancellationToken ct)
    {
        var entradas = new List<object>();
        foreach (var turno in historico.TakeLast(5))
        {
            entradas.Add(new { role = "user", content = turno.Pergunta });
            entradas.Add(new { role = "assistant", content = turno.Contexto });
        }
        entradas.Add(new { role = "user", content = pergunta });

        var consultas = new Dictionary<string, (ConsultaNexo Resultado, string Contexto)>();
        var quantidadeChamadas = 0;
        while (true)
        {
            var saida = await modelo.GerarAsync(provedor, instrucoes, entradas, ct);
            if (saida.MensagemComFerramentas is not { } mensagemComFerramentas)
                return MontarResposta(pergunta, saida.Escolha, consultas);
            quantidadeChamadas += saida.Chamadas.Count;
            if (quantidadeChamadas > LimiteConsultas)
                throw new NexoIndisponivelException("Não foi possível concluir a análise. Tente fazer uma pergunta mais específica.");

            entradas.Add(mensagemComFerramentas);
            foreach (var chamada in saida.Chamadas)
            {
                string resultado;
                try
                {
                    var consulta = await ferramentas.ExecutarAsync(usuarioId, hoje, chamada.Nome, chamada.Argumentos, ct);
                    var id = $"c{consultas.Count + 1}";
                    consultas.Add(id, (consulta, $"{chamada.Nome} {chamada.Argumentos}"));
                    resultado = JsonSerializer.Serialize(new
                    {
                        consulta = id,
                        temRegistros = consulta.TemRegistros,
                        tipos = consulta.Blocos.Select(bloco => bloco.Tipo).Distinct(),
                        resumoParaRedigir = ApresentacaoChie.ResumoParaModelo(id, consulta.ResumoFalado)
                    }, Json);
                }
                catch (Exception erro) when (erro is ArgumentosNexoException or JsonException)
                {
                    resultado = JsonSerializer.Serialize(new
                    {
                        erro = erro is ArgumentosNexoException ? erro.Message : "Use os campos e tipos definidos na ferramenta."
                    }, Json);
                }
                entradas.Add(new { role = "tool", tool_call_id = chamada.Id, content = resultado });
            }
        }
    }

    private static TurnoNexo MontarResposta(
        string pergunta, EscolhaNexo? escolha, Dictionary<string, (ConsultaNexo Resultado, string Contexto)> consultas)
    {
        if (escolha is null || escolha.Consultas is null)
            throw new NexoIndisponivelException();

        if (escolha.Tipo == "resultado")
        {
            var ids = escolha.Consultas.Distinct().ToArray();
            if (ids.Length == 0 || ids.Any(id => id is null || !consultas.ContainsKey(id)))
                throw new NexoIndisponivelException();
            var selecionadas = ids.Select(id => KeyValuePair.Create(id, consultas[id].Resultado)).ToArray();
            var blocos = selecionadas.SelectMany(item => item.Value.Blocos).ToList();
            var contexto = "Consultas selecionadas para a resposta: " + string.Join(" | ", ids.Select(id => consultas[id].Contexto));
            return new(pergunta, ApresentacaoChie.MontarResposta(new("nexo", "", blocos), escolha, selecionadas), contexto);
        }

        var texto = escolha.Tipo switch
        {
            "saudacao" => "Olá! Sou a Chie. Posso ajudar você a entender seu saldo, seus gastos e seus planos.",
            "periodo" => "Qual período você quer analisar?",
            "categoria" => "Qual categoria de gastos você quer consultar?",
            "detalhe" => "Você pode me dizer o que quer analisar nas suas finanças?",
            "alterar_lancamento" => "Para registrar, editar ou excluir um lançamento, abra Transações no aplicativo do Finanças. Posso consultar os dados que você registrar lá.",
            "investimento" => "Para avaliar um investimento, considere seu objetivo, quando pode precisar do dinheiro e quanto risco você aceita. Posso explicar como liquidez e risco funcionam.",
            "fora_do_escopo" => "Posso consultar lançamentos, comparar períodos e analisar seu planejamento no Finanças.",
            _ => throw new NexoIndisponivelException()
        };
        // As respostas de limite de escopo mantêm as orientações do Finanças.
        if (escolha.Tipo is "alterar_lancamento" or "investimento" or "fora_do_escopo")
            escolha = escolha with { DisplayText = null, SpokenText = null };
        return new(pergunta, ApresentacaoChie.MontarResposta(new("nexo", texto, []), escolha, []), texto);
    }
}

internal sealed record TurnoNexo(
    string Pergunta, MensagemNexo Resposta, string Contexto, string? ChaveMensagemWhatsApp = null,
    string? HashAudioWhatsApp = null);
