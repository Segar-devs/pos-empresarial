import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AgentStatusStore } from '../../core/agent-status.store';
import { AuthStore } from '../../core/auth.store';

/** Marco del panel: una barra, tres pestañas y el contenido. El cajero nunca lo ve. */
@Component({
  selector: 'app-admin-layout',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  templateUrl: './admin-layout.html',
  styleUrl: './admin-layout.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminLayout {
  protected readonly auth = inject(AuthStore);
  protected readonly status = inject(AgentStatusStore);

  private readonly router = inject(Router);

  protected roleLabel(): string {
    const role = this.auth.user()?.role;
    return role === 'Owner' ? 'Administrador' : role === 'Supervisor' ? 'Supervisor' : '';
  }

  /** Cierra la sesión y vuelve al bloqueo, para que entre otra persona. */
  protected async lock(): Promise<void> {
    await this.auth.logout();
    await this.router.navigateByUrl('/');
  }
}
