import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  output,
  signal,
} from '@angular/core';
import { formatMinor, parseEntry } from '../../core/money';
import { ShiftStore } from '../../core/shift.store';
import { AgentApi } from '../../core/agent-api';
import { AgentStatusStore } from '../../core/agent-status.store';

type Mode = 'open' | 'status' | 'close' | 'withdraw' | 'deposit';

/**
 * Turno de caja: apertura con fondo, retiros, entradas y cierre con arqueo.
 *
 * El esperado lo calcula el agente a partir de los movimientos; aquí solo se muestra y se pide
 * lo que hay que contar.
 */
@Component({
  selector: 'app-shift-sheet',
  templateUrl: './shift-sheet.html',
  styleUrl: './shift-sheet.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '(window:keydown)': 'onKey($event)',
  },
})
export class ShiftSheet implements OnInit {
  protected readonly store = inject(ShiftStore);
  private readonly api = inject(AgentApi);
  protected readonly status = inject(AgentStatusStore);

  readonly dismissed = output<void>();

  protected readonly mode = signal<Mode>('open');
  protected readonly entry = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly printed = signal<string | null>(null);
  protected readonly keys = ['1', '2', '3', '4', '5', '6', '7', '8', '9', '0', ','];

  protected readonly fmt = formatMinor;

  protected readonly amountMinor = computed(() => parseEntry(this.entry()) ?? 0);

  protected readonly canConfirm = computed(() => {
    if (this.busy()) {
      return false;
    }

    const mode = this.mode();

    // Abrir con fondo cero y cerrar contando cero son válidos.
    if (mode === 'open' || mode === 'close') {
      return true;
    }

    return this.amountMinor() > 0;
  });

  protected readonly differencePreview = computed(() => {
    const expected = this.store.session()?.expectedCashMinor ?? 0;

    if (this.mode() !== 'close') {
      return null;
    }

    return this.amountMinor() - expected;
  });

  ngOnInit(): void {
    this.mode.set(this.store.isOpen() ? 'status' : 'open');
  }

  protected start(kind: Exclude<Mode, 'status'>): void {
    this.entry.set('');
    this.error.set(null);
    this.mode.set(kind);
  }

  protected press(digit: string): void {
    const current = this.entry();

    if (digit === ',') {
      if (current.includes(',')) {
        return;
      }

      this.entry.set(current === '' ? '0,' : `${current},`);
      return;
    }

    if (current.includes(',')) {
      const cents = current.split(',')[1] ?? '';
      if (cents.length >= 2) {
        return;
      }
    }

    if (current.replace(',', '').length >= 9) {
      return;
    }

    this.entry.set(current === '0' ? digit : current + digit);
  }

  protected backspace(): void {
    this.entry.set(this.entry().slice(0, -1));
  }

  protected async confirm(): Promise<void> {
    if (!this.canConfirm()) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);

    try {
      switch (this.mode()) {
        case 'open':
          await this.store.open(this.amountMinor());
          this.mode.set('status');
          break;

        case 'withdraw':
          await this.store.withdraw(this.amountMinor());
          this.mode.set('status');
          break;

        case 'deposit':
          await this.store.deposit(this.amountMinor());
          this.mode.set('status');
          break;

        case 'close':
          await this.store.close(this.amountMinor());
          this.mode.set('status');
          this.printed.set(null);
          break;
      }

      this.entry.set('');
    } catch (exception) {
      this.error.set(ShiftSheet.describe(exception));
    } finally {
      this.busy.set(false);
    }
  }

  protected onKey(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      event.preventDefault();

      if (this.mode() === 'withdraw' || this.mode() === 'deposit' || this.mode() === 'close') {
        this.mode.set('status');
      } else {
        this.dismissed.emit();
      }

      return;
    }

    if (this.mode() === 'status') {
      return;
    }

    if (event.key === 'Enter') {
      event.preventDefault();
      void this.confirm();
      return;
    }

    if (event.key.length === 1 && event.key >= '0' && event.key <= '9') {
      event.preventDefault();
      this.press(event.key);
      return;
    }

    if (event.key === ',' || event.key === '.') {
      event.preventDefault();
      this.press(',');
      return;
    }

    if (event.key === 'Backspace') {
      event.preventDefault();
      this.backspace();
    }
  }

  protected statusLabel(value: string): string {
    return value === 'Open' ? 'Turno abierto' : 'Turno cerrado';
  }

  /** Cierre en papel con el arqueo: se imprime después de cerrar, no antes. */
  protected async printClose(): Promise<void> {
    const session = this.store.session();

    if (!session) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    this.printed.set(null);

    try {
      const result = await this.api.printShift(session.sessionId);
      this.printed.set(`Cierre enviado a ${result.target}.`);
    } catch (exception) {
      const body = (exception as { error?: { detail?: string } })?.error;
      this.error.set(body?.detail ?? 'No se pudo imprimir el cierre.');
    } finally {
      this.busy.set(false);
    }
  }

  protected async openDrawer(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);

    try {
      await this.api.openDrawer();
      this.printed.set('Cajón abierto.');
    } catch (exception) {
      const body = (exception as { error?: { detail?: string } })?.error;
      this.error.set(body?.detail ?? 'No se pudo abrir el cajón.');
    } finally {
      this.busy.set(false);
    }
  }

  private static describe(exception: unknown): string {
    const title = (exception as { error?: { title?: string } })?.error?.title;

    if (title === 'turno_ya_abierto') {
      return 'Ya hay un turno abierto en esta caja.';
    }

    if (title === 'sin_turno') {
      return 'No hay un turno abierto.';
    }

    return 'No se pudo completar la operación de caja.';
  }
}
