import { HttpErrorResponse } from '@angular/common/http';
import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import type { Subscription } from 'rxjs';
import { Icon } from '../shared/icon';
import { ChieMarkdown } from './chie-markdown';
import { BlocoChie, ConversaChie, ChieService } from './chie.service';

const LIMITE_AUDIO_BYTES = 25_000_000;
const TIPOS_GRAVACAO = ['audio/webm;codecs=opus', 'audio/webm', 'audio/wav'] as const;

const ROTULOS: Record<BlocoChie['tipo'], string> = {
  dados: 'Dados registrados',
  estimativa: 'Estimativa',
  recomendacao: 'Recomendação',
};

@Component({
  selector: 'app-chie',
  imports: [FormsModule, Icon, ChieMarkdown],
  templateUrl: './chie.html',
  styleUrl: './chie.scss',
})
export class Chie {
  private readonly api = inject(ChieService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly historico = viewChild<ElementRef<HTMLElement>>('historico');
  private readonly campoPergunta = viewChild<ElementRef<HTMLTextAreaElement>>('campoPergunta');
  private readonly tipoGravacao = window.isSecureContext && typeof MediaRecorder !== 'undefined'
    ? TIPOS_GRAVACAO.find((tipo) => MediaRecorder.isTypeSupported(tipo))
    : undefined;
  private gravador: MediaRecorder | null = null;
  private pedidoAudio: Subscription | null = null;
  private audioAtual: { indice: number; elemento: HTMLAudioElement; url: string } | null = null;

  protected readonly rotulos = ROTULOS;
  protected readonly limiteTexto = 1200;
  protected readonly sugestoes = [
    'Qual é meu saldo?',
    'Quanto gastei este mês?',
    'Onde estou gastando mais?',
  ];
  protected readonly conversa = signal<ConversaChie | null>(null);
  protected readonly rascunho = signal('');
  protected readonly pendente = signal<string | null>(null);
  protected readonly erro = signal('');
  protected readonly carregando = signal(true);
  protected readonly reiniciando = signal(false);
  protected readonly gravando = signal(false);
  protected readonly ouvindo = signal<number | null>(null);
  protected readonly preparandoAudio = signal<number | null>(null);
  protected readonly solicitandoMicrofone = signal(false);
  protected readonly enviandoAudio = signal(false);
  protected readonly podeGravar = Boolean(this.tipoGravacao && navigator.mediaDevices?.getUserMedia);
  protected readonly podeOuvir = typeof Audio === 'function' && typeof URL.createObjectURL === 'function';
  protected readonly ocupado = computed(() => this.carregando() || this.pendente() !== null || this.reiniciando() ||
    this.solicitandoMicrofone() || this.enviandoAudio());

  constructor() {
    this.carregar();
    this.destroyRef.onDestroy(() => {
      this.cancelarGravacao();
      this.pararAudio();
    });
  }

  protected carregar(aviso = ''): void {
    this.pararAudio();
    this.carregando.set(true);
    this.erro.set(aviso);
    this.api.obter().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (conversa) => {
        this.conversa.set(conversa);
        this.carregando.set(false);
        this.rolarHistorico();
      },
      error: (erro: unknown) => {
        this.conversa.set(null);
        this.carregando.set(false);
        this.erro.set(this.mensagemDoErro(erro, 'Não foi possível carregar a conversa.'));
      },
    });
  }

  protected enviar(pergunta = this.rascunho()): void {
    const conversa = this.conversa();
    const texto = pergunta.trim();
    if (!conversa || !texto || texto.length > this.limiteTexto || this.ocupado() || this.gravando()) return;

    this.pararAudio();
    this.erro.set('');
    this.rascunho.set(texto);
    this.pendente.set(texto);
    this.rolarHistorico();
    this.api.enviar(texto, conversa.revisao).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (atualizada) => {
        this.conversa.set(atualizada);
        this.rascunho.set('');
        this.pendente.set(null);
        this.rolarHistorico();
      },
      error: (erro: unknown) => {
        this.pendente.set(null);
        this.tratarFalhaDaConversa(erro, 'Não foi possível enviar a pergunta. Tente novamente.');
      },
    });
  }

  protected aoPressionarTecla(event: KeyboardEvent): void {
    if (event.key !== 'Enter' || event.shiftKey || event.isComposing) return;
    event.preventDefault();
    this.enviar();
  }

  protected novaConversa(): void {
    const conversa = this.conversa();
    if (!conversa || this.ocupado() || this.gravando()) return;
    if (conversa.mensagens.length && !window.confirm(
      'Iniciar uma nova conversa? Isso apaga o histórico da Chie no app e reinicia o contexto no WhatsApp vinculado.',
    )) return;

    this.pararAudio();
    this.erro.set('');
    this.reiniciando.set(true);
    this.api.reiniciar(conversa.revisao).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (atualizada) => {
        this.conversa.set(atualizada);
        this.rascunho.set('');
        this.reiniciando.set(false);
        this.focarPergunta();
      },
      error: (erro: unknown) => {
        this.reiniciando.set(false);
        this.tratarFalhaDaConversa(erro, 'Não foi possível iniciar uma nova conversa.');
      },
    });
  }

  protected async alternarMicrofone(): Promise<void> {
    if (this.gravador) {
      if (this.gravador.state !== 'inactive') this.gravador.stop();
      return;
    }
    const tipo = this.tipoGravacao;
    if (!tipo || !this.podeGravar || !this.conversa() || this.ocupado()) return;

    this.pararAudio();
    this.erro.set('');
    this.solicitandoMicrofone.set(true);
    let fluxo: MediaStream | undefined;
    try {
      fluxo = await navigator.mediaDevices.getUserMedia({ audio: true });
      if (this.destroyRef.destroyed) {
        fluxo.getTracks().forEach((faixa) => faixa.stop());
        return;
      }
      const gravador = new MediaRecorder(fluxo, { mimeType: tipo });
      const partes: Blob[] = [];
      let bytes = 0;
      gravador.ondataavailable = ({ data }) => {
        bytes += data.size;
        if (bytes > LIMITE_AUDIO_BYTES) {
          this.cancelarGravacao();
          this.erro.set('O áudio deve ter até 25 MB. Grave uma pergunta mais curta.');
          return;
        }
        if (data.size) partes.push(data);
      };
      gravador.onstop = () => {
        this.cancelarGravacao();
        const nome = tipo.startsWith('audio/webm') ? 'pergunta.webm' : 'pergunta.wav';
        this.enviarAudio(new Blob(partes, { type: tipo }), nome);
      };
      gravador.onerror = () => {
        this.cancelarGravacao();
        this.erro.set('Não foi possível gravar o áudio. Tente novamente.');
      };
      this.gravador = gravador;
      gravador.start(1000);
      this.gravando.set(true);
    } catch (erro) {
      if (this.gravador) this.cancelarGravacao();
      else fluxo?.getTracks().forEach((faixa) => faixa.stop());
      if (!this.destroyRef.destroyed) {
        this.erro.set(erro instanceof DOMException && erro.name === 'NotAllowedError'
          ? 'Permita o uso do microfone no navegador para gravar uma pergunta.'
          : 'Não foi possível acessar o microfone. Você pode enviar um arquivo de áudio.');
      }
    } finally {
      if (!this.destroyRef.destroyed) this.solicitandoMicrofone.set(false);
    }
  }

  protected enviarArquivo(input: HTMLInputElement): void {
    const arquivo = input.files?.[0];
    input.value = '';
    if (arquivo) this.enviarAudio(arquivo, arquivo.name);
  }

  protected alternarAudio(indice: number): void {
    const conversa = this.conversa();
    if (!conversa || !this.podeOuvir || this.gravando() || this.ocupado()) return;
    if (this.ouvindo() === indice || this.preparandoAudio() === indice) {
      this.pararAudio();
      return;
    }
    if (this.audioAtual?.indice === indice) {
      this.reproduzirAudio(this.audioAtual.elemento, indice);
      return;
    }

    this.pararAudio();
    this.erro.set('');
    this.preparandoAudio.set(indice);
    this.pedidoAudio = this.api.ouvirResposta(conversa.revisao, indice)
      .pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: (blob) => {
          this.preparandoAudio.set(null);
          const url = URL.createObjectURL(blob);
          const elemento = new Audio(url);
          this.audioAtual = { indice, elemento, url };
          elemento.onended = () => this.ouvindo.set(null);
          elemento.onerror = () => {
            this.pararAudio();
            this.erro.set('Não foi possível reproduzir o áudio da resposta.');
          };
          this.reproduzirAudio(elemento, indice);
        },
        error: (erro: unknown) => {
          this.preparandoAudio.set(null);
          this.tratarFalhaDaConversa(erro, 'Não foi possível preparar o áudio da resposta.');
        },
      });
  }

  private reproduzirAudio(elemento: HTMLAudioElement, indice: number): void {
    this.erro.set('');
    this.ouvindo.set(indice);
    void elemento.play().catch((erro: unknown) => {
      if (this.audioAtual?.elemento !== elemento) return;
      this.ouvindo.set(null);
      if (erro instanceof DOMException && erro.name === 'NotAllowedError') {
        this.erro.set('Toque em Ouvir resposta para reproduzir o áudio.');
        return;
      }
      this.pararAudio();
      this.erro.set('Não foi possível reproduzir o áudio da resposta.');
    });
  }

  private pararAudio(): void {
    this.pedidoAudio?.unsubscribe();
    this.pedidoAudio = null;
    const audio = this.audioAtual;
    this.audioAtual = null;
    if (audio) {
      audio.elemento.onended = null;
      audio.elemento.onerror = null;
      audio.elemento.pause();
      URL.revokeObjectURL(audio.url);
    }
    this.preparandoAudio.set(null);
    this.ouvindo.set(null);
  }

  private cancelarGravacao(): void {
    const gravador = this.gravador;
    this.gravador = null;
    if (gravador) {
      gravador.ondataavailable = null;
      gravador.onerror = null;
      gravador.onstop = null;
      if (gravador.state !== 'inactive') gravador.stop();
      gravador.stream.getTracks().forEach((faixa) => faixa.stop());
    }
    this.gravando.set(false);
  }

  private enviarAudio(audio: Blob, nome: string): void {
    const conversa = this.conversa();
    if (!conversa || this.ocupado() || this.gravando()) return;
    if (!audio.size || audio.size > LIMITE_AUDIO_BYTES) {
      this.erro.set(audio.size ? 'O áudio deve ter até 25 MB.' : 'O áudio está vazio. Tente gravar novamente.');
      return;
    }

    this.pararAudio();
    this.erro.set('');
    this.enviandoAudio.set(true);
    this.rolarHistorico();
    this.api.enviarAudio(audio, nome, conversa.revisao).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (atualizada) => {
        this.conversa.set(atualizada);
        this.enviandoAudio.set(false);
        this.rolarHistorico();
        const indice = atualizada.mensagens.length - 1;
        if (atualizada.mensagens[indice]?.autor === 'nexo') this.alternarAudio(indice);
      },
      error: (erro: unknown) => {
        this.enviandoAudio.set(false);
        this.tratarFalhaDaConversa(erro, 'Não foi possível enviar o áudio. Tente novamente.');
      },
    });
  }

  private tratarFalhaDaConversa(erro: unknown, mensagem: string): void {
    if (erro instanceof HttpErrorResponse && erro.status === 409) {
      this.carregar('A conversa recebeu uma atualização. Confira o histórico e tente novamente.');
      return;
    }
    this.erro.set(this.mensagemDoErro(erro, mensagem));
  }

  private mensagemDoErro(erro: unknown, mensagem: string): string {
    if (erro instanceof HttpErrorResponse) {
      if (erro.status === 401 || erro.status === 403) return 'Entre na sua conta novamente para conversar com a Chie.';
      if (erro.status === 429) return 'Você enviou várias perguntas em pouco tempo. Aguarde um minuto e tente novamente.';
      if ([400, 413, 422, 503].includes(erro.status) && typeof erro.error?.title === 'string') return erro.error.title;
      if (erro.status === 413) return 'O áudio deve ter até 25 MB.';
    }
    return mensagem;
  }

  private rolarHistorico(): void {
    afterNextRender(() => {
      const painel = this.historico()?.nativeElement;
      if (painel) painel.scrollTop = painel.scrollHeight;
    }, { injector: this.injector });
  }

  private focarPergunta(): void {
    afterNextRender(() => this.campoPergunta()?.nativeElement.focus(), { injector: this.injector });
  }
}
