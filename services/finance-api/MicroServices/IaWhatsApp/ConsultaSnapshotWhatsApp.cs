using Financas.Contracts;
using Financas.Data;
using Financas.Models;
using Financas.Services;
using Microsoft.EntityFrameworkCore;

namespace Financas.MicroServices.IaWhatsApp;

public sealed class ConsultaSnapshotWhatsApp(
    FinancasDbContext db, ConsultasPlanejamento planejamento, TimeProvider clock)
{
    private const int LimiteTransacoes = 10;
    private static readonly TimeZoneInfo Fuso = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public async Task<WhatsAppFinancialSnapshot> ObterAsync(string telefone, Guid usuarioId, CancellationToken ct)
    {
        var agora = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Fuso);
        var mes = new DateOnly(agora.Year, agora.Month, 1);
        var inicioMes = mes.ToDateTime(TimeOnly.MinValue);
        var fim = agora.Date.AddDays(1);
        var transacoes = db.Transacoes.AsNoTracking()
            .Where(t => t.UsuarioId == usuarioId && t.Data < fim);

        var saldo = await transacoes.SumAsync(t => t.Tipo == TipoTransacao.Receita ? t.Valor : -t.Valor, ct);
        var totaisDoMes = await transacoes.Where(t => t.Data >= inicioMes)
            .GroupBy(t => new { t.Tipo, Categoria = t.Categoria ?? "Sem categoria" })
            .Select(grupo => new { grupo.Key.Tipo, grupo.Key.Categoria, Valor = grupo.Sum(t => t.Valor) })
            .ToListAsync(ct);
        var receitas = totaisDoMes.Where(t => t.Tipo == TipoTransacao.Receita).Sum(t => t.Valor);
        var despesas = totaisDoMes.Where(t => t.Tipo == TipoTransacao.Despesa)
            .ToDictionary(t => t.Categoria, t => t.Valor);

        var recentes = await transacoes.OrderByDescending(t => t.Data)
            .ThenByDescending(t => t.CriadoEm).ThenBy(t => t.Id)
            .Take(LimiteTransacoes)
            .Select(t => new SnapshotTransaction(
                DateOnly.FromDateTime(t.Data), t.Descricao, t.Categoria ?? "Sem categoria",
                t.Tipo == TipoTransacao.Despesa ? -t.Valor : t.Valor))
            .ToListAsync(ct);

        var orcamentos = await planejamento.OrcamentosAsync(usuarioId, inicioMes, fim, ct);
        var metas = await planejamento.MetasAsync(usuarioId, ct);

        return new WhatsAppFinancialSnapshot(
            telefone,
            "BRL",
            agora,
            [new SnapshotAccount("Saldo dos lançamentos", "saldo", saldo)],
            new SnapshotMonth(mes, receitas, despesas.Values.Sum(), despesas),
            orcamentos.Select(item => new SnapshotBudget(item.Categoria, item.LimiteMensal, item.GastoNoMes)).ToArray(),
            metas.Select(item => new SnapshotGoal(
                item.Nome, item.ValorAlvo, item.ValorGuardado,
                item.Prazo is { } prazo ? DateOnly.FromDateTime(prazo) : null)).ToArray(),
            recentes);
    }
}
