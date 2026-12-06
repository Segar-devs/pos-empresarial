import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  OnInit,
  inject,
  signal,
} from '@angular/core';
import { AuthStore } from '../../core/auth.store';
import { AgentStatusStore } from '../../core/agent-status.store';
import { formatTime } from '../../core/dates';

/**
 * Bloqueo de la caja.
 *
 * Un cajero no escribe correo ni contraseña con el cliente esperando: elige su nombre y marca
 * su PIN. El hash se verifica en el agente, así que funciona sin internet.
 */
@Component({
  selector: 'app-lock-screen',
  templateUrl: './lock-screen.html',
  styleUrl: './lock-screen.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '(window:keydown)': 'onKey($event)',
  },
})
export class LockScreen implements OnInit {
  private readonly auth = inject(AuthStore);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly status = inject(AgentStatusStore);

  protected readonly users = signal<{ id: string; name: string; role: string }[]>([]);
  protected readonly selectedId = signal<string | null>(null);
  protected readonly pin = signal('');
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly now = signal(LockScreen.clockLabel());
  protected readonly today = signal(LockScreen.dateLabel());

  protected readonly keys = ['1', '2', '3', '4', '5', '6', '7', '8', '9'];

  constructor() {
    const timer = setInterval(() => {
      this.now.set(LockScreen.clockLabel());
      this.today.set(LockScreen.dateLabel());
    }, 1000);

    this.destroyRef.onDestroy(() => clearInterval(timer));
  }

  async ngOnInit(): Promise<void> {
    try {
      const users = await this.auth.users();
      this.users.set(users);
      this.selectedId.set(users[0]?.id ?? null);
    } catch {
      this.error.set('No se puede leer la lista de usuarios. Revisa el agente local.');
    }
  }

  protected select(userId: string): void {
    this.selectedId.set(userId);
    this.pin.set('');
    this.error.set(null);
  }

  protected press(digit: string): void {
    if (this.pin().length >= 8) {
      return;
    }

    this.pin.set(this.pin() + digit);
    this.error.set(null);
  }

  protected backspace(): void {
    this.pin.set(this.pin().slice(0, -1));
  }

  protected async submit(): Promise<void> {
    const userId = this.selectedId();

    if (!userId || this.pin().length < 4 || this.busy()) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);

    try {
      const failure = await this.auth.login(userId, this.pin());

      if (failure) {
        this.error.set(failure);
        this.pin.set('');
      }
    } finally {
      this.busy.set(false);
    }
  }

  protected onKey(event: KeyboardEvent): void {
    if (event.key.length === 1 && event.key >= '0' && event.key <= '9') {
      event.preventDefault();
      this.press(event.key);
      return;
    }

    if (event.key === 'Backspace') {
      event.preventDefault();
      this.backspace();
      return;
    }

    if (event.key === 'Enter') {
      event.preventDefault();
      void this.submit();
      return;
    }

    if (event.key === 'Escape') {
      this.pin.set('');
    }
  }

  protected roleLabel(role: string): string {
    return role === 'Owner' ? 'Administrador' : role === 'Supervisor' ? 'Supervisor' : 'Cajero';
  }

  private static clockLabel(): string {
    return formatTime();
  }

  private static dateLabel(): string {
    return new Intl.DateTimeFormat('es-VE', {
      weekday: 'long',
      day: 'numeric',
      month: 'long',
    }).format(new Date());
  }
}
