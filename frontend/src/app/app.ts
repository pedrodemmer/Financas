import { HttpErrorResponse } from '@angular/common/http';
import { afterNextRender, Component, computed, ElementRef, inject, Injector, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AuthService } from './core/auth.service';
import { MetaEconomia, Orcamento, Recorrencia, Relatorio, StatusServico, TipoTransacao, Transacao, TransacaoInput } from './core/api.models';
import { TransacoesService } from './core/transacoes.service';
import { ServicosService } from './core/servicos.service';
import { PlanejamentoService } from './core/planejamento.service';
import { formatarMoeda } from './core/formatacao';
import { Chie } from './chie/chie';
import { AtalhoPlanejamento, Overview } from './overview/overview';
import { Icon } from './shared/icon';

type Filtro = 'Todas' | 'Receitas' | 'Despesas';
type FormTransacao = { descricao: string; valor: number | null; tipo: TipoTransacao; categoria: string; data: string };
type Pagina = 'inicio' | 'transacoes' | 'planejamento' | 'relatorios' | 'chie';

const TITULOS_PAGINAS: Record<Pagina, string> = {
  inicio: 'Visão geral',
  transacoes: 'Transações',
  planejamento: 'Planejamento',
  relatorios: 'Relatórios',
  chie: 'Chie',
};

function mesIso(data: Date): string {
  const ano = String(data.getFullYear()).padStart(4, '0');
  const mes = String(data.getMonth() + 1).padStart(2, '0');
  return `${ano}-${mes}`;
}

const NOVA_TRANSACAO: FormTransacao = {
  descricao: '', valor: null, tipo: 'Despesa', categoria: '', data: new Date().toISOString().slice(0, 10),
};

@Component({
  selector: 'app-root',
  imports: [FormsModule, Icon, Overview, Chie],
  templateUrl: './app.html',
  styleUrl: './app.scss',
})
export class App {
  protected readonly Math = Math;
  protected readonly isStatusPage = window.location.pathname.replace(/\/+$/, '') === '/status';
  protected readonly hoje = new Intl.DateTimeFormat('pt-BR', { weekday: 'long', day: '2-digit', month: 'long', year: 'numeric' }).format(new Date());
  protected readonly auth = inject(AuthService);
  protected readonly titulosPaginas = TITULOS_PAGINAS;
  protected readonly formatarMoeda = formatarMoeda;
  private readonly injector = inject(Injector);
  private readonly campoBusca = viewChild<ElementRef<HTMLInputElement>>('campoBusca');
  private readonly campoDescricao = viewChild<ElementRef<HTMLInputElement>>('campoDescricao');
  private readonly transacoesApi = inject(TransacoesService);
  private readonly servicosApi = inject(ServicosService);
  private readonly planejamentoApi = inject(PlanejamentoService);

  protected readonly modoAcesso = signal<'entrar' | 'criar'>('entrar');
  protected readonly pagina = signal<Pagina>('inicio');
  protected readonly filtro = signal<Filtro>('Todas');
  protected readonly transacoes = signal<Transacao[]>([]);
  protected readonly statusServicos = signal<StatusServico[]>([]);
  protected readonly consultandoServicos = signal(false);
  protected readonly atualizadoEm = signal<string | null>(null);
  protected readonly mesSelecionado = signal(mesIso(new Date()));
  protected readonly orcamentos = signal<Orcamento[]>([]);
  protected readonly recorrencias = signal<Recorrencia[]>([]);
  protected readonly metas = signal<MetaEconomia[]>([]);
  protected readonly relatorio = signal<Relatorio | null>(null);
  protected readonly categoriaOrcamento = signal('');
  protected readonly limiteOrcamento = signal<number | null>(null);
  protected readonly formularioRecorrencia = { descricao: '', valor: null as number | null, categoria: '', proximoVencimento: new Date().toISOString().slice(0, 10) };
  protected readonly formularioMeta = { nome: '', valorAlvo: null as number | null, prazo: '' };
  protected readonly deposito = signal<number | null>(null);
  protected readonly metaDoDeposito = signal('');

  protected readonly abaPlanejamento = signal<'todos' | AtalhoPlanejamento>('todos');
  protected readonly formOrcamentoAberto = signal(false);
  protected readonly formRecorrenciaAberto = signal(false);
  protected readonly formMetaAberto = signal(false);
  protected readonly metaSelecionadaParaDeposito = signal<MetaEconomia | null>(null);
  protected readonly valorDepositoRapido = signal<number | null>(null);
  protected readonly sugestoesCategorias = ['Alimentação', 'Moradia', 'Transporte', 'Lazer', 'Saúde', 'Educação', 'Assinaturas', 'Outros'];
  protected readonly carregando = signal(false);
  protected readonly enviando = signal(false);
  protected readonly modalAberto = signal(false);
  protected readonly editandoId = signal<string | null>(null);
  protected readonly mensagemErro = signal('');
  protected readonly mensagemSucesso = signal('');
  protected readonly email = signal('');
  protected readonly senha = signal('');
  protected readonly nome = signal('');
  protected readonly busca = signal('');
  protected readonly servicosMonitorados = ['Autenticação', 'IA + WhatsApp', 'Open Finance'];
  protected readonly statusPorNome = computed(() => Object.fromEntries(this.statusServicos().map((item) => [item.nome, item])));
  protected formulario: FormTransacao = { ...NOVA_TRANSACAO };

  constructor() {
    if (this.isStatusPage) {
      this.carregarStatusServicos();
    } else if (this.auth.session()) {
      this.auth.loadProfile().subscribe({ error: () => undefined });
      this.carregarTransacoes();
      this.carregarPlanejamento();
    }
  }

  protected readonly receitas = computed(() => this.transacoes()
    .filter((item) => item.tipo === 'Receita')
    .reduce((total, item) => total + item.valor, 0));
  protected readonly despesas = computed(() => this.transacoes()
    .filter((item) => item.tipo === 'Despesa')
    .reduce((total, item) => total + item.valor, 0));
  protected readonly saldo = computed(() => this.receitas() - this.despesas());
  protected readonly visiveis = computed(() => {
    const filtro = this.filtro();
    const busca = this.busca().trim().toLocaleLowerCase('pt-BR');
    return this.transacoes().filter((item) => {
      const correspondeTipo = filtro === 'Todas' || (filtro === 'Receitas' ? item.tipo === 'Receita' : item.tipo === 'Despesa');
      const correspondeBusca = !busca || `${item.descricao} ${item.categoria ?? ''}`.toLocaleLowerCase('pt-BR').includes(busca);
      return correspondeTipo && correspondeBusca;
    });
  });

  protected readonly totalOrcado = computed(() => this.orcamentos().reduce((acc, o) => acc + o.limiteMensal, 0));
  protected readonly totalGastoOrcado = computed(() => this.orcamentos().reduce((acc, o) => acc + o.gastoNoMes, 0));
  protected readonly saldoGeralOrcamento = computed(() => this.totalOrcado() - this.totalGastoOrcado());
  protected readonly percentualGeralOrcamento = computed(() => {
    const t = this.totalOrcado();
    return t > 0 ? Math.round((this.totalGastoOrcado() / t) * 100) : 0;
  });
  protected readonly orcamentosAlertaCount = computed(() => this.orcamentos().filter(o => o.percentualUsado >= 80).length);

  protected readonly totalRecorrenteMensal = computed(() => this.recorrencias().reduce((acc, r) => acc + r.valor, 0));
  protected readonly recorrenciasOrdenadas = computed(() => {
    return [...this.recorrencias()].sort((a, b) => a.proximoVencimento.localeCompare(b.proximoVencimento));
  });
  protected readonly recorrenciasProximasCount = computed(() => {
    const hoje = new Date();
    hoje.setHours(0, 0, 0, 0);
    const em7dias = new Date(hoje.getTime() + 7 * 86400000);
    return this.recorrencias().filter(r => {
      const d = new Date(`${r.proximoVencimento.slice(0, 10)}T00:00:00`);
      return d <= em7dias;
    }).length;
  });

  protected readonly totalMetasAlvo = computed(() => this.metas().reduce((acc, m) => acc + m.valorAlvo, 0));
  protected readonly totalMetasGuardado = computed(() => this.metas().reduce((acc, m) => acc + m.valorGuardado, 0));
  protected readonly percentualGeralMetas = computed(() => {
    const a = this.totalMetasAlvo();
    return a > 0 ? Math.min(100, Math.round((this.totalMetasGuardado() / a) * 100)) : 0;
  });
  protected readonly metasConcluidasCount = computed(() => this.metas().filter(m => m.valorGuardado >= m.valorAlvo).length);
  protected readonly totaisVisaoGeral = computed(() => ({
    saldo: this.saldo(),
    receitas: this.receitas(),
    despesas: this.despesas(),
    limiteOrcamentos: this.totalOrcado(),
    gastoOrcamentos: this.totalGastoOrcado(),
    percentualOrcamentos: this.percentualGeralOrcamento(),
    alvoMetas: this.totalMetasAlvo(),
    guardadoMetas: this.totalMetasGuardado(),
    percentualMetas: this.percentualGeralMetas(),
    mensalRecorrencias: this.totalRecorrenteMensal(),
  }));

  protected entrar(): void {
    this.limparMensagens();
    this.enviando.set(true);
    this.auth.login(this.email().trim(), this.senha()).subscribe({
      next: () => {
        this.enviando.set(false);
        this.senha.set('');
        this.auth.loadProfile().subscribe({ error: () => undefined });
        this.carregarTransacoes();
        this.carregarPlanejamento();
      },
      error: (erro: unknown) => {
        this.enviando.set(false);
        this.mensagemErro.set(this.mensagemDoErro(erro, 'Não foi possível entrar. Confira seu e-mail e senha.'));
      },
    });
  }

  protected cadastrar(): void {
    this.limparMensagens();
    this.enviando.set(true);
    this.auth.register(this.nome().trim(), this.email().trim(), this.senha()).subscribe({
      next: () => {
        this.enviando.set(false);
        this.modoAcesso.set('entrar');
        this.senha.set('');
        this.mensagemSucesso.set('Conta criada. Entre com seu e-mail e senha.');
      },
      error: (erro: unknown) => {
        this.enviando.set(false);
        this.mensagemErro.set(this.mensagemDoErro(erro, 'Não foi possível criar sua conta.'));
      },
    });
  }

  protected sair(): void {
    this.auth.logout().subscribe({
      next: () => this.limparSessao(),
      error: () => {
        this.auth.clearSession();
        this.limparSessao();
      },
    });
  }

  protected abrirNovaTransacao(): void {
    this.editandoId.set(null);
    this.formulario = { ...NOVA_TRANSACAO, data: new Date().toISOString().slice(0, 10) };
    this.exibirModalTransacao();
  }

  protected editar(item: Transacao): void {
    this.editandoId.set(item.id);
    this.formulario = {
      descricao: item.descricao,
      valor: item.valor,
      tipo: item.tipo,
      categoria: item.categoria ?? '',
      data: item.data.slice(0, 10),
    };
    this.exibirModalTransacao();
  }

  protected salvarTransacao(): void {
    if (this.enviando() || !this.formulario.descricao.trim() || !this.formulario.valor || this.formulario.valor <= 0 || !this.formulario.data) {
      this.mensagemErro.set('Preencha a descrição, um valor maior que zero e a data.');
      return;
    }

    const valor = this.formulario;
    const dados: TransacaoInput = {
      descricao: valor.descricao.trim(),
      valor: Number(valor.valor),
      tipo: valor.tipo,
      categoria: valor.categoria.trim() || null,
      data: `${valor.data}T12:00:00`,
    };
    const id = this.editandoId();
    this.enviando.set(true);
    const request = id ? this.transacoesApi.atualizar(id, dados) : this.transacoesApi.criar(dados);
    request.subscribe({
      next: () => {
        this.enviando.set(false);
        this.modalAberto.set(false);
        this.mensagemSucesso.set(id ? 'Transação atualizada.' : 'Transação adicionada.');
        this.carregarTransacoes();
        this.carregarPlanejamento();
      },
      error: (erro: unknown) => {
        this.enviando.set(false);
        this.mensagemErro.set(this.mensagemDoErro(erro, 'Não foi possível salvar a transação.'));
      },
    });
  }

  protected excluir(item: Transacao): void {
    if (!window.confirm(`Excluir a transação “${item.descricao}”?`)) return;
    this.transacoesApi.remover(item.id).subscribe({
      next: () => {
        this.mensagemSucesso.set('Transação excluída.');
        this.carregarTransacoes();
        this.carregarPlanejamento();
      },
      error: (erro: unknown) => this.mensagemErro.set(this.mensagemDoErro(erro, 'Não foi possível excluir a transação.')),
    });
  }

  protected trocarModo(): void {
    this.modoAcesso.update((modo) => modo === 'entrar' ? 'criar' : 'entrar');
    this.limparMensagens();
  }

  protected formatarData(valor: string): string {
    return new Intl.DateTimeFormat('pt-BR', { day: '2-digit', month: 'short', year: 'numeric' })
      .format(new Date(`${valor.slice(0, 10)}T12:00:00`));
  }

  protected fecharModal(): void {
    if (!this.enviando()) this.modalAberto.set(false);
  }

  private exibirModalTransacao(): void {
    this.modalAberto.set(true);
    this.limparMensagens();
    afterNextRender(() => this.campoDescricao()?.nativeElement.focus(), { injector: this.injector });
  }

  protected atualizarStatusServicos(): void {
    this.carregarStatusServicos();
  }

  protected selecionarPagina(pagina: Pagina, aba: 'todos' | AtalhoPlanejamento = 'todos'): void {
    if (pagina !== this.pagina() || (pagina === 'planejamento' && aba !== this.abaPlanejamento())) {
      window.scrollTo({ top: 0, behavior: 'instant' });
    }
    this.pagina.set(pagina);
    if (pagina === 'planejamento') this.abaPlanejamento.set(aba);
    if (pagina === 'planejamento' || pagina === 'relatorios') this.carregarPlanejamento();
  }

  protected buscarTransacoes(): void {
    this.selecionarPagina('transacoes');
    afterNextRender(() => this.campoBusca()?.nativeElement.focus(), { injector: this.injector });
  }

  protected mudarMes(mes: string): void {
    if (!/^\d{4}-(0[1-9]|1[0-2])$/.test(mes) || mes.startsWith('0000')) return;
    if (mes !== this.mesSelecionado()) {
      this.mesSelecionado.set(mes);
      this.orcamentos.set([]);
      this.relatorio.set(null);
    }
    this.carregarPlanejamento();
  }

  protected toggleFormOrcamento(): void { this.formOrcamentoAberto.update(v => !v); }
  protected toggleFormRecorrencia(): void { this.formRecorrenciaAberto.update(v => !v); }
  protected toggleFormMeta(): void { this.formMetaAberto.update(v => !v); }
  protected selecionarSugestaoCategoria(cat: string): void { this.categoriaOrcamento.set(cat); }

  protected statusVencimento(dataIso: string): { texto: string; classe: string } {
    const hoje = new Date();
    hoje.setHours(0, 0, 0, 0);
    const venc = new Date(`${dataIso.slice(0, 10)}T00:00:00`);
    const diffTime = venc.getTime() - hoje.getTime();
    const diffDays = Math.round(diffTime / (1000 * 60 * 60 * 24));

    if (diffDays < 0) {
      return { texto: `Atrasada (${Math.abs(diffDays)}d)`, classe: 'due-overdue' };
    }
    if (diffDays === 0) {
      return { texto: 'Vence hoje!', classe: 'due-today' };
    }
    if (diffDays <= 7) {
      return { texto: `Em ${diffDays} ${diffDays === 1 ? 'dia' : 'dias'}`, classe: 'due-soon' };
    }
    return { texto: `Em ${diffDays} dias`, classe: 'due-future' };
  }

  protected sugestaoMensalMeta(meta: MetaEconomia): string | null {
    if (!meta.prazo || meta.valorGuardado >= meta.valorAlvo) return null;
    const faltam = meta.valorAlvo - meta.valorGuardado;
    const hoje = new Date();
    const prazo = new Date(`${meta.prazo.slice(0, 10)}T00:00:00`);
    const diffMeses = Math.max(1, (prazo.getFullYear() - hoje.getFullYear()) * 12 + (prazo.getMonth() - hoje.getMonth()));
    const mensal = faltam / diffMeses;
    return `Guardar ~${this.formatarMoeda(mensal)}/mês (${diffMeses}m restantes)`;
  }

  protected abrirModalDeposito(meta: MetaEconomia): void {
    this.metaSelecionadaParaDeposito.set(meta);
    this.valorDepositoRapido.set(null);
  }

  protected fecharModalDeposito(): void {
    this.metaSelecionadaParaDeposito.set(null);
    this.valorDepositoRapido.set(null);
  }

  protected adicionarValorAoDeposito(valor: number): void {
    this.valorDepositoRapido.update(curr => (curr ?? 0) + valor);
  }

  protected confirmarDepositoModal(): void {
    const meta = this.metaSelecionadaParaDeposito();
    const valor = this.valorDepositoRapido();
    if (!meta || !valor || valor <= 0) {
      this.mensagemErro.set('Informe um valor de depósito maior que zero.');
      return;
    }
    this.planejamentoApi.depositar(meta.id, valor).subscribe({
      next: () => {
        this.fecharModalDeposito();
        this.mensagemSucesso.set(`Depósito de ${this.formatarMoeda(valor)} adicionado à meta "${meta.nome}"!`);
        this.carregarPlanejamento();
      },
      error: (e: unknown) => this.mensagemErro.set(this.mensagemDoErro(e, 'Não foi possível adicionar o depósito.'))
    });
  }

  protected criarOrcamento(): void {
    const categoria = this.categoriaOrcamento().trim();
    const limite = this.limiteOrcamento();
    if (!categoria || !limite || limite <= 0) {
      this.mensagemErro.set('Informe uma categoria e um limite maior que zero.');
      return;
    }
    this.planejamentoApi.criarOrcamento(categoria, limite).subscribe({
      next: () => {
        this.categoriaOrcamento.set('');
        this.limiteOrcamento.set(null);
        this.formOrcamentoAberto.set(false);
        this.mensagemSucesso.set('Orçamento cadastrado com sucesso.');
        this.carregarPlanejamento();
      },
      error: (e: unknown) => this.mensagemErro.set(this.mensagemDoErro(e, 'Não foi possível criar o orçamento.'))
    });
  }

  protected excluirOrcamento(item: Orcamento): void {
    this.planejamentoApi.removerOrcamento(item.id).subscribe({
      next: () => {
        this.mensagemSucesso.set(`Orçamento de "${item.categoria}" excluído.`);
        this.carregarPlanejamento();
      },
      error: (e: unknown) => this.mensagemErro.set(this.mensagemDoErro(e, 'Não foi possível excluir o orçamento.'))
    });
  }

  protected criarRecorrencia(): void {
    const f = this.formularioRecorrencia;
    if (!f.descricao.trim() || !f.categoria.trim() || !f.valor || f.valor <= 0 || !f.proximoVencimento) {
      this.mensagemErro.set('Preencha todos os campos da conta recorrente.');
      return;
    }
    this.planejamentoApi.criarRecorrencia({
      descricao: f.descricao.trim(),
      categoria: f.categoria.trim(),
      valor: f.valor,
      proximoVencimento: `${f.proximoVencimento}T12:00:00`
    }).subscribe({
      next: () => {
        f.descricao = '';
        f.categoria = '';
        f.valor = null;
        this.formRecorrenciaAberto.set(false);
        this.mensagemSucesso.set('Conta recorrente cadastrada com sucesso.');
        this.carregarPlanejamento();
      },
      error: (e: unknown) => this.mensagemErro.set(this.mensagemDoErro(e, 'Não foi possível cadastrar a conta.'))
    });
  }

  protected pagarRecorrencia(item: Recorrencia): void {
    this.planejamentoApi.pagarRecorrencia(item.id).subscribe({
      next: () => {
        this.mensagemSucesso.set(`Pagamento de "${item.descricao}" registrado e vencimento prorrogado.`);
        this.carregarPlanejamento();
        this.carregarTransacoes();
      },
      error: (e: unknown) => this.mensagemErro.set(this.mensagemDoErro(e, 'Não foi possível registrar o pagamento.'))
    });
  }

  protected excluirRecorrencia(item: Recorrencia): void {
    this.planejamentoApi.removerRecorrencia(item.id).subscribe({
      next: () => {
        this.mensagemSucesso.set(`Conta "${item.descricao}" excluída.`);
        this.carregarPlanejamento();
      },
      error: (e: unknown) => this.mensagemErro.set(this.mensagemDoErro(e, 'Não foi possível excluir a conta.'))
    });
  }

  protected criarMeta(): void {
    const f = this.formularioMeta;
    if (!f.nome.trim() || !f.valorAlvo || f.valorAlvo <= 0) {
      this.mensagemErro.set('Informe o nome e o valor-alvo da meta.');
      return;
    }
    this.planejamentoApi.criarMeta({
      nome: f.nome.trim(),
      valorAlvo: f.valorAlvo,
      prazo: f.prazo ? `${f.prazo}T12:00:00` : null
    }).subscribe({
      next: () => {
        f.nome = '';
        f.valorAlvo = null;
        f.prazo = '';
        this.formMetaAberto.set(false);
        this.mensagemSucesso.set('Meta de economia criada com sucesso.');
        this.carregarPlanejamento();
      },
      error: (e: unknown) => this.mensagemErro.set(this.mensagemDoErro(e, 'Não foi possível criar a meta.'))
    });
  }

  protected iniciarDeposito(meta: MetaEconomia): void {
    this.abrirModalDeposito(meta);
  }

  protected cancelarDeposito(): void {
    this.fecharModalDeposito();
  }

  protected salvarDeposito(): void {
    this.confirmarDepositoModal();
  }

  protected excluirMeta(meta: MetaEconomia): void {
    this.planejamentoApi.removerMeta(meta.id).subscribe({
      next: () => {
        this.mensagemSucesso.set(`Meta "${meta.nome}" excluída.`);
        this.carregarPlanejamento();
      },
      error: (e: unknown) => this.mensagemErro.set(this.mensagemDoErro(e, 'Não foi possível excluir a meta.'))
    });
  }

  protected exportarCsv(): void {
    const r = this.relatorio(); if (!r) return;
    const linhas = [['Categoria', 'Receitas', 'Despesas'], ...r.categorias.map(x => [x.categoria, x.receitas.toFixed(2), x.despesas.toFixed(2)])];
    const csv = '\uFEFF' + linhas.map(l => l.map(v => `"${String(v).replaceAll('"', '""')}"`).join(';')).join('\r\n');
    const link = document.createElement('a'); link.href = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' })); link.download = `relatorio-financeiro-${r.mes}.csv`; link.click(); URL.revokeObjectURL(link.href);
  }
  protected imprimirRelatorio(): void { window.print(); }

  protected readonly coresCategorias = [
    '#1f7a55', '#d66249', '#2c6e91', '#df9630', '#7b4f9d',
    '#199b78', '#b84365', '#488c5a', '#64748b', '#af5c2f', '#2b7f9c'
  ];

  protected readonly categoriaHover = signal<string | null>(null);

  protected readonly categoriasAnalise = computed(() => {
    const r = this.relatorio();
    if (!r || !r.categorias.length) return [];
    const totalDesp = r.despesas > 0 ? r.despesas : 1;
    const circ = 439.82; // 2 * PI * 70
    let offsetAcumulado = 0;

    return r.categorias.map((cat, idx) => {
      const cor = this.coresCategorias[idx % this.coresCategorias.length];
      const percDespesa = r.despesas > 0 ? (cat.despesas / r.despesas) * 100 : 0;
      const compArco = Math.max(0.5, (cat.despesas / totalDesp) * circ);
      const dasharray = `${compArco.toFixed(2)} ${(circ - compArco).toFixed(2)}`;
      const dashoffset = (-offsetAcumulado).toFixed(2);
      if (cat.despesas > 0) {
        offsetAcumulado += compArco;
      }
      return {
        ...cat,
        cor,
        percDespesa,
        dasharray,
        dashoffset,
        saldo: cat.receitas - cat.despesas
      };
    });
  });

  protected readonly categoriaHoverItem = computed(() => {
    const sel = this.categoriaHover();
    if (!sel) return null;
    return this.categoriasAnalise().find(c => c.categoria === sel) ?? null;
  });

  protected readonly taxaPoupanca = computed(() => {
    const r = this.relatorio();
    if (!r || r.receitas <= 0) return 0;
    return Math.round((r.saldo / r.receitas) * 100);
  });

  protected readonly maiorDespesa = computed(() => {
    const r = this.relatorio();
    if (!r || !r.categorias.length) return null;
    const apenasDesp = [...r.categorias].filter(c => c.despesas > 0).sort((a, b) => b.despesas - a.despesas);
    if (!apenasDesp.length) return null;
    const top = apenasDesp[0];
    const perc = r.despesas > 0 ? (top.despesas / r.despesas) * 100 : 0;
    return { ...top, percentual: perc };
  });

  protected readonly categoriasComDespesaCount = computed(() => {
    return this.categoriasAnalise().filter(c => c.despesas > 0).length;
  });

  protected readonly historicoAnalise = computed(() => {
    const r = this.relatorio();
    if (!r || !r.historico.length) return { itens: [], maxValor: 1, pontosLinha: '', mediaDespesas: 0, mediaReceitas: 0 };
    const maxVal = Math.max(...r.historico.flatMap(h => [h.receitas, h.despesas, Math.max(0, h.receitas - h.despesas)]), 100) * 1.18;
    const mediaDespesas = r.historico.reduce((acc, h) => acc + h.despesas, 0) / r.historico.length;
    const mediaReceitas = r.historico.reduce((acc, h) => acc + h.receitas, 0) / r.historico.length;

    const totalWidth = 500;
    const chartHeight = 125;
    const baseY = 150;
    const step = totalWidth / r.historico.length;

    const pontos: string[] = [];

    const itens = r.historico.map((h, i) => {
      const cx = Math.round(i * step + step / 2);
      const saldo = h.receitas - h.despesas;
      const altRec = Math.max(4, Math.round((h.receitas / maxVal) * chartHeight));
      const altDesp = Math.max(4, Math.round((h.despesas / maxVal) * chartHeight));
      const ySaldo = Math.round(baseY - (Math.max(0, saldo) / maxVal) * chartHeight);
      pontos.push(`${cx},${ySaldo}`);

      return {
        ...h,
        saldo,
        cx,
        yRec: baseY - altRec,
        altRec,
        yDesp: baseY - altDesp,
        altDesp,
        ySaldo,
        isAtual: h.mes === this.mesSelecionado()
      };
    });

    return {
      itens,
      maxValor: maxVal,
      pontosLinha: pontos.join(' '),
      mediaDespesas,
      mediaReceitas
    };
  });

  protected mesAnterior(): void {
    this.navegarMes(-1);
  }

  protected proximoMes(): void {
    this.navegarMes(1);
  }

  protected irParaMesAtual(): void {
    this.mudarMes(mesIso(new Date()));
  }

  private navegarMes(direcao: number): void {
    const data = new Date(`${this.mesSelecionado()}-01T12:00:00`);
    data.setMonth(data.getMonth() + direcao);
    this.mudarMes(mesIso(data));
  }

  protected mesFormatadoLongo(mes: string): string {
    const [ano, numero] = mes.split('-').map(Number);
    const texto = new Intl.DateTimeFormat('pt-BR', { month: 'long', year: 'numeric' }).format(new Date(ano, numero - 1, 1));
    return texto.charAt(0).toUpperCase() + texto.slice(1);
  }

  protected percentualMeta(meta: MetaEconomia): number { return Math.min(100, Math.round(meta.valorGuardado / meta.valorAlvo * 100)); }
  protected mesLegivel(mes: string): string { const [ano, numero] = mes.split('-').map(Number); return new Intl.DateTimeFormat('pt-BR', { month: 'short' }).format(new Date(ano, numero - 1, 1)); }

  private carregarTransacoes(): void {
    this.carregando.set(true);
    this.transacoesApi.listar().subscribe({
      next: (dados) => {
        this.transacoes.set(dados);
        this.carregando.set(false);
      },
      error: (erro: unknown) => {
        this.carregando.set(false);
        if (!this.auth.accessToken) return;
        this.mensagemErro.set(this.mensagemDoErro(erro, 'Não foi possível carregar suas transações.'));
      },
    });
  }

  private carregarPlanejamento(): void {
    if (!this.auth.accessToken) return;
    const mes = this.mesSelecionado();
    this.planejamentoApi.orcamentos(mes).subscribe({
      next: x => { if (mes === this.mesSelecionado()) this.orcamentos.set(x); },
      error: () => undefined,
    });
    this.planejamentoApi.recorrencias().subscribe({ next: x => this.recorrencias.set(x), error: () => undefined });
    this.planejamentoApi.metas().subscribe({ next: x => this.metas.set(x), error: () => undefined });
    this.planejamentoApi.relatorio(mes).subscribe({
      next: x => { if (mes === this.mesSelecionado()) this.relatorio.set(x); },
      error: () => undefined,
    });
  }

  private carregarStatusServicos(): void {
    this.consultandoServicos.set(true);
    this.servicosApi.status().subscribe({
      next: (status) => {
        this.statusServicos.set(status);
        this.atualizadoEm.set(new Intl.DateTimeFormat('pt-BR', { hour: '2-digit', minute: '2-digit' }).format(new Date()));
        this.consultandoServicos.set(false);
      },
      error: () => {
        this.statusServicos.set([]);
        this.atualizadoEm.set(null);
        this.consultandoServicos.set(false);
      },
    });
  }

  private limparSessao(): void {
    this.transacoes.set([]);
    this.orcamentos.set([]);
    this.recorrencias.set([]);
    this.metas.set([]);
    this.relatorio.set(null);
    this.mensagemErro.set('');
    this.mensagemSucesso.set('');
  }

  private limparMensagens(): void {
    this.mensagemErro.set('');
    this.mensagemSucesso.set('');
  }

  private mensagemDoErro(erro: unknown, padrao: string): string {
    if (!(erro instanceof HttpErrorResponse)) return padrao;
    const corpo = erro.error as { message?: string; title?: string; errors?: Record<string, string[]> } | null;
    const validacoes = corpo?.errors ? Object.values(corpo.errors).flat().join(' ') : '';
    return validacoes || corpo?.message || corpo?.title || padrao;
  }
}
