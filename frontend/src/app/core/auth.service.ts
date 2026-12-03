import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, tap } from 'rxjs';
import { TokenResponse, Usuario } from './api.models';

const AUTH = '/gateway/auth/api/v1';
const SESSION_KEY = 'financas_session';
const USER_KEY = 'financas_user';

function carregarDoStorage<T>(chave: string): T | null {
  try {
    const salvo = localStorage.getItem(chave);
    return salvo ? (JSON.parse(salvo) as T) : null;
  } catch {
    return null;
  }
}

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  readonly session = signal<TokenResponse | null>(carregarDoStorage<TokenResponse>(SESSION_KEY));
  readonly user = signal<Usuario | null>(carregarDoStorage<Usuario>(USER_KEY));

  get accessToken(): string | null {
    return this.session()?.accessToken ?? null;
  }

  register(nome: string, email: string, password: string): Observable<Usuario> {
    return this.http.post<Usuario>(`${AUTH}/users`, { nome, email, password });
  }

  login(email: string, password: string): Observable<TokenResponse> {
    return this.http.post<TokenResponse>(`${AUTH}/auth/login`, { email, password }).pipe(
      tap((tokens) => this.setSession(tokens)),
    );
  }

  loadProfile(): Observable<Usuario> {
    return this.http.get<Usuario>(`${AUTH}/users/me`).pipe(
      tap((profile) => this.setUser(profile)),
    );
  }

  refresh(): Observable<TokenResponse> {
    const refreshToken = this.session()?.refreshToken;
    if (!refreshToken) throw new Error('Não há sessão para renovar.');

    return this.http.post<TokenResponse>(`${AUTH}/auth/refresh-token`, { refreshToken }).pipe(
      tap((tokens) => this.setSession(tokens)),
    );
  }

  logout(): Observable<void> {
    const refreshToken = this.session()?.refreshToken;
    if (!refreshToken) {
      this.clearSession();
      return new Observable<void>((subscriber) => subscriber.complete());
    }

    return this.http.post<void>(`${AUTH}/auth/logout`, { refreshToken }).pipe(
      tap(() => this.clearSession()),
    );
  }

  setSession(tokens: TokenResponse): void {
    try {
      localStorage.setItem(SESSION_KEY, JSON.stringify(tokens));
    } catch {
      // Ignora falha de acesso ao storage
    }
    this.session.set(tokens);
  }

  setUser(profile: Usuario): void {
    try {
      localStorage.setItem(USER_KEY, JSON.stringify(profile));
    } catch {
      // Ignora falha de acesso ao storage
    }
    this.user.set(profile);
  }

  clearSession(): void {
    try {
      localStorage.removeItem(SESSION_KEY);
      localStorage.removeItem(USER_KEY);
    } catch {
      // Ignora falha de acesso ao storage
    }
    this.session.set(null);
    this.user.set(null);
  }
}
