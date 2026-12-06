import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { AgentApi } from '../../core/agent-api';
import { DayReport } from '../../core/models';
import { formatMinor } from '../../core/money';

/** Reportes del día: totales, medios de pago, cajeros y productos más vendidos. */
@Component({
  selector: 'app-reports-page',
  templateUrl: './reports-page.html',
  styleUrl: './reports-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReportsPage implements OnInit {
  private readonly api = inject(AgentApi);

  protected readonly date = signal(ReportsPage.today());
  protected readonly report = signal<DayReport | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly fmt = formatMinor;

  ngOnInit(): void {
    void this.load();
  }

  protected onDate(event: Event): void {
    this.date.set((event.target as HTMLInputElement).value);
    void this.load();
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);

    try {
      this.report.set(await this.api.dayReport(this.date()));
    } catch (exception) {
      this.report.set(null);
      this.error.set('No se pudo cargar el reporte.');
    } finally {
      this.loading.set(false);
    }
  }

  protected qty(quantityMilli: number): string {
    return new Intl.NumberFormat('es-VE', { maximumFractionDigits: 3 }).format(quantityMilli / 1000);
  }

  protected readonly currency = () => this.report()?.byMethod[0] ? 'VES' : 'VES';

  private static today(): string {
    return new Date().toLocaleDateString('sv-SE');
  }
}
