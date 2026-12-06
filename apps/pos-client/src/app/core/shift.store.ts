import { Injectable, computed, inject, signal } from '@angular/core';
import { AgentApi } from './agent-api';
import { ShiftView } from './models';

/** Estado del turno de caja. Sin turno abierto no se vende. */
@Injectable({ providedIn: 'root' })
export class ShiftStore {
  private readonly api = inject(AgentApi);

  readonly session = signal<ShiftView | null>(null);
  readonly isOpen = computed(() => this.session()?.status === 'Open');

  async refresh(): Promise<void> {
    try {
      this.session.set(await this.api.shift());
    } catch {
      this.session.set(null);
    }
  }

  async open(openingFloatMinor: number): Promise<void> {
    this.session.set(await this.api.openShift(openingFloatMinor));
  }

  async withdraw(amountMinor: number, reason?: string): Promise<void> {
    this.session.set(await this.api.shiftMovement('Withdrawal', amountMinor, reason));
  }

  async deposit(amountMinor: number, reason?: string): Promise<void> {
    this.session.set(await this.api.shiftMovement('Deposit', amountMinor, reason));
  }

  async close(countedMinor: number, notes?: string): Promise<void> {
    this.session.set(await this.api.closeShift(countedMinor, notes));
  }
}