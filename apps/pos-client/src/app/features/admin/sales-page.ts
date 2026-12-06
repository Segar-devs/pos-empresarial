import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { AgentApi } from '../../core/agent-api';
import { AgentStatusStore } from '../../core/agent-status.store';
import {
  PaymentMethodView,
  SaleDetail,
  SaleDetailLine,
  SaleRow,
} from '../../core/models';
import { formatMinor } from '../../core/money';
import { formatDateTime } from '../../core/dates';
import { TicketModal } from '../sale/ticket-modal';

/**
 * Historial de ventas y devoluciones de esta caja.
 *
 * Se apoya en el agente: las líneas y los importes salen de la venta guardada, no del catálogo
 * actual. Desde aquí se reimprime un ticket y se devuelve total o parcialmente una venta.
 */
@Component({
  selector: 'app-sales-page',
  imports: [TicketModal],
  templateUrl: './sales-page.html',
  styleUrl: './sales-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SalesPage implements OnInit {
  private readonly api = inject(AgentApi);
  protected readonly status = inject(AgentStatusStore);

  protected readonly date = signal(SalesPage.today());
  protected readonly rows = signal<SaleRow[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);

  protected readonly selected = signal<SaleDetail | null>(null);
  protected readonly loadingDetail = signal(false);
  protected readonly ticketSaleId = signal<string | null>(null);

  // Devolución
  protected readonly returnOpen = signal(false);
  protected readonly returnChecked = signal<Record<string, boolean>>({});
  protected readonly returnQuantities = signal<Record<string, string>>({});
  protected readonly reason = signal('');
  protected readonly methods = signal<PaymentMethodView[]>([]);
  protected readonly methodId = signal<string | null>(null);
  protected readonly returning = signal(false);
  protected readonly returnError = signal<string | null>(null);

  protected readonly fmt = formatMinor;

  protected readonly currency = computed(() => this.rows()[0]?.currency ?? 'VES');

  protected readonly totals = computed(() => {
    const rows = this.rows();

    const sales = rows.filter((x) => x.kind === 'Sale');
    const returns = rows.filter((x) => x.kind === 'Return');

    return {
      sales: sales.reduce((sum, x) => sum + x.totalMinor, 0),
      returns: returns.reduce((sum, x) => sum + x.totalMinor, 0),
      net: sales.reduce((sum, x) => sum + x.totalMinor, 0) - returns.reduce((sum, x) => sum + x.totalMinor, 0),
    };
  });

  /** Vista previa de lo que se devuelve; el agente es quien calcula el importe final. */
  protected readonly returnPreview = computed(() => {
    const detail = this.selected();

    if (!detail) {
      return 0;
    }

    return detail.lines.reduce((sum, line) => {
      if (!this.returnChecked()[line.saleLineId]) {
        return sum;
      }

      const quantity = this.returnQuantity(line);

      if (quantity <= 0) {
        return sum;
      }

      return sum + Math.round((line.totalMinor * quantity) / line.quantityMilli);
    }, 0);
  });

  ngOnInit(): void {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);

    try {
      const rows = await this.api.sales(this.date());
      this.rows.set(rows);

      // Si la venta seleccionada ya no está en la lista, se quita el detalle.
      const current = this.selected();

      if (current && !rows.some((x) => x.saleId === current.sale.saleId)) {
        this.selected.set(null);
      }
    } catch {
      this.error.set('No se pudo cargar el historial de ventas.');
    } finally {
      this.loading.set(false);
    }
  }

  protected onDate(event: Event): void {
    this.date.set((event.target as HTMLInputElement).value);
    this.selected.set(null);
    void this.load();
  }

  protected reload(): void {
    this.selected.set(null);
    void this.load();
  }

  // Sumas de las líneas, para el detalle. El total real es el de la venta.
  protected sumNet(total: number, line: SaleDetailLine): number {
    return total + line.netMinor;
  }

  protected sumTax(total: number, line: SaleDetailLine): number {
    return total + line.taxMinor;
  }

  protected sumDiscount(total: number, line: SaleDetailLine): number {
    return total + line.discountMinor;
  }

  protected async open(row: SaleRow): Promise<void> {
    this.loadingDetail.set(true);
    this.error.set(null);

    try {
      this.selected.set(await this.api.saleDetail(row.saleId));
    } catch {
      this.error.set('No se pudo abrir el detalle de la venta.');
    } finally {
      this.loadingDetail.set(false);
    }
  }

  protected openTicket(saleId: string): void {
    this.ticketSaleId.set(saleId);
  }

  protected kindLabel(kind: 'Sale' | 'Return'): string {
    return kind === 'Return' ? 'Devolución' : 'Venta';
  }

  // --------------------------------------------------------------- devolución

  protected canReturn(detail: SaleDetail | null): boolean {
    return detail !== null
      && detail.sale.kind === 'Sale'
      && detail.lines.some((x) => this.remaining(x) > 0);
  }

  protected remaining(line: SaleDetailLine): number {
    return Math.max(0, line.quantityMilli - line.returnedQuantityMilli);
  }

  protected async openReturn(): Promise<void> {
    const detail = this.selected();

    if (!detail) {
      return;
    }

    this.returnError.set(null);
    this.reason.set('');
    this.returnChecked.set({});
    this.returnQuantities.set({});

    try {
      const methods = await this.api.paymentMethods();

      this.methods.set(
        methods.filter((x) => x.currency === detail.sale.currency && !x.unavailableOffline),
      );

      const drawer = this.methods().find((x) => x.affectsDrawer) ?? this.methods()[0];
      this.methodId.set(drawer?.id ?? null);
    } catch {
      this.methods.set([]);
      this.methodId.set(null);
    }

    this.returnOpen.set(true);
  }

  protected closeReturn(): void {
    this.returnOpen.set(false);
    this.returnError.set(null);
  }

  protected isReturnChecked(line: SaleDetailLine): boolean {
    return this.returnChecked()[line.saleLineId] ?? false;
  }

  protected toggleReturnLine(line: SaleDetailLine): void {
    const checked = !this.isReturnChecked(line);

    this.returnChecked.update((state) => ({ ...state, [line.saleLineId]: checked }));
    this.returnQuantities.update((state) => ({
      ...state,
      [line.saleLineId]: checked ? SalesPage.kilos(this.remaining(line)) : '',
    }));
  }

  protected onReturnQuantity(line: SaleDetailLine, event: Event): void {
    const value = (event.target as HTMLInputElement).value;

    this.returnQuantities.update((state) => ({ ...state, [line.saleLineId]: value }));
    this.returnChecked.update((state) => ({ ...state, [line.saleLineId]: true }));
  }

  protected returnQuantity(line: SaleDetailLine): number {
    const raw = (this.returnQuantities()[line.saleLineId] ?? '').trim().replace(',', '.');

    if (raw.length === 0) {
      return 0;
    }

    const value = Number(raw);

    if (!Number.isFinite(value) || value <= 0) {
      return 0;
    }

    return Math.min(this.remaining(line), Math.round(value * 1000));
  }

  protected onReason(event: Event): void {
    this.reason.set((event.target as HTMLInputElement).value);
  }

  protected onMethod(event: Event): void {
    this.methodId.set((event.target as HTMLSelectElement).value);
  }

  protected async submitReturn(): Promise<void> {
    const detail = this.selected();

    if (!detail) {
      return;
    }

    const lines = detail.lines
      .filter((x) => this.isReturnChecked(x))
      .map((x) => ({ saleLineId: x.saleLineId, quantityMilli: this.returnQuantity(x) }))
      .filter((x) => x.quantityMilli > 0);

    if (lines.length === 0) {
      this.returnError.set('Marca al menos un producto y escribe la cantidad.');
      return;
    }

    this.returning.set(true);
    this.returnError.set(null);

    try {
      const result = await this.api.returnSale(detail.sale.saleId, {
        lines,
        reason: this.reason().trim() || null,
        paymentMethodId: this.methodId(),
      });

      this.returnOpen.set(false);
      await this.load();
      this.selected.set(await this.api.saleDetail(result.saleId));
      this.ticketSaleId.set(result.saleId);
    } catch (exception) {
      const body = (exception as { error?: { detail?: string } })?.error;
      this.returnError.set(body?.detail ?? 'No se pudo registrar la devolución.');
    } finally {
      this.returning.set(false);
    }
  }

  // ------------------------------------------------------------------ formato

  protected qty(milli: number): string {
    return new Intl.NumberFormat('es-VE', { maximumFractionDigits: 3 }).format(milli / 1000);
  }

  protected when(value: string): string {
    try {
      return formatDateTime(value, {
        day: '2-digit',
        month: 'short',
        hour: '2-digit',
        minute: '2-digit',
      });
    } catch {
      return value;
    }
  }

  private static today(): string {
    const now = new Date();
    const local = new Date(now.getTime() - now.getTimezoneOffset() * 60_000);

    return local.toISOString().slice(0, 10);
  }

  private static kilos(milli: number): string {
    return (milli / 1000).toFixed(3).replace(/\.?0+$/, '').replace('.', ',');
  }
}
