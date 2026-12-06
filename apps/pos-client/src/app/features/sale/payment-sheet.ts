import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  input,
  output,
  signal,
} from '@angular/core';
import { PaymentMethodView, PaymentRequestDto } from '../../core/models';
import { formatMinor } from '../../core/money';

import { AppliedPayment, calculatePayment } from '../../core/payment-math';

/**
 * Hoja de cobro con pago dividido.
 *
 * El cajero puede aplicar varios medios a la misma venta. Si no agrega nada, Enter cobra el
 * total exacto con el medio seleccionado: el camino rápido sigue siendo un solo paso.
 */
@Component({
  selector: 'app-payment-sheet',
  templateUrl: './payment-sheet.html',
  styleUrl: './payment-sheet.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '(window:keydown)': 'onKey($event)',
  },
})
export class PaymentSheet implements OnInit {
  readonly totalMinor = input.required<number>();
  readonly currency = input.required<string>();
  readonly methods = input.required<PaymentMethodView[]>();
  readonly busy = input(false);

  /** Equivalente en dólares del total, para no perder la referencia al cobrar. */
  readonly usdTotalMinor = input<number | null>(null);

  readonly confirmed = output<PaymentRequestDto[]>();
  readonly cancelled = output<void>();

  protected readonly selectedId = signal<string | null>(null);
  protected readonly entry = signal('');
  protected readonly applied = signal<AppliedPayment[]>([]);
  protected readonly keys = ['1', '2', '3', '4', '5', '6', '7', '8', '9', '0', ','];

  protected readonly fmt = formatMinor;

  protected readonly selected = computed(
    () => this.methods().find((method) => method.id === this.selectedId()) ?? null,
  );

  /** Toda la aritmética del cobro vive en `calculatePayment`, que se prueba aparte. */
  private readonly calc = computed(() =>
    calculatePayment(
      this.totalMinor(),
      this.applied(),
      this.entry(),
      this.selected(),
      this.methods(),
    ),
  );

  protected readonly appliedMinor = computed(() => this.calc().appliedMinor);
  protected readonly remainingMinor = computed(() => this.calc().remainingMinor);
  protected readonly currentMinor = computed(() => this.calc().currentMinor);
  protected readonly changeMinor = computed(() => this.calc().changeMinor);
  protected readonly blocker = computed(() => this.calc().blocker);
  protected readonly canConfirm = computed(
    () => this.totalMinor() === 0 ? !this.busy() : this.calc().blocker === null && !this.busy(),
  );
  protected readonly canAdd = computed(() => this.calc().canAdd && !this.busy());

  ngOnInit(): void {
    const preferred =
      this.methods().find((method) => method.affectsDrawer && !method.unavailableOffline) ??
      this.methods().find((method) => !method.unavailableOffline) ??
      this.methods()[0];

    this.selectedId.set(preferred?.id ?? null);
  }

  protected select(method: PaymentMethodView): void {
    if (method.unavailableOffline) {
      return;
    }

    this.selectedId.set(method.id);
  }

  protected exact(): void {
    this.entry.set('');
  }

  protected add(): void {
    const method = this.selected();

    if (!method || !this.canAdd()) {
      return;
    }

    this.applied.update((payments) => [
      ...payments,
      {
        methodId: method.id,
        methodName: method.name,
        amountMinor: this.currentMinor(),
      },
    ]);

    this.entry.set('');
  }

  protected remove(index: number): void {
    this.applied.update((payments) => payments.filter((_, i) => i !== index));
  }

  protected confirm(): void {
    const method = this.selected();

    if (this.totalMinor() === 0) {
      // Venta con 100 % de descuento: se registra sin pagos.
      this.confirmed.emit([]);
      return;
    }

    if (!method || !this.canConfirm()) {
      return;
    }

    const payments = this.applied().length > 0
      ? [...this.applied()]
      : [{ methodId: method.id, methodName: method.name, amountMinor: this.totalMinor() }];

    // Si queda saldo, se cobra el tramo en curso: lo tecleado o, si está vacío, lo que falta.
    if (this.applied().length > 0 && this.remainingMinor() > 0 && this.currentMinor() > 0) {
      payments.push({
        methodId: method.id,
        methodName: method.name,
        amountMinor: this.currentMinor(),
      });
    }

    this.confirmed.emit(
      payments.map((p) => ({
        methodId: p.methodId,
        amountMinor: p.amountMinor,
        reference: null,
      })),
    );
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

  protected onKey(event: KeyboardEvent): void {
    if (event.key === 'Escape') {
      event.preventDefault();
      this.cancelled.emit();
      return;
    }

    if (event.key === 'Enter') {
      event.preventDefault();
      this.confirm();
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
}
