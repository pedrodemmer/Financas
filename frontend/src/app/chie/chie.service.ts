import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { switchMap } from 'rxjs';

export interface BlocoChie {
  tipo: 'dados' | 'estimativa' | 'recomendacao';
  titulo: string;
  linhas: string[];
}

export interface MensagemChie {
  autor: 'usuario' | 'nexo';
  texto: string;
  blocos: BlocoChie[];
  displayText?: string;
  spokenText?: string;
}

export interface ConversaChie {
  revisao: string;
  mensagens: MensagemChie[];
}

interface AudioRespostaChie {
  displayText: string;
  spokenText: string;
  audioBase64: string;
}

@Injectable({ providedIn: 'root' })
export class ChieService {
  private readonly http = inject(HttpClient);

  obter() {
    return this.http.get<ConversaChie>('/api/chie/conversa');
  }

  enviar(texto: string, revisao: string) {
    return this.http.post<ConversaChie>('/api/chie/mensagens', { texto, revisao });
  }

  enviarAudio(audio: Blob, nome: string, revisao: string) {
    const form = new FormData();
    form.append('audio', audio, nome);
    form.append('revisao', revisao);
    return this.http.post<ConversaChie>('/api/chie/mensagens/audio', form);
  }

  reiniciar(revisao: string) {
    return this.http.post<ConversaChie>('/api/chie/conversa/nova', { revisao });
  }

  ouvirResposta(revisao: string, indice: number) {
    return this.http.post('/api/chie/conversa/audio', { revisao, indice, incluirTextos: true }, { responseType: 'blob' })
      .pipe(switchMap(async (resposta) => {
        if (!/^application\/json(?:;|$)/.test(resposta.type)) return resposta;

        const dados: AudioRespostaChie = JSON.parse(await resposta.text());
        const audio = Uint8Array.from(atob(dados.audioBase64), (byte) => byte.charCodeAt(0));
        return new Blob([audio], { type: 'audio/mpeg' });
      }));
  }
}
