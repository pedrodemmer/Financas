using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.RateLimiting;
using Financas.Contracts;
using Financas.Data;
using Financas.Models;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace Financas.Services.Nexo;

public sealed class ConversaNexoService(
    FinancasDbContext db, AssistenteNexo assistente, TranscritorChie transcritor, PartitionedRateLimiter<Guid> limiteMensagens)
{
    public const int LimiteTexto = 1200;
    private const int LimiteTurnos = 30;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ConversaNexoResponse> ObterAsync(Guid usuarioId, CancellationToken ct)
    {
        var conversa = await db.ConversasNexo.AsNoTracking().SingleOrDefaultAsync(x => x.UsuarioId == usuarioId, ct);
        return ParaResposta(conversa?.Revisao ?? Guid.Empty, LerHistorico(conversa));
    }

    internal async Task<ConversaNexoResponse?> AtualizarAsync(
        Guid usuarioId, Guid revisao, EntradaChie? entrada, CancellationToken ct)
    {
        var conversa = await db.ConversasNexo.SingleOrDefaultAsync(x => x.UsuarioId == usuarioId, ct);
        if (revisao != (conversa?.Revisao ?? Guid.Empty))
            return null;

        TurnoNexo[] turnos = [];
        if (entrada is not null)
        {
            var historico = LerHistorico(conversa);
            var turno = await GerarTurnoAsync(usuarioId, entrada, historico, LimiteTexto, ct);
            turnos = AcrescentarTurno(historico, turno);
        }

        var novaRevisao = await SalvarAsync(usuarioId, conversa, turnos, ct);
        return novaRevisao is { } atual ? ParaResposta(atual, turnos) : null;
    }

    internal async Task<MensagemNexo?> ResponderWhatsAppAsync(
        Guid usuarioId, EntradaChie entrada, string? chaveMensagem, int limiteTexto, CancellationToken ct)
    {
        var conversa = await db.ConversasNexo.SingleOrDefaultAsync(x => x.UsuarioId == usuarioId, ct);
        var historico = LerHistorico(conversa);
        string? hashAudio = null;
        if (chaveMensagem is not null && entrada.Audio is { } audio)
        {
            await using var stream = audio.Arquivo.OpenReadStream();
            hashAudio = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));
        }
        var repetida = BuscarMensagem(historico, chaveMensagem);
        if (repetida is not null)
            return Corresponde(repetida) ? repetida.Resposta : null;

        var turno = await GerarTurnoAsync(usuarioId, entrada, historico, limiteTexto, ct);
        turno = turno with { ChaveMensagemWhatsApp = chaveMensagem, HashAudioWhatsApp = hashAudio };
        if (await SalvarAsync(usuarioId, conversa, AcrescentarTurno(historico, turno), ct) is not null)
            return turno.Resposta;

        // Se a entrega chegou duas vezes ao mesmo tempo, devolva a resposta que foi salva.
        if (chaveMensagem is null)
            return null;
        var atualizada = await db.ConversasNexo.AsNoTracking().SingleOrDefaultAsync(x => x.UsuarioId == usuarioId, ct);
        var processada = BuscarMensagem(LerHistorico(atualizada), chaveMensagem);
        return processada is not null && Corresponde(processada) ? processada.Resposta : null;

        bool Corresponde(TurnoNexo salvo) => hashAudio is not null
            ? salvo.HashAudioWhatsApp == hashAudio
            : salvo.HashAudioWhatsApp is null && salvo.Pergunta == entrada.Texto;
    }

    private async Task<TurnoNexo> GerarTurnoAsync(
        Guid usuarioId, EntradaChie entrada, TurnoNexo[] historico, int limiteTexto, CancellationToken ct)
    {
        using var permissao = limiteMensagens.AttemptAcquire(usuarioId);
        if (!permissao.IsAcquired)
            throw new ChieLimiteDeMensagensException();
        var pergunta = entrada.Texto ?? await transcritor.TranscreverAsync(entrada.Audio!, limiteTexto, ct);
        return await assistente.ResponderAsync(usuarioId, pergunta, historico, ct, isVoiceMode: entrada.Audio is not null);
    }

    private async Task<Guid?> SalvarAsync(
        Guid usuarioId, ConversaNexo? conversa, TurnoNexo[] turnos, CancellationToken ct)
    {
        if (conversa is null)
        {
            conversa = new() { UsuarioId = usuarioId };
            db.ConversasNexo.Add(conversa);
        }
        conversa.Revisao = Guid.NewGuid();
        conversa.Historico = JsonSerializer.Serialize(turnos, Json);

        try
        {
            await db.SaveChangesAsync(ct);
            return conversa.Revisao;
        }
        catch (DbUpdateConcurrencyException)
        {
            return null;
        }
        catch (DbUpdateException erro) when (erro.InnerException is MySqlException { Number: 1062 })
        {
            // Outra requisição já criou a conversa deste usuário.
            return null;
        }
    }

    private static TurnoNexo? BuscarMensagem(TurnoNexo[] historico, string? chaveMensagem) =>
        chaveMensagem is null ? null : historico.FirstOrDefault(turno => turno.ChaveMensagemWhatsApp == chaveMensagem);

    private static TurnoNexo[] AcrescentarTurno(TurnoNexo[] historico, TurnoNexo turno) =>
        [.. historico.TakeLast(LimiteTurnos - 1), turno];

    private static TurnoNexo[] LerHistorico(ConversaNexo? conversa) =>
        conversa is null ? [] : JsonSerializer.Deserialize<TurnoNexo[]>(conversa.Historico, Json) ?? [];

    private static ConversaNexoResponse ParaResposta(Guid revisao, IReadOnlyList<TurnoNexo> turnos) =>
        new(revisao, turnos.SelectMany(turno => new MensagemNexo[]
        {
            new("usuario", turno.Pergunta, []), turno.Resposta
        }).ToList());
}

internal sealed class ChieLimiteDeMensagensException : Exception
{
    public ChieLimiteDeMensagensException() : base("Muitas perguntas em pouco tempo. Aguarde um minuto e tente novamente.") { }
}
