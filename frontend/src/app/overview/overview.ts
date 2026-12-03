import { Component, computed, input, output } from '@angular/core';
import { Orcamento, Recorrencia, Relatorio, Transacao } from '../core/api.models';
import { formatarMoeda } from '../core/formatacao';
import { Icon } from '../shared/icon';

export type AtalhoPlanejamento = 'orcamentos' | 'recorrencias' | 'metas';

interface TotaisVisaoGeral {
  saldo: number;
  receitas: number;
  despesas: number;
  limiteOrcamentos: number;
  gastoOrcamentos: number;
  percentualOrcamentos: number;
  alvoMetas: number;
  guardadoMetas: number;
  percentualMetas: number;
  mensalRecorrencias: number;
}

const mesLongo = new Intl.DateTimeFormat('pt-BR', { month: 'long', year: 'numeric' });
const mesCurto = new Intl.DateTimeFormat('pt-BR', { month: 'short' });
const dataCurta = new Intl.DateTimeFormat('pt-BR', { day: 'numeric', month: 'short' });
const coresCategorias = ['#12ae8c', '#737ce4', '#f18e93', '#f0bb72'];

@Component({
  selector: 'app-overview',
  imports: [Icon],
  templateUrl: './overview.html',
  styleUrl: './overview.scss',
})
export class Overview {
  readonly transacoes = input.required<Transacao[]>();
  readonly orcamentos = input.required<Orcamento[]>();
  readonly recorrencias = input.required<Recorrencia[]>();
  readonly relatorio = input.required<Relatorio | null>();
  readonly totais = input.required<TotaisVisaoGeral>();
  readonly mes = input.required<string>();
  readonly carregando = input.required<boolean>();

  readonly abrirTransacoes = output<void>();
  readonly abrirRelatorios = output<void>();
  readonly abrirPlanejamento = output<AtalhoPlanejamento>();
  readonly novaTransacao = output<void>();

  protected readonly moeda = formatarMoeda;
  protected readonly diasSemana = ['Dom', 'Seg', 'Ter', 'Qua', 'Qui', 'Sex', 'Sáb'];
  protected readonly recentes = computed(() => this.transacoes().slice(0, 3));

  private readonly inicioMes = computed(() => new Date(`${this.mes()}-01T12:00:00`));
  private readonly diasMes = computed(() => {
    const fim = new Date(this.inicioMes());
    fim.setMonth(fim.getMonth() + 1, 0);
    return fim.getDate();
  });

  protected readonly mesLegivel = computed(() => mesLongo.format(this.inicioMes()));
  protected readonly calendario = computed(() => {
    const mes = this.mes();
    const inicio = this.inicioMes();
    const hoje = new Date();
    const mesmoMes = hoje.getFullYear() === inicio.getFullYear() && hoje.getMonth() === inicio.getMonth();
    const vencimentos = new Map<string, string[]>();

    for (const conta of this.recorrencias()) {
      const data = conta.proximoVencimento.slice(0, 10);
      const nomes = vencimentos.get(data) ?? [];
      nomes.push(conta.descricao);
      vencimentos.set(data, nomes);
    }

    return Array.from({ length: inicio.getDay() + this.diasMes() }, (_, indice) => {
      const numero = indice - inicio.getDay() + 1;
      const data = numero > 0 ? `${mes}-${String(numero).padStart(2, '0')}` : '';
      return {
        numero,
        data,
        hoje: mesmoMes && numero === hoje.getDate(),
        vencimentos: vencimentos.get(data)?.join(', '),
      };
    });
  });

  protected readonly fluxoMensal = computed(() => {
    const historico = this.relatorio()?.historico ?? [];
    if (!historico.some(({ receitas, despesas }) => receitas || despesas)) return null;

    const saldos = historico.map(({ receitas, despesas }) => receitas - despesas);
    const minimo = Math.min(0, ...saldos);
    const intervalo = Math.max(0, ...saldos) - minimo || 1;
    const pontos = historico.map(({ mes }, indice) => ({
      mes: mesCurto.format(new Date(`${mes}-01T12:00:00`)).replace('.', ''),
      saldo: saldos[indice],
      x: historico.length === 1 ? 150 : 12 + (indice * 276) / (historico.length - 1),
      y: 62 - ((saldos[indice] - minimo) / intervalo) * 49,
    }));
    const linha = pontos.map(({ x, y }) => `${x},${y}`).join(' ');
    const area = `${pontos[0].x},74 ${linha} ${pontos[pontos.length - 1].x},74`;

    return { pontos, linha, area };
  });

  protected readonly despesasPorDia = computed(() => {
    const mes = this.mes();
    const valores = Array<number>(this.diasMes()).fill(0);

    for (const item of this.transacoes()) {
      if (item.tipo === 'Despesa' && item.data.slice(0, 7) === mes) {
        const indice = Number(item.data.slice(8, 10)) - 1;
        valores[indice] += item.valor;
      }
    }

    const maximo = Math.max(...valores);
    return maximo > 0 ? valores.map((valor, indice) => ({
      dia: indice + 1,
      valor,
      altura: (valor / maximo) * 100,
    })) : [];
  });

  protected readonly gastosPorCategoria = computed(() => {
    const categorias = (this.relatorio()?.categorias ?? [])
      .filter(({ despesas }) => despesas > 0)
      .sort((a, b) => b.despesas - a.despesas);
    if (!categorias.length) return null;

    const total = categorias.reduce((soma, { despesas }) => soma + despesas, 0);
    const principais = categorias.slice(0, 4);
    if (categorias.length > 4) {
      const outras = categorias.slice(3).reduce((soma, { despesas }) => soma + despesas, 0);
      principais[3] = { categoria: 'Demais categorias', despesas: outras, receitas: 0 };
    }

    let inicio = 0;
    const partes: string[] = [];
    const itens = principais.map(({ categoria, despesas }, indice) => {
      const cor = coresCategorias[indice];
      const percentual = despesas / total * 100;
      partes.push(`${cor} ${inicio}% ${inicio + percentual}%`);
      inicio += percentual;
      return { categoria, despesas, cor, percentual: Math.round(percentual) };
    });

    return { itens, totalCategorias: categorias.length, grafico: `conic-gradient(${partes.join(', ')})` };
  });

  protected formatarVencimento(data: string): string {
    return dataCurta.format(new Date(`${data.slice(0, 10)}T12:00:00`));
  }
}
