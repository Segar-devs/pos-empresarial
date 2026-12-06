import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { AgentApi } from './agent-api';
import { AGENT } from './config';
import { AgentHealth } from './models';

/**
 * Estado de conexión de la caja.
 *
 * El agente es la única fuente de verdad: este servicio solo lo sondea. Si el agente no
 * responde, se muestra como caída del propio agente, no como caída del servidor central.
 */
@Injectable({ providedIn: 'root' })
export class AgentStatusStore {
  private readonly api = inject(AgentApi);
  private readonly destroyRef = inject(DestroyRef);

  readonly health = signal<AgentHealth | null>(null);
  readonly reachable = signal(true);
  readonly lastCheckedAt = signal<Date | null>(null);

  readonly online = computed(() => this.health()?.online ?? false);
  readonly pending = computed(() => this.health()?.pendingEvents ?? 0);
  readonly offlineHours = computed(() => this.health()?.offlineHours ?? 0);
  readonly requiresAttention = computed(() => this.health()?.requiresAttention ?? false);
  readonly terminalName = computed(() => this.health()?.name ?? 'Caja');
  readonly terminalId = computed(() => this.health()?.terminalId ?? '—');

  /** Moneda de visualización y tasa con la que se muestra la referencia en dólares. */
  readonly displayCurrency = computed(() => this.health()?.displayCurrency ?? 'Both');
  readonly cartCurrency = computed(() => this.health()?.cartCurrency ?? 'Both');
  readonly usdRate = computed(() => this.health()?.usdRate ?? 0);
  readonly printerEnabled = computed(() => this.health()?.printerEnabled ?? false);
  readonly scaleEnabled = computed(() => this.health()?.scaleEnabled ?? false);

  constructor() {
    this.refresh();

    const timer = setInterval(() => this.refresh(), AGENT.pollMs);
    this.destroyRef.onDestroy(() => clearInterval(timer));
  }

  async refresh(): Promise<void> {
    try {
      const health = await this.api.health();
      this.health.set(health);
      this.reachable.set(true);
    } catch {
      this.reachable.set(false);
    } finally {
      this.lastCheckedAt.set(new Date());
    }
  }
}
