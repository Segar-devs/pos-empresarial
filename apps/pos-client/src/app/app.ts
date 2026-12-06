import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { AgentApi } from './core/agent-api';
import { AuthStore } from './core/auth.store';
import { LockScreen } from './features/lock/lock-screen';
import { SetupWizard } from './features/setup/setup-wizard';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, LockScreen, SetupWizard],
  template: `
    @if (isDisplay) {
      <router-outlet />
    } @else if (!ready()) {
      <div class="boot" aria-busy="true">
        <span class="boot__mark" aria-hidden="true"></span>
        <p>Cargando…</p>
      </div>
    } @else if (needsSetup()) {
      <app-setup-wizard (completed)="needsSetup.set(false)" />
    } @else if (auth.isLoggedIn()) {
      <router-outlet />
    } @else {
      <app-lock-screen />
    }
  `,
  styleUrl: './app.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  protected readonly auth = inject(AuthStore);

  /**
   * La pantalla del cliente es una ruta pública: no tiene usuario ni PIN, y no debe quedar
   * tapada por el bloqueo.
   */
  protected readonly isDisplay = window.location.pathname.startsWith('/pantalla');

  private readonly api = inject(AgentApi);

  protected readonly ready = signal(false);
  protected readonly needsSetup = signal(false);

  constructor() {
    if (!this.isDisplay) {
      void this.checkSetup();
    }
  }

  /**
   * Un equipo recién instalado no tiene negocio ni usuarios: antes de pedir un PIN hay que
   * registrar el negocio y crear el administrador.
   */
  private async checkSetup(): Promise<void> {
    try {
      const status = await this.api.setupStatus();
      this.needsSetup.set(!status.completed);
    } catch {
      // Si el agente no responde, la pantalla de bloqueo ya muestra el error de conexión.
    } finally {
      this.ready.set(true);
    }
  }
}
