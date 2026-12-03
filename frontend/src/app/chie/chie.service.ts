import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';

export interface BlocoChie {
  tipo: 'dados' | 'estimativa' | 'recomendacao';
  titulo: string;
  linhas: string[];
}

export interface MensagemChie {
  autor: 'usuario' | 'nexo';
  texto: string;
  blocos: BlocoChie[];
}

export interface ConversaChie {
  revisao: string;
  mensagens: MensagemChie[];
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
    return this.http.post('/api/chie/conversa/audio', { revisao, indice }, { responseType: 'blob' });
  }
}
