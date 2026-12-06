import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { AgentApi } from '../../core/agent-api';
import { DisplayView } from '../../core/models';
import { formatMinor } from '../../core/money';
import { formatTime } from '../../core/dates';
import { bolivarsToUsdMinor } from '../../core/pricing';

/**
 * Pantalla que ve el cliente en el segundo monitor.
 *
 * No tiene botones ni menú a propósito: muestra el carrito en curso y, al cobrar, el total con el
 * vuelto. Lee del agente local en modo consulta; si el agente no responde, avisa en voz baja y
 * sigue reintentando, porque una pantalla caída no puede frenar la caja.
 */
@Component({
  selector: 'app-customer-display',
  templateUrl: './customer-display.html',
  styleUrl: './customer-display.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CustomerDisplay {
  private readonly api = inject(AgentApi);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly view = signal<DisplayView | null>(null);
  protected readonly online = signal(true);

  protected readonly state = computed(() => this.view()?.state ?? 'idle');
  protected readonly lines = computed(() => this.view()?.lines ?? []);
  protected readonly payments = computed(() => this.view()?.payments ?? []);
  protected readonly change = computed(() => this.view()?.changeMinor ?? 0);

  protected readonly usdTotal = computed(() => {
    const view = this.view();

    if (!view?.usdRate || view.usdRate <= 0 || view.totalMinor <= 0) {
      return 0;
    }

    return bolivarsToUsdMinor(view.totalMinor, view.usdRate);
  });

  /** El monto grande: en dólares si el negocio lo pidió así, en bolívares si no. */
  protected readonly primaryTotal = computed(() => {
    const view = this.view();

    if (!view) {
      return '';
    }

    if (view.displayCurrency === 'Usd' && view.usdRate) {
      return formatMinor(this.usdTotal(), 'USD');
    }

    return formatMinor(view.totalMinor, view.currency);
  });

  /** Lo que va debajo del total: el otro monto, o nada si solo se muestran bolívares. */
  protected readonly secondaryTotal = computed(() => {
    const view = this.view();

    if (!view?.usdRate) {
      return null;
    }

    if (view.displayCurrency === 'Usd') {
      return formatMinor(view.totalMinor, view.currency);
    }

    if (view.displayCurrency === 'Both') {
      return `Ref. ${formatMinor(this.usdTotal(), 'USD')}`;
    }

    return null;
  });

  constructor() {
    void this.refresh();

    // Sondeo corto: el carrito cambia cuando el cajero toca algo, no en cada milisegundo.
    const timer = setInterval(() => void this.refresh(), 700);
    this.destroyRef.onDestroy(() => clearInterval(timer));
  }

  protected money(minor: number): string {
    return formatMinor(minor, this.view()?.currency ?? 'VES');
  }

  protected quantity(milli: number): string {
    return new Intl.NumberFormat('es-VE', { maximumFractionDigits: 3 }).format(milli / 1000);
  }

  protected clock(): string {
    try {
      return formatTime();
    } catch {
      return '';
    }
  }

  protected ticketLabel(): string {
    const id = this.view()?.saleId;

    return id ? `Ticket ${id.replace(/-/g, '').slice(0, 8).toUpperCase()}` : '';
  }

  private async refresh(): Promise<void> {
    try {
      this.view.set(await this.api.display());
      this.online.set(true);
    } catch {
      this.online.set(false);
    }
  }
}
