using Financas.Contracts;
using Financas.Data;
using Financas.Models;
using Microsoft.EntityFrameworkCore;

namespace Financas.Services;

public class ConsultasPlanejamento(FinancasDbContext db)
{
    public async Task<IReadOnlyList<OrcamentoResponse>> OrcamentosAsync(
        Guid usuarioId, DateTime inicio, DateTime fim, CancellationToken ct)
    {
        var gastos = await db.Transacoes.AsNoTracking()
            .Where(t => t.UsuarioId == usuarioId && t.Tipo == TipoTransacao.Despesa && t.Data >= inicio && t.Data < fim)
            .GroupBy(t => t.Categoria ?? "Sem categoria")
            .Select(grupo => new { Categoria = grupo.Key, Total = grupo.Sum(t => t.Valor) })
            .ToDictionaryAsync(x => x.Categoria, x => x.Total, ct);
        var itens = await db.Orcamentos.AsNoTracking().Where(x => x.UsuarioId == usuarioId)
            .OrderBy(x => x.Categoria).ToListAsync(ct);

        return itens.Select(item =>
        {
            var gasto = gastos.GetValueOrDefault(item.Categoria);
            var percentual = item.LimiteMensal == 0 ? 0 : Math.Round(gasto / item.LimiteMensal * 100, 1);
            return new OrcamentoResponse(item.Id, item.Categoria, item.LimiteMensal, gasto, percentual);
        }).ToList();
    }

    public async Task<IReadOnlyList<RecorrenciaResponse>> RecorrenciasAsync(Guid usuarioId, CancellationToken ct) =>
        await db.DespesasRecorrentes.AsNoTracking().Where(x => x.UsuarioId == usuarioId)
            .OrderBy(x => x.ProximoVencimento)
            .Select(x => new RecorrenciaResponse(x.Id, x.Descricao, x.Valor, x.Categoria, x.ProximoVencimento))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<MetaResponse>> MetasAsync(Guid usuarioId, CancellationToken ct) =>
        await db.MetasEconomia.AsNoTracking().Where(x => x.UsuarioId == usuarioId)
            .OrderBy(x => x.Prazo)
            .Select(x => new MetaResponse(x.Id, x.Nome, x.ValorAlvo, x.ValorGuardado, x.Prazo))
            .ToListAsync(ct);
}
