import { ChangeDetectionStrategy, Component, OnInit, inject, input, output, signal } from '@angular/core';
import { AgentApi } from '../../core/agent-api';
import { TicketDocument } from '../../core/models';
import { formatMinor } from '../../core/money';
import { formatDateTime } from '../../core/dates';

/**
 * Vista previa del ticket.
 *
 * Se imprime con el diálogo del sistema sobre el bloque `#ticket-print`: en escritorio Electron
 * lo enviará a la impresora térmica por ESC/POS; desde el navegador sirve para validar el
 * contenido y el ancho del papel.
 */
@Component({
  selector: 'app-ticket-modal',
  templateUrl: './ticket-modal.html',
  styleUrl: './ticket-modal.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TicketModal implements OnInit {
  private readonly api = inject(AgentApi);

  readonly saleId = input.required<string>();
  readonly printerEnabled = input(false);
  readonly closed = output<void>();

  protected readonly ticket = signal<TicketDocument | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly printing = signal(false);
  protected readonly printed = signal(false);

  protected readonly fmt = formatMinor;

  ngOnInit(): void {
    void this.load();
  }

  protected async load(): Promise<void> {
    try {
      this.ticket.set(await this.api.ticket(this.saleId()));
    } catch {
      this.error.set('No se pudo cargar el ticket.');
    }
  }

  /**
   * Con impresora configurada, el ticket sale por el agente (ESC/POS). Sin impresora, se usa el
   * diálogo del sistema: la vista previa sirve igual para validar el contenido.
   */
  protected async print(): Promise<void> {
    if (!this.printerEnabled()) {
      window.print();
      return;
    }

    this.printing.set(true);
    this.error.set(null);

    try {
      await this.api.printTicket(this.saleId());
      this.printed.set(true);
    } catch (exception) {
      const body = (exception as { error?: { detail?: string } })?.error;
      this.error.set(body?.detail ?? 'No se pudo enviar el ticket a la impresora.');
    } finally {
      this.printing.set(false);
    }
  }

  protected when(iso: string): string {
    return formatDateTime(iso, {
      day: '2-digit',
      month: '2-digit',
      year: 'numeric',
      hour: '2-digit',
      minute: '2-digit',
    });
  }

  protected shortId(id: string): string {
    return id.replace(/-/g, '').slice(0, 8).toUpperCase();
  }

  /** Cantidad con coma decimal: 7,5 kg o 2 unidades. */
  protected quantity(milli: number): string {
    return new Intl.NumberFormat('es-VE', { maximumFractionDigits: 3 }).format(milli / 1000);
  }
}
