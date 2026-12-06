import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { AgentApi } from '../../core/agent-api';
import {
  AdminProductRow,
  ImportResult,
  ProductPayload,
} from '../../core/models';
import { formatMinor, parseEntry } from '../../core/money';
import { convertToBolivars } from '../../core/pricing';

interface FormVariant {
  id: string | null;
  name: string;
  sku: string;
  barcode: string;
  mode: 'FixedVes' | 'FromUsd' | 'FromEur';
  saleUnit: 'Unit' | 'Kilogram';
  price: string;
  reference: string;
}

/**
 * Alta, edición, baja e importación de productos.
 *
 * Cada producto puede tener varias presentaciones; se editan en la misma pantalla y las que se
 * quitan se desactivan, nunca se borran.
 */
@Component({
  selector: 'app-products-page',
  templateUrl: './products-page.html',
  styleUrl: './products-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ProductsPage implements OnInit {
  private readonly api = inject(AgentApi);

  protected readonly rows = signal<AdminProductRow[]>([]);
  protected readonly search = signal('');
  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly formOpen = signal(false);
  protected readonly editingId = signal<string | null>(null);
  protected readonly fName = signal('');
  protected readonly fTracks = signal(true);
  protected readonly fVariants = signal<FormVariant[]>([]);
  protected readonly saving = signal(false);
  protected readonly formError = signal<string | null>(null);

  protected readonly importOpen = signal(false);
  protected readonly csv = signal('');
  protected readonly importResult = signal<ImportResult | null>(null);

  protected readonly confirming = signal<string | null>(null);

  protected readonly usdRate = signal(0);
  protected readonly eurRate = signal(0);
  protected readonly roundingMinor = signal(10);

  protected readonly fmt = formatMinor;

  protected readonly hasSku = computed(() => this.rows().some((x) => !!x.sku));

  protected readonly filtered = computed(() => {    const term = this.search().trim().toLowerCase();

    if (!term) {
      return this.rows();
    }

    return this.rows().filter(
      (row) =>
        row.name.toLowerCase().includes(term) ||
        (row.sku ?? '').toLowerCase().includes(term) ||
        (row.barcode ?? '').includes(term),
    );
  });

  ngOnInit(): void {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);

    try {
      const [rows, settings] = await Promise.all([
        this.api.adminProducts(true),
        this.api.settings(),
      ]);

      this.rows.set(rows);
      this.usdRate.set(settings.rates.find((x) => x.source === 'BcvUsd')?.rate ?? 0);
      this.eurRate.set(settings.rates.find((x) => x.source === 'BcvEur')?.rate ?? 0);
      this.roundingMinor.set(settings.roundingMinor);
    } catch (exception) {
      this.error.set('No se pudo cargar el catálogo. Revisa el agente local.');
    } finally {
      this.loading.set(false);
    }
  }

  protected onSearch(event: Event): void {
    this.search.set((event.target as HTMLInputElement).value);
  }

  protected openNew(): void {
    this.editingId.set(null);
    this.fName.set('');
    this.fTracks.set(true);
    this.fVariants.set([
      {
        id: null,
        name: '',
        sku: '',
        barcode: '',
        mode: 'FixedVes',
        saleUnit: 'Unit',
        price: '',
        reference: '',
      },
    ]);
    this.formError.set(null);
    this.formOpen.set(true);
  }

  protected openEdit(row: AdminProductRow): void {
    const siblings = this.rows().filter((x) => x.productId === row.productId);

    this.editingId.set(row.productId);
    this.fName.set(row.name);
    this.fTracks.set(row.tracksStock);
    this.fVariants.set(
      siblings.map((x) => ({
        id: x.variantId,
        name: x.variantName ?? '',
        sku: x.sku ?? '',
        barcode: x.barcode ?? '',
        mode: (x.priceMode as FormVariant['mode']) ?? 'FixedVes',
        saleUnit: (x.saleUnit as FormVariant['saleUnit']) ?? 'Unit',
        price:
          x.priceMode === 'FixedVes' ? (x.priceMinor / 100).toFixed(2).replace('.', ',') : '',
        reference:
          x.priceMode === 'FixedVes'
            ? ''
            : (x.referenceMinor / 100).toFixed(2).replace('.', ','),
      })),
    );
    this.formError.set(null);
    this.formOpen.set(true);
  }

  protected closeForm(): void {
    this.formOpen.set(false);
  }

  protected updateField(field: 'name', event: Event): void {
    const target = event.target as HTMLInputElement | HTMLSelectElement;

    if (field === 'name') {
      this.fName.set(target.value);
    }
  }

  protected updateVariant(index: number, field: keyof FormVariant, event: Event): void {
    const value = (event.target as HTMLInputElement).value;

    this.fVariants.update((variants) =>
      variants.map((variant, i) => (i === index ? { ...variant, [field]: value } : variant)),
    );
  }

  protected addVariant(): void {
    this.fVariants.update((variants) => [
      ...variants,
      {
        id: null,
        name: '',
        sku: '',
        barcode: '',
        mode: 'FixedVes',
        saleUnit: 'Unit',
        price: '',
        reference: '',
      },
    ]);
  }

  protected removeVariant(index: number): void {
    this.fVariants.update((variants) => variants.filter((_, i) => i !== index));
  }

  /** Al cambiar el modo se limpia el precio: 10 Bs y 10 USD no son lo mismo. */
  protected updateVariantMode(index: number, event: Event): void {
    const mode = (event.target as HTMLSelectElement).value as FormVariant['mode'];

    this.fVariants.update((variants) =>
      variants.map((variant, i) =>
        i === index ? { ...variant, mode, price: '', reference: '' } : variant,
      ),
    );
  }

  /** Unidad de venta: por unidad o por kilo. El precio pasa a ser por kilo. */
  protected updateVariantUnit(index: number, event: Event): void {
    const saleUnit = (event.target as HTMLSelectElement).value as FormVariant['saleUnit'];

    this.fVariants.update((variants) =>
      variants.map((variant, i) => (i === index ? { ...variant, saleUnit } : variant)),
    );
  }

  /** Vista previa en Bs de un precio referenciado en divisa. */
  protected variantPreview(variant: FormVariant): string | null {
    if (variant.mode === 'FixedVes') {
      return null;
    }

    const reference = parseEntry(variant.reference);

    if (!reference) {
      return null;
    }

    const rate = variant.mode === 'FromUsd' ? this.usdRate() : this.eurRate();

    if (!rate) {
      return 'Sin tasa cargada';
    }

    return formatMinor(convertToBolivars(reference, rate, this.roundingMinor()), 'VES');
  }

  protected pricePlaceholder(mode: FormVariant['mode'], unit: FormVariant['saleUnit']): string {
    const byWeight = unit === 'Kilogram';

    if (mode === 'FixedVes') {
      return byWeight ? '0,00 /kg' : '0,00';
    }

    return byWeight
      ? mode === 'FromUsd'
        ? 'USD /kg'
        : 'EUR /kg'
      : mode === 'FromUsd'
        ? 'USD'
        : 'EUR';
  }

  /** Bajo el precio en la tabla: en qué divisa está referenciado el producto. */
  protected priceSource(row: AdminProductRow): string | null {
    if (row.priceMode === 'FromUsd') {
      return `USD ${(row.referenceMinor / 100).toFixed(2).replace('.', ',')}`;
    }

    if (row.priceMode === 'FromEur') {
      return `EUR ${(row.referenceMinor / 100).toFixed(2).replace('.', ',')}`;
    }

    return null;
  }

  protected async save(): Promise<void> {
    const rows = this.fVariants();

    // Una fila completamente vacía no es una presentación: si el cajero pulsó "+ Agregar"
    // por error, no debe impedir guardar el producto.
    const variants = rows.filter(
      (x) =>
        x.name.trim() ||
        x.sku.trim() ||
        x.barcode.trim() ||
        x.price.trim() ||
        x.reference.trim(),
    );

    if (!this.fName().trim()) {
      this.formError.set('El nombre es obligatorio.');
      return;
    }

    if (variants.length === 0) {
      this.formError.set('Agrega al menos una presentación con su precio.');
      return;
    }

    const invalida = variants.find((x) =>
      x.mode === 'FixedVes' ? !parseEntry(x.price) : !parseEntry(x.reference),
    );

    if (invalida) {
      const numero = rows.indexOf(invalida) + 1;

      this.formError.set(
        invalida.mode === 'FixedVes'
          ? `Falta el precio en bolívares de la presentación ${numero}.`
          : `Falta el precio en ${invalida.mode === 'FromUsd' ? 'dólares' : 'euros'} de la presentación ${numero}.`,
      );
      return;
    }

    const payload: ProductPayload = {
      name: this.fName().trim(),
      categoryId: null,
      taxRateId: null,
      tracksStock: this.fTracks(),
      variants: variants.map((x) => ({
        id: x.id,
        name: x.name.trim() || null,
        sku: x.sku.trim() || null,
        barcode: x.barcode.trim() || null,
        priceMinor: x.mode === 'FixedVes' ? (parseEntry(x.price) ?? 0) : 0,
        currency: 'VES',
        priceMode: x.mode,
        referenceMinor: x.mode === 'FixedVes' ? 0 : (parseEntry(x.reference) ?? 0),
        saleUnit: x.saleUnit,
      })),
    };

    this.saving.set(true);
    this.formError.set(null);

    try {
      const id = this.editingId();

      if (id) {
        await this.api.updateProduct(id, payload);
      } else {
        await this.api.createProduct(payload);
      }

      this.formOpen.set(false);
      await this.load();
    } catch (exception) {
      this.formError.set(ProductsPage.describe(exception));
    } finally {
      this.saving.set(false);
    }
  }

  protected askDelete(productId: string): void {
    this.confirming.set(productId);
  }

  protected cancelDelete(): void {
    this.confirming.set(null);
  }

  protected async confirmDelete(productId: string): Promise<void> {
    try {
      await this.api.deactivateProduct(productId);
      this.confirming.set(null);
      await this.load();
    } catch {
      this.error.set('No se pudo dar de baja el producto.');
    }
  }

  protected openImport(): void {
    this.csv.set('');
    this.importResult.set(null);
    this.importOpen.set(true);
  }

  protected closeImport(): void {
    this.importOpen.set(false);
  }

  protected onCsv(event: Event): void {
    this.csv.set((event.target as HTMLTextAreaElement).value);
  }

  protected async runImport(): Promise<void> {
    try {
      const result = await this.api.importProducts(this.csv());
      this.importResult.set(result);
      await this.load();
    } catch (exception) {
      this.importResult.set({ created: 0, updated: 0, skipped: 0, errors: [ProductsPage.describe(exception)] });
    }
  }

  protected activeLabel(row: AdminProductRow): string {
    return row.isActive ? 'Activo' : 'Inactivo';
  }

  private static describe(exception: unknown): string {
    const body = (exception as { error?: { detail?: string; title?: string } })?.error;

    if (body?.title === 'sin_permiso') {
      return 'Solo el administrador o un supervisor pueden modificar el catálogo.';
    }

    return body?.detail ?? 'No se pudo guardar el producto.';
  }
}
