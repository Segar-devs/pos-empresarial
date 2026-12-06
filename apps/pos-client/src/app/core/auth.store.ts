import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AGENT } from './config';

export interface SessionUser {
  id: string;
  name: string;
  role: string;
}

export interface AuthUser {
  id: string;
  name: string;
  role: string;
}

interface LoginResponse {
  token: string;
  user: SessionUser;
  expiresAt: string;
}

const TOKEN_KEY = 'pos.token';
const USER_KEY = 'pos.user';

/**
 * Sesión de la persona que opera la caja.
 *
 * El token se guarda en `sessionStorage`, no en `localStorage`: al cerrar la aplicación la
 * sesión muere. El agente además la caduca por inactividad.
 */
@Injectable({ providedIn: 'root' })
export class AuthStore {
  private readonly http = inject(HttpClient);

  readonly user = signal<SessionUser | null>(leerUsuario());
  readonly isLoggedIn = computed(() => this.user() !== null);
  readonly isManager = computed(() => {
    const role = this.user()?.role;
    return role === 'Owner' || role === 'Supervisor';
  });

  constructor() {
    if (sessionStorage.getItem(TOKEN_KEY)) {
      void this.verify();
    }
  }

  async users(): Promise<AuthUser[]> {
    return firstValueFrom(
      this.http.get<AuthUser[]>(`${AGENT.baseUrl}/auth/users`, {
        headers: { 'X-Agent-Token': AGENT.token },
      }),
    );
  }

  /** Devuelve el mensaje de error, o `null` si entró. */
  async login(userId: string, pin: string): Promise<string | null> {
    try {
      const response = await firstValueFrom(
        this.http.post<LoginResponse>(
          `${AGENT.baseUrl}/auth/login`,
          { userId, pin },
          { headers: { 'X-Agent-Token': AGENT.token } },
        ),
      );

      sessionStorage.setItem(TOKEN_KEY, response.token);
      sessionStorage.setItem(USER_KEY, JSON.stringify(response.user));
      this.user.set(response.user);

      return null;
    } catch (exception) {
      const body = (exception as { error?: { detail?: string; title?: string } })?.error;

      if (body?.title === 'bloqueado') {
        return 'Demasiados intentos. Espera un minuto.';
      }

      if (body?.title === 'pin_invalido') {
        return 'El PIN debe tener entre 4 y 8 dígitos.';
      }

      return body?.detail ?? 'PIN incorrecto.';
    }
  }

  async logout(): Promise<void> {
    const token = sessionStorage.getItem(TOKEN_KEY);

    if (token) {
      try {
        await firstValueFrom(
          this.http.post(
            `${AGENT.baseUrl}/auth/logout`,
            {},
            { headers: { 'X-Agent-Token': AGENT.token, 'X-Session-Token': token } },
          ),
        );
      } catch {
        // Si el agente no responde, la sesión local se cierra igual.
      }
    }

    this.clear();
  }

  clear(): void {
    sessionStorage.removeItem(TOKEN_KEY);
    sessionStorage.removeItem(USER_KEY);
    this.user.set(null);
  }

  /** Comprueba que la sesión guardada siga viva (el agente pudo reiniciarse). */
  private async verify(): Promise<void> {
    try {
      await firstValueFrom(
        this.http.get(`${AGENT.baseUrl}/auth/me`, {
          headers: {
            'X-Agent-Token': AGENT.token,
            'X-Session-Token': sessionStorage.getItem(TOKEN_KEY) ?? '',
          },
        }),
      );
    } catch {
      this.clear();
    }
  }
}

function leerUsuario(): SessionUser | null {
  const raw = sessionStorage.getItem(USER_KEY);

  if (!raw) {
    return null;
  }

  try {
    return JSON.parse(raw) as SessionUser;
  } catch {
    return null;
  }
}
