import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { AgentApi } from '../../core/agent-api';
import { BusinessSettingsView, ExchangeRateView, PrinterStatusView, RateSyncView, ScaleStatusView, SettingsPayload } from '../../core/models';
import { formatMinor, formatRate, parseRate } from '../../core/money';
import { formatDateTime } from '../../core/dates';
import { convertToBolivars } from '../../core/pricing';
import {
  formatRifBody,
  isValidRif,
  rifDigits,
  rifTypes as buildRifTypes,
  rifValue,
  splitRif,
} from '../../core/rif';

interface RateCard {
  source: 'BcvUsd' | 'BcvEur';
  label: string;
  symbol: string;
  current: ExchangeRateView | null;
}

/**
 * Ajustes del negocio y tasas del BCV.
 *
 * La tasa no es un adorno: el catálogo referencia precios en divisa y cada producto se cobra en
 * bolívares a la tasa vigente. Al guardar una tasa nueva, los precios en góndola cambian solos.
 */
@Component({
  selector: 'app-settings-page',
  templateUrl: './settings-page.html',
  styleUrl: './settings-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SettingsPage implements OnInit {
  private readonly api = inject(AgentApi);

  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly savingBusiness = signal(false);
  protected readonly savingRate = signal<string | null>(null);

  /** Sección visible: lo que casi nunca se toca, separado por tema. */
  protected readonly tab = signal<'negocio' | 'impuestos' | 'monedas' | 'equipos'>('negocio');

  protected readonly name = signal('');
  protected readonly rifType = signal('J');
  protected readonly rifCode = signal('');
  protected readonly phone = signal('');
  protected readonly address = signal('');
  protected readonly footer = signal('');
  protected readonly taxIncluded = signal(true);
  protected readonly rounding = signal(10);
  protected readonly taxPercent = signal('16');
  protected readonly displayCurrency = signal<'Ves' | 'Usd' | 'Both'>('Both');
  protected readonly cartCurrency = signal<'Ves' | 'Usd' | 'Both'>('Both');

  protected readonly rifTypes = computed(() => buildRifTypes(this.rifType()));
  protected readonly rifBody = computed(() => formatRifBody(this.rifCode()));

  protected readonly usdInput = signal('');
  protected readonly eurInput = signal('');

  protected readonly rates = signal<ExchangeRateView[]>([]);
  protected readonly roundingMinor = signal(10);
  protected readonly rateSync = signal<RateSyncView | null>(null);
  protected readonly syncing = signal(false);

  // Equipos: impresora térmica y báscula. Sin hardware configurado el POS vende igual.
  protected readonly printer = signal<PrinterStatusView | null>(null);
  protected readonly scale = signal<ScaleStatusView | null>(null);
  protected readonly testingPrint = signal(false);
  protected readonly equipmentNotice = signal<string | null>(null);
  protected readonly scaleGrams = signal('6000');
  protected readonly readingScale = signal(false);
  protected readonly scaleRead = signal<number | null>(null);
  protected readonly simulating = signal(false);

  protected readonly fmt = formatMinor;
  protected readonly fmtRate = formatRate;

  protected readonly cards = computed<RateCard[]>(() => {
    const all = this.rates();

    return [
      { source: 'BcvUsd', label: 'Dólar BCV', symbol: 'USD', current: all.find((x) => x.source === 'BcvUsd') ?? null },
      { source: 'BcvEur', label: 'Euro BCV', symbol: 'EUR', current: all.find((x) => x.source === 'BcvEur') ?? null },
    ];
  });

  /** Referencia visible: qué costaría un producto de 10,00 en la divisa. */
  protected readonly previewUsd = computed(() => this.preview(this.cards()[0].current?.rate ?? 0));
  protected readonly previewEur = computed(() => this.preview(this.cards()[1].current?.rate ?? 0));

  ngOnInit(): void {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);

    try {
      const settings = await this.api.settings();
      this.apply(settings);
    } catch {
      this.error.set('No se pudieron cargar los ajustes. Revisa el agente local.');
    } finally {
      this.loading.set(false);
    }
  }

  protected onName(event: Event): void {
    this.name.set((event.target as HTMLInputElement).value);
  }

  protected onTaxId(event: Event): void {
    const input = event.target as HTMLInputElement;
    const digits = rifDigits(input.value);

    this.rifCode.set(digits);
    input.value = formatRifBody(digits);
  }

  protected onRifType(event: Event): void {
    this.rifType.set((event.target as HTMLSelectElement).value);
  }

  protected onPhone(event: Event): void {
    this.phone.set((event.target as HTMLInputElement).value);
  }

  protected onAddress(event: Event): void {
    this.address.set((event.target as HTMLTextAreaElement).value);
  }

  protected onFooter(event: Event): void {
    this.footer.set((event.target as HTMLInputElement).value);
  }

  protected onTaxIncluded(event: Event): void {
    this.taxIncluded.set((event.target as HTMLInputElement).checked);
  }

  protected onRounding(event: Event): void {
    this.rounding.set(Number((event.target as HTMLSelectElement).value));
  }

  protected onTaxPercent(event: Event): void {
    this.taxPercent.set((event.target as HTMLInputElement).value);
  }

  protected onDisplayCurrency(event: Event): void {
    this.displayCurrency.set(
      (event.target as HTMLSelectElement).value as 'Ves' | 'Usd' | 'Both',
    );
  }

  protected onCartCurrency(event: Event): void {
    this.cartCurrency.set(
      (event.target as HTMLSelectElement).value as 'Ves' | 'Usd' | 'Both',
    );
  }

  protected onUsdInput(event: Event): void {
    this.usdInput.set((event.target as HTMLInputElement).value);
  }

  protected onEurInput(event: Event): void {
    this.eurInput.set((event.target as HTMLInputElement).value);
  }

  protected async saveBusiness(): Promise<void> {
    this.error.set(null);
    this.notice.set(null);

    if (!this.name().trim()) {
      this.error.set('El nombre del negocio es obligatorio.');
      return;
    }

    if (this.rifCode().length > 0 && !isValidRif(this.rifCode())) {
      this.error.set('El RIF lleva 8 dígitos y el verificador: 9 en total.');
      return;
    }

    const taxPercent = this.parseTaxPercent();

    if (taxPercent === null) {
      this.error.set('El IVA debe ser un número entre 0 y 100.');
      return;
    }

    const payload: SettingsPayload = {
      name: this.name().trim(),
      taxId: rifValue(this.rifType(), this.rifCode()),
      address: this.address().trim() || null,
      phone: this.phone().trim() || null,
      pricesIncludeTax: this.taxIncluded(),
      roundingMinor: this.rounding(),
      ticketFooter: this.footer().trim() || null,
      displayCurrency: this.displayCurrency(),
      cartCurrency: this.cartCurrency(),
      taxRatePercent: taxPercent,
    };

    this.savingBusiness.set(true);

    try {
      this.apply(await this.api.updateSettings(payload));
      this.notice.set('Datos del negocio guardados. Saldrán así en el próximo ticket.');
    } catch (exception) {
      this.error.set(SettingsPage.describe(exception, 'No se pudieron guardar los ajustes.'));
    } finally {
      this.savingBusiness.set(false);
    }
  }

  protected async saveRate(source: 'BcvUsd' | 'BcvEur'): Promise<void> {
    this.error.set(null);
    this.notice.set(null);

    const raw = source === 'BcvUsd' ? this.usdInput() : this.eurInput();
    const rate = parseRate(raw);

    if (rate === null) {
      this.error.set('Escribe una tasa válida, por ejemplo 36,5432.');
      return;
    }

    this.savingRate.set(source);

    try {
      const settings = await this.api.setRate(source, rate);
      this.apply(settings);

      if (source === 'BcvUsd') {
        this.usdInput.set('');
      } else {
        this.eurInput.set('');
      }

      const nombre = source === 'BcvUsd' ? 'dólar' : 'euro';
      this.notice.set(
        `Tasa del ${nombre} actualizada. Los productos con precio en ${source === 'BcvUsd' ? 'USD' : 'EUR'} ya se cobran a la nueva tasa.`,
      );
    } catch (exception) {
      this.error.set(SettingsPage.describe(exception, 'No se pudo actualizar la tasa.'));
    } finally {
      this.savingRate.set(null);
    }
  }

  protected rateDate(rate: ExchangeRateView | null): string {
    if (!rate) {
      return 'Sin cargar';
    }

    try {
      return formatDateTime(rate.effectiveFrom, {
        day: '2-digit',
        month: 'short',
        year: 'numeric',
        hour: '2-digit',
        minute: '2-digit',
      });
    } catch {
      return rate.effectiveFrom;
    }
  }

  /**
   * Consulta el BCV ahora mismo. El agente también lo hace solo cada hora; esto es el botón para
   * no tener que esperar, y sirve para comprobar la conexión.
   */
  protected async syncNow(): Promise<void> {
    this.error.set(null);
    this.notice.set(null);
    this.syncing.set(true);

    try {
      const result = await this.api.syncRates();
      this.apply(result.settings);

      if (result.error) {
        this.error.set(`El BCV no respondió: ${result.error}`);
      } else if (result.changed) {
        this.notice.set(
          'Tasas actualizadas desde el BCV. Los precios en dólares y euros ya se recalcularon.',
        );
      } else {
        this.notice.set('El BCV no publicó cambios: la tasa vigente sigue igual.');
      }
    } catch {
      this.error.set('No se pudo consultar el BCV. Revisa la conexión a internet de esta caja.');
    } finally {
      this.syncing.set(false);
    }
  }

  protected syncStatusLabel(): string {
    const sync = this.rateSync();

    if (!sync) {
      return 'Sin información';
    }

    return sync.enabled
      ? `Automática · consulta cada ${sync.intervalMinutes} min`
      : 'Automática desactivada: carga manual';
  }

  protected lastSyncLabel(): string {
    const sync = this.rateSync();

    if (!sync?.lastSuccessAt) {
      return 'Todavía no se ha actualizado desde el BCV';
    }

    try {
      const label = formatDateTime(sync.lastSuccessAt, {
        day: '2-digit',
        month: 'short',
        hour: '2-digit',
        minute: '2-digit',
      });

      return `Última lectura del BCV: ${label}`;
    } catch {
      return 'Última lectura del BCV: reciente';
    }
  }

  protected preview(rate: number): string | null {
    if (!rate) {
      return null;
    }

    return this.fmt(convertToBolivars(1000, rate, this.roundingMinor()), 'VES');
  }

  // ------------------------------------------------------------------ equipos

  /** Abre la pestaña de equipos y refresca el estado real de la caja. */
  protected showEquipment(): void {
    this.tab.set('equipos');
    void this.loadEquipment();
  }

  protected async loadEquipment(): Promise<void> {
    try {
      const [printer, scale] = await Promise.all([this.api.printerStatus(), this.api.scaleStatus()]);

      this.printer.set(printer);
      this.scale.set(scale);
    } catch {
      this.error.set('No se pudo consultar el estado de la impresora o la báscula.');
    }
  }

  /** Ticket corto de prueba: valida el ancho, la letra y el cajón sin vender nada. */
  protected async testPrint(): Promise<void> {
    this.error.set(null);
    this.equipmentNotice.set(null);
    this.testingPrint.set(true);

    try {
      const result = await this.api.printTest();

      this.equipmentNotice.set(
        `Ticket de prueba enviado (${result.bytes} bytes) a ${result.target}.`,
      );

      await this.loadEquipment();
    } catch (exception) {
      this.error.set(SettingsPage.describe(exception, 'No se pudo imprimir la prueba.'));
    } finally {
      this.testingPrint.set(false);
    }
  }

  protected onScaleGrams(event: Event): void {
    this.scaleGrams.set((event.target as HTMLInputElement).value);
  }

  /** Fija el peso de la báscula simulada, para ensayar la venta por kilo. */
  protected async simulateScale(): Promise<void> {
    this.error.set(null);
    this.equipmentNotice.set(null);

    const grams = Number(this.scaleGrams().replace(/\D/g, ''));

    if (!Number.isInteger(grams) || grams <= 0) {
      this.error.set('Escribe un peso en gramos, por ejemplo 2500.');
      return;
    }

    this.simulating.set(true);

    try {
      await this.api.simulateScale(grams);
      this.scaleRead.set(null);
      this.equipmentNotice.set(`La báscula simulada queda en ${grams} g.`);
    } catch (exception) {
      this.error.set(SettingsPage.describe(exception, 'No se pudo fijar el peso.'));
    } finally {
      this.simulating.set(false);
    }
  }

  protected async readScale(): Promise<void> {
    this.error.set(null);
    this.scaleRead.set(null);
    this.readingScale.set(true);

    try {
      const { grams } = await this.api.readScale();
      this.scaleRead.set(grams);
    } catch (exception) {
      this.error.set(SettingsPage.describe(exception, 'La báscula no respondió.'));
    } finally {
      this.readingScale.set(false);
    }
  }

  protected scaleLabel(): string {
    return this.scale()?.enabled ? 'Conectada' : 'Sin báscula: el peso se teclea';
  }

  protected printerLabel(): string {
    const printer = this.printer();

    if (!printer) {
      return 'Sin información';
    }

    return printer.enabled ? 'Configurada' : 'Sin impresora: se usa el diálogo del sistema';
  }

  protected lastSentLabel(): string {
    const last = this.printer()?.lastSentAt;

    if (!last) {
      return 'Todavía no ha impreso en esta sesión';
    }

    try {
      return formatDateTime(last, {
        day: '2-digit',
        month: 'short',
        hour: '2-digit',
        minute: '2-digit',
        second: '2-digit',
      });
    } catch {
      return last;
    }
  }

  private apply(settings: BusinessSettingsView): void {
    this.name.set(settings.name);

    const rif = splitRif(settings.taxId);
    this.rifType.set(rif.type);
    this.rifCode.set(rif.digits);

    this.phone.set(settings.phone ?? '');
    this.address.set(settings.address ?? '');
    this.footer.set(settings.ticketFooter ?? '');
    this.taxIncluded.set(settings.pricesIncludeTax);
    this.rounding.set(settings.roundingMinor);
    this.taxPercent.set(String(settings.taxRatePercent).replace('.', ','));
    this.displayCurrency.set(settings.displayCurrency);
    this.cartCurrency.set(settings.cartCurrency);
    this.roundingMinor.set(settings.roundingMinor);
    this.rates.set(settings.rates);
    this.rateSync.set(settings.rateSync);
  }

  /** 16 → 16; acepta coma decimal y rechaza fuera de rango. */
  private parseTaxPercent(): number | null {
    const raw = this.taxPercent().trim().replace(',', '.');

    if (raw.length === 0) {
      return null;
    }

    const value = Number(raw);

    return Number.isFinite(value) && value >= 0 && value <= 100 ? value : null;
  }

  private static describe(exception: unknown, fallback: string): string {    const body = (exception as { error?: { detail?: string; title?: string } })?.error;

    if (body?.title === 'sin_permiso') {
      return 'Solo el administrador o un supervisor pueden cambiar los ajustes.';
    }

    return body?.detail ?? fallback;
  }
}
