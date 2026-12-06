import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { AgentApi } from '../../core/agent-api';
import { AgentStatusStore } from '../../core/agent-status.store';
import { AuthStore } from '../../core/auth.store';
import {
  CartLineView,
  CartView,
  CatalogCategory,
  CatalogItem,
  EMPTY_CART,
  HeldCartView,
  PaymentMethodView,
  PaymentRequestDto,
} from '../../core/models';
import { formatMinor, parseEntry, parseWeight } from '../../core/money';
import { formatTime } from '../../core/dates';
import { bolivarsToUsdMinor } from '../../core/pricing';
import { ShiftStore } from '../../core/shift.store';
import { ShiftSheet } from '../shift/shift-sheet';
import { PaymentSheet } from './payment-sheet';
import { TicketModal } from './ticket-modal';
import { RouterLink } from '@angular/router';

/** A quién se le aplica el descuento: a una línea o a todo el carrito. */
interface DiscountTarget {
  lineId: string | null;
  label: string;
  currentBasisPoints: number;
}

@Component({
  selector: 'app-sale-page',
  imports: [PaymentSheet, ShiftSheet, TicketModal, RouterLink],
  templateUrl: './sale-page.html',
  styleUrl: './sale-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '(window:keydown)': 'onKey($event)',
  },
})
export class SalePage {
  private readonly api = inject(AgentApi);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly status = inject(AgentStatusStore);
  protected readonly auth = inject(AuthStore);
  protected readonly shift = inject(ShiftStore);

  protected readonly cart = signal<CartView>(EMPTY_CART);
  protected readonly items = signal<CatalogItem[]>([]);
  protected readonly categories = signal<CatalogCategory[]>([]);
  protected readonly search = signal('');
  protected readonly categoryId = signal<string | null>(null);
  protected readonly loading = signal(false);

  protected readonly busy = signal(false);
  protected readonly toast = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly clock = signal(SalePage.nowLabel());

  // Importe libre
  protected readonly freeOpen = signal(false);
  protected readonly entry = signal('');
  protected readonly keys = ['1', '2', '3', '4', '5', '6', '7', '8', '9', '0', ','];

  // Peso (productos por kilo)
  protected readonly weightOpen = signal<CatalogItem | null>(null);

  /** Línea que se está corrigiendo; si es null, el peso es de un producto nuevo. */
  protected readonly weightLine = signal<CartLineView | null>(null);
  protected readonly weightEntry = signal('');
  protected readonly scaleBusy = signal(false);

  // Descuento: de una línea o del carrito entero.
  protected readonly discountOpen = signal<DiscountTarget | null>(null);
  protected readonly discountEntry = signal('');
  protected readonly discountPresets = [0, 5, 10, 15, 20];

  // Cobro
  protected readonly payOpen = signal(false);
  protected readonly methods = signal<PaymentMethodView[]>([]);
  protected readonly payBusy = signal(false);
  protected readonly shiftOpen = signal(false);
  protected readonly lastSaleId = signal<string | null>(null);
  protected readonly ticketOpen = signal(false);
  protected readonly pulse = signal(false);

  // Ventas en espera
  protected readonly held = signal<HeldCartView[]>([]);
  protected readonly heldOpen = signal(false);
  protected readonly holdName = signal('');
  protected readonly heldBusy = signal(false);
  protected readonly heldError = signal<string | null>(null);
  protected readonly confirmingHeld = signal<string | null>(null);

  protected readonly fmt = formatMinor;
  protected readonly entryMinor = computed(() => parseEntry(this.entry()));
  protected readonly canAddFree = computed(() => (this.entryMinor() ?? 0) > 0);
  protected readonly offlineHoursLabel = computed(() => Math.round(this.status.offlineHours()));

  /** Gramos tecleados en la ventana de peso. */
  protected readonly weightGrams = computed(() => parseWeight(this.weightEntry()));

  protected readonly canAddWeight = computed(() => (this.weightGrams() ?? 0) > 0);

  /** Vista previa del total; el agente recalcula el importe real al agregar. */
  protected readonly weightTotal = computed(() => {
    const grams = this.weightGrams();
    const priceMinor = this.weightLine()?.unitPriceMinor ?? this.weightOpen()?.priceMinor;

    if (priceMinor === undefined || !grams) {
      return null;
    }

    return formatMinor(Math.round((priceMinor * grams) / 1000), this.cart().currency);
  });

  /** Peso actual de la línea que se corrige, para no arrancar de cero. */
  protected readonly editingWeight = computed(() => this.weightLine() !== null);

  protected readonly weightTitle = computed(
    () => this.weightOpen()?.name ?? this.weightLine()?.description ?? 'Pesar producto',
  );

  protected readonly weightUnitPrice = computed(
    () => this.weightLine()?.unitPriceMinor ?? this.weightOpen()?.priceMinor ?? 0,
  );

  /** Descuento general vigente: solo si todas las líneas comparten el mismo porcentaje. */
  protected readonly cartDiscountBp = computed(() => {
    const lines = this.cart().lines;

    if (lines.length === 0) {
      return 0;
    }

    const first = lines[0].discountBasisPoints;

    return lines.every((x) => x.discountBasisPoints === first) ? first : -1;
  });

  /** Equivalente en dólares del total, si el negocio decidió mostrarlo. */
  protected readonly usdTotalMinor = computed(() => {
    const rate = this.status.usdRate();
    const total = this.cart().totalMinor;

    if (this.status.cartCurrency() === 'Ves' || rate <= 0 || total <= 0) {
      return null;
    }

    return bolivarsToUsdMinor(total, rate);
  });

  /** Importe en la moneda de la vista: dólares solo si el modo es "solo dólares". */
  protected money(minor: number): string {
    const rate = this.status.usdRate();

    if (this.status.cartCurrency() === 'Usd' && rate > 0) {
      return formatMinor(bolivarsToUsdMinor(minor, rate), 'USD');
    }

    return formatMinor(minor, this.cart().currency);
  }

  /**
   * Precio de la tarjeta del catálogo: en dólares salvo en el modo "solo bolívares".
   * Es lo que se ve en góndola desde la caja; el total del carrito lleva la otra moneda.
   */
  protected priceLabel(priceMinor: number, currency: string): string {
    const rate = this.status.usdRate();

    if (this.status.cartCurrency() === 'Ves' || rate <= 0) {
      return formatMinor(priceMinor, currency);
    }

    return formatMinor(bolivarsToUsdMinor(priceMinor, rate), 'USD');
  }

  /** El total grande va en dólares si ese es el modo; en el resto, en bolívares. */
  protected totalPrimary(): string {
    return this.money(this.cart().totalMinor);
  }

  /** Solo en modo "ambos" se muestra el otro importe debajo del total. */
  protected totalSecondary(): string | null {
    const total = this.cart().totalMinor;
    const rate = this.status.usdRate();

    if (this.status.cartCurrency() !== 'Both' || rate <= 0 || total <= 0) {
      return null;
    }

    return `≈ ${formatMinor(bolivarsToUsdMinor(total, rate), 'USD')}`;
  }

  private readonly searchInput = viewChild<ElementRef<HTMLInputElement>>('searchInput');
  private searchTimer?: ReturnType<typeof setTimeout>;
  private toastTimer?: ReturnType<typeof setTimeout>;
  private searchSeq = 0;

  constructor() {
    void this.refreshCatalog();
    void this.loadCategories();
    void this.refreshCart();
    void this.refreshHeld();
    void this.shift.refresh();

    const clockTimer = setInterval(() => this.clock.set(SalePage.nowLabel()), 1000);
    this.destroyRef.onDestroy(() => {
      clearInterval(clockTimer);

      if (this.searchTimer) {
        clearTimeout(this.searchTimer);
      }

      if (this.toastTimer) {
        clearTimeout(this.toastTimer);
      }
    });
  }

  // ------------------------------------------------------------------- teclado

  protected onKey(event: KeyboardEvent): void {
    // La hoja de cobro tiene su propio manejador de teclado.
    if (this.payOpen()) {
      return;
    }

    // Con la lista de ventas en espera abierta, solo el cierre tiene sentido.
    if (this.heldOpen()) {
      if (event.key === 'Escape') {
        this.closeHeld();
      }

      return;
    }

    if (event.key === 'F2' || (event.key === '/' && !this.isTyping())) {
      event.preventDefault();
      this.focusSearch();
      return;
    }

    if (event.ctrlKey && event.key === 'Enter') {
      event.preventDefault();
      void this.openPayment();
      return;
    }

    // Con el descuento abierto, el teclado escribe en su campo.
    if (this.discountOpen()) {
      if (event.key === 'Escape') {
        this.closeDiscount();
      }

      return;
    }

    if (event.key === 'Escape') {
      if (this.weightOpen() || this.weightLine()) {
        this.closeWeight();
      } else if (this.freeOpen()) {
        this.closeFree();
      } else {
        this.search.set('');
        void this.refreshCatalog();
      }

      return;
    }

    // Con la ventana de peso abierta, el teclado escribe kilos.
    if (this.weightOpen() || this.weightLine()) {
      if (event.key.length === 1 && event.key >= '0' && event.key <= '9') {
        event.preventDefault();
        this.pressWeight(event.key);
        return;
      }

      if (event.key === ',' || event.key === '.') {
        event.preventDefault();
        this.pressWeight(',');
        return;
      }

      if (event.key === 'Backspace') {
        event.preventDefault();
        this.backspaceWeight();
        return;
      }

      if (event.key === 'Enter') {
        event.preventDefault();
        void this.addWeight();
        return;
      }

      return;
    }

    if (!this.freeOpen()) {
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
      return;
    }

    if (event.key === 'Enter') {
      event.preventDefault();
      void this.addFree();
    }
  }

  private isTyping(): boolean {
    const element = document.activeElement;
    return element instanceof HTMLInputElement || element instanceof HTMLTextAreaElement;
  }

  private focusSearch(): void {
    this.searchInput()?.nativeElement.focus();
    this.searchInput()?.nativeElement.select();
  }

  // ------------------------------------------------------------------ catálogo

  protected onSearchInput(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.search.set(value);

    if (this.searchTimer) {
      clearTimeout(this.searchTimer);
    }

    this.searchTimer = setTimeout(() => void this.refreshCatalog(), 140);
  }

  protected async onSearchKey(event: KeyboardEvent): Promise<void> {
    if (event.key !== 'Enter') {
      return;
    }

    event.preventDefault();

    const first = this.items()[0];
    if (!first) {
      return;
    }

    // Escanear un código y pulsar Enter agrega el producto: el lector escribe y confirma solo.
    await this.addItem(first);

    this.search.set('');
    const input = this.searchInput()?.nativeElement;
    if (input) {
      input.value = '';
    }

    void this.refreshCatalog();
  }

  protected selectCategory(id: string | null): void {
    this.categoryId.set(id);
    void this.refreshCatalog();
  }

  protected async refreshCatalog(): Promise<void> {
    const seq = ++this.searchSeq;
    this.loading.set(true);

    try {
      const items = await this.api.catalog(this.search(), this.categoryId());
      if (seq === this.searchSeq) {
        this.items.set(items);
      }
    } catch {
      if (seq === this.searchSeq) {
        this.items.set([]);
      }
    } finally {
      if (seq === this.searchSeq) {
        this.loading.set(false);
      }
    }
  }

  private async loadCategories(): Promise<void> {
    try {
      this.categories.set(await this.api.categories());
    } catch {
      this.categories.set([]);
    }
  }

  // ------------------------------------------------------------------- carrito

  protected addItem(item: CatalogItem): void {
    if (this.busy()) {
      return;
    }

    // Los productos que se venden por kilo necesitan el peso antes de entrar al carrito.
    if (item.saleUnit === 'Kilogram') {
      this.openWeight(item);
      return;
    }

    void this.run(async () => {
      this.cart.set(await this.api.addVariant(item.variantId));
      this.pulseTotal();
    });
  }

  protected async remove(lineId: string): Promise<void> {
    await this.run(async () => {
      this.cart.set(await this.api.removeLine(lineId));
      this.pulseTotal();
    });
  }

  protected async clear(): Promise<void> {
    await this.run(async () => this.cart.set(await this.api.clearCart()));
  }

  protected async openPayment(): Promise<void> {
    if (this.cart().count === 0 || this.busy() || this.payOpen()) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);

    try {
      this.methods.set(await this.api.paymentMethods());
      this.payOpen.set(true);
    } catch (exception) {
      this.error.set(SalePage.describeError(exception));
      this.clearToastLater();
    } finally {
      this.busy.set(false);
    }
  }

  protected closePayment(): void {
    this.payOpen.set(false);
  }

  protected async confirmPayment(payments: PaymentRequestDto[]): Promise<void> {
    if (this.payBusy() || payments.length === 0) {
      return;
    }

    this.payBusy.set(true);
    this.error.set(null);

    try {
      const sale = await this.api.checkout(payments);
      this.payOpen.set(false);
      this.cart.set(EMPTY_CART);
      this.lastSaleId.set(sale.saleId);
      this.showToast(`Venta ${formatMinor(sale.totalMinor, sale.currency)} cobrada`);
      await this.status.refresh();
      await this.shift.refresh();
    } catch (exception) {
      this.error.set(SalePage.describeError(exception));
      this.clearToastLater();
    } finally {
      this.payBusy.set(false);
    }
  }

  protected async refreshCart(): Promise<void> {
    try {
      this.cart.set(await this.api.cart());
    } catch {
      // El overlay de agente caído avisa.
    }
  }

  protected qty(quantityMilli: number): string {
    return new Intl.NumberFormat('es-VE', { maximumFractionDigits: 3 }).format(quantityMilli / 1000);
  }

  // ------------------------------------------------------------------- peso

  protected openWeight(item: CatalogItem): void {
    this.weightLine.set(null);
    this.weightEntry.set('');
    this.weightOpen.set(item);
  }

  protected editWeight(line: CartLineView): void {
    this.weightOpen.set(null);
    this.weightLine.set(line);
    this.weightEntry.set(SalePage.kilos(line.quantityMilli));
  }

  protected closeWeight(): void {
    this.weightOpen.set(null);
    this.weightLine.set(null);
    this.weightEntry.set('');
  }

  protected pressWeight(digit: string): void {
    const current = this.weightEntry();

    if (digit === ',') {
      if (current.includes(',')) {
        return;
      }

      this.weightEntry.set(current === '' ? '0,' : `${current},`);
      return;
    }

    if (current.includes(',')) {
      const decimals = current.split(',')[1] ?? '';
      if (decimals.length >= 3) {
        return;
      }
    }

    if (current.replace(',', '').length >= 6) {
      return;
    }

    this.weightEntry.set(current === '0' ? digit : current + digit);
  }

  protected backspaceWeight(): void {
    this.weightEntry.set(this.weightEntry().slice(0, -1));
  }

  protected async addWeight(): Promise<void> {
    const grams = this.weightGrams();

    if (!grams) {
      return;
    }

    const item = this.weightOpen();
    const line = this.weightLine();

    if (!item && !line) {
      return;
    }

    this.busy.set(true);
    this.error.set(null);

    try {
      if (line) {
        this.cart.set(await this.api.updateLine(line.lineId, { quantityMilli: grams }));
      } else {
        this.cart.set(await this.api.addVariant(item!.variantId, grams));
      }

      this.pulseTotal();
      this.closeWeight();
    } catch (exception) {
      this.error.set(SalePage.describeError(exception));
    } finally {
      this.busy.set(false);
    }
  }

  // --------------------------------------------------------------- cantidad

  /** Suma una unidad. Los productos por kilo abren el teclado de peso. */
  protected async increase(line: CartLineView): Promise<void> {
    if (this.busy()) {
      return;
    }

    if (line.salesUnit === 'Kilogram') {
      this.editWeight(line);
      return;
    }

    await this.changeQuantity(line, line.quantityMilli + 1000);
  }

  protected async decrease(line: CartLineView): Promise<void> {
    if (this.busy() || line.quantityMilli <= 1000) {
      return;
    }

    await this.changeQuantity(line, line.quantityMilli - 1000);
  }

  private async changeQuantity(line: CartLineView, quantityMilli: number): Promise<void> {
    this.busy.set(true);
    this.error.set(null);

    try {
      this.cart.set(await this.api.updateLine(line.lineId, { quantityMilli }));
      this.pulseTotal();
    } catch (exception) {
      this.error.set(SalePage.describeError(exception));
    } finally {
      this.busy.set(false);
    }
  }

  // -------------------------------------------------------------- descuento

  protected onDiscountTarget(event: Event): void {
    const lineId = (event.target as HTMLSelectElement).value || null;
    const line = lineId ? this.cart().lines.find((x) => x.lineId === lineId) : null;
    const current = line ? line.discountBasisPoints : this.cartDiscountBp();

    this.discountEntry.set(current > 0 ? String(current / 100).replace('.', ',') : '0');
    this.discountOpen.set({
      lineId,
      label: line?.description ?? 'Todo el carrito',
      currentBasisPoints: current > 0 ? current : 0,
    });
  }

  protected openCartDiscount(): void {
    const current = this.cartDiscountBp();

    this.discountEntry.set(current >= 0 ? String(current / 100).replace('.', ',') : '');
    this.discountOpen.set({
      lineId: null,
      label: 'Todo el carrito',
      currentBasisPoints: current > 0 ? current : 0,
    });
  }

  protected closeDiscount(): void {
    this.discountOpen.set(null);
    this.discountEntry.set('');
  }

  protected onDiscountInput(event: Event): void {
    this.discountEntry.set((event.target as HTMLInputElement).value);
  }

  protected setDiscountPreset(percent: number): void {
    this.discountEntry.set(percent === 0 ? '0' : String(percent));
  }

  protected isPreset(percent: number): boolean {
    const value = Number(this.discountEntry().replace(',', '.'));

    return Number.isFinite(value) && Math.round(value) === percent && this.discountEntry() !== '';
  }

  /** Acepta 10, 10,5 o 0. El total lo recalcula siempre el agente. */
  private discountBasisPoints(): number | null {
    const raw = this.discountEntry().trim().replace(',', '.');

    if (raw.length === 0) {
      return 0;
    }

    const value = Number(raw);

    if (!Number.isFinite(value) || value < 0 || value > 100) {
      return null;
    }

    return Math.round(value * 100);
  }

  protected async applyDiscount(): Promise<void> {
    const target = this.discountOpen();
    const basisPoints = this.discountBasisPoints();

    if (!target || basisPoints === null) {
      this.error.set('El descuento debe estar entre 0 y 100 %.');
      return;
    }

    this.busy.set(true);
    this.error.set(null);

    try {
      this.cart.set(
        target.lineId
          ? await this.api.updateLine(target.lineId, { discountBasisPoints: basisPoints })
          : await this.api.setCartDiscount(basisPoints),
      );

      this.pulseTotal();
      this.closeDiscount();
    } catch (exception) {
      this.error.set(SalePage.describeError(exception));
    } finally {
      this.busy.set(false);
    }
  }

  // ----------------------------------------------------------------- cajón

  protected async openDrawer(): Promise<void> {
    try {
      await this.api.openDrawer();
      this.toast.set('Cajón abierto.');
      setTimeout(() => this.toast.set(null), 2000);
    } catch (exception) {
      this.error.set(SalePage.describeError(exception));
    }
  }

  private static kilos(milli: number): string {
    return (milli / 1000).toFixed(3).replace(/\.?0+$/, '').replace('.', ',');
  }

  /** Pide el peso a la báscula y lo escribe en el campo, como si el cajero lo hubiera tecleado. */
  protected async readScale(): Promise<void> {
    if (this.scaleBusy()) {
      return;
    }

    this.scaleBusy.set(true);
    this.error.set(null);

    try {
      const { grams } = await this.api.readScale();

      // 6.000 g se escribe "6" y 6.250 g "6,25": se quitan los ceros que no aportan.
      const kilos = (grams / 1000).toFixed(3).replace(/\.?0+$/, '');

      this.weightEntry.set(kilos.replace('.', ','));
    } catch (exception) {
      this.error.set(SalePage.describeError(exception));
    } finally {
      this.scaleBusy.set(false);
    }
  }

  // -------------------------------------------------------------- importe libre

  protected openFree(): void {
    this.entry.set('');
    this.freeOpen.set(true);
  }

  protected closeFree(): void {
    this.freeOpen.set(false);
    this.entry.set('');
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

  protected async addFree(): Promise<void> {
    if (!this.canAddFree() || this.busy()) {
      return;
    }

    const minor = this.entryMinor()!;

    await this.run(async () => {
      this.cart.set(await this.api.addFreeAmount(minor, this.cart().currency));
      this.closeFree();
    });
  }

  protected openTicket(): void {
    if (this.lastSaleId()) {
      this.ticketOpen.set(true);
    }
  }

  protected openShiftPanel(): void {
    this.shiftOpen.set(true);
  }

  protected closeShiftPanel(): void {
    this.shiftOpen.set(false);
    void this.shift.refresh();
  }

  protected async lock(): Promise<void> {
    await this.auth.logout();
  }

  // ---------------------------------------------------------- ventas en espera

  protected async openHeld(): Promise<void> {
    this.heldError.set(null);
    this.holdName.set('');
    this.confirmingHeld.set(null);
    this.heldOpen.set(true);

    await this.refreshHeld();
  }

  protected closeHeld(): void {
    this.heldOpen.set(false);
  }

  protected onHoldName(event: Event): void {
    this.holdName.set((event.target as HTMLInputElement).value);
  }

  /** Aparta la venta actual: el carrito se vacía para atender a la siguiente persona. */
  protected async holdCurrent(): Promise<void> {
    if (this.cart().count === 0) {
      this.heldError.set('El carrito está vacío.');
      return;
    }

    this.heldBusy.set(true);
    this.heldError.set(null);

    try {
      const result = await this.api.holdCart(this.holdName().trim() || null);

      this.cart.set(result.cart);
      this.held.set(result.held);
      this.holdName.set('');
      this.heldOpen.set(false);
      this.showToast('Venta guardada en espera.');
    } catch (exception) {
      this.heldError.set(SalePage.describeError(exception));
    } finally {
      this.heldBusy.set(false);
    }
  }

  protected async resumeHeld(item: HeldCartView): Promise<void> {
    this.heldBusy.set(true);
    this.heldError.set(null);

    try {
      this.cart.set(await this.api.resumeHeldCart(item.cartId));
      this.heldOpen.set(false);
      this.pulseTotal();
    } catch (exception) {
      this.heldError.set(SalePage.describeError(exception));
    } finally {
      this.heldBusy.set(false);
    }
  }

  protected askDiscardHeld(cartId: string): void {
    this.confirmingHeld.set(cartId);
  }

  protected cancelDiscardHeld(): void {
    this.confirmingHeld.set(null);
  }

  protected async discardHeld(cartId: string): Promise<void> {
    this.heldBusy.set(true);
    this.heldError.set(null);

    try {
      await this.api.discardHeldCart(cartId);
      this.confirmingHeld.set(null);
      await this.refreshHeld();
    } catch (exception) {
      this.heldError.set(SalePage.describeError(exception));
    } finally {
      this.heldBusy.set(false);
    }
  }

  protected heldAgo(value: string): string {
    const minutes = Math.max(0, Math.round((Date.now() - new Date(value).getTime()) / 60_000));

    if (minutes < 1) {
      return 'ahora';
    }

    if (minutes < 60) {
      return `hace ${minutes} min`;
    }

    return `hace ${Math.round(minutes / 60)} h`;
  }

  private async refreshHeld(): Promise<void> {
    try {
      this.held.set(await this.api.heldCarts());
    } catch {
      // Si el agente no responde, la pantalla ya avisa con el overlay.
    }
  }

  /**
   * Abre la pantalla del cliente en una ventana aparte, para arrastrarla al segundo monitor.
   * Si ya está abierta, la trae al frente en vez de duplicarla.
   */
  protected openCustomerDisplay(): void {
    window.open('/pantalla', 'pos-pantalla-cliente', 'width=1280,height=800');
  }

  protected retry(): void {
    void this.status.refresh();
    void this.refreshCart();
    void this.refreshCatalog();
  }

  // ------------------------------------------------------------------ helpers

  /** Color estable por categoría: el mismo nombre siempre devuelve el mismo tono. */
  protected categoryColor(name: string | null): string {
    if (!name) {
      return 'transparent';
    }

    let hash = 0;

    for (const character of name) {
      hash = (hash * 31 + character.charCodeAt(0)) % 360;
    }

    return `hsl(${hash} 62% 48%)`;
  }

  private pulseTotal(): void {
    this.pulse.set(false);

    if (typeof requestAnimationFrame !== 'function') {
      return;
    }

    requestAnimationFrame(() => this.pulse.set(true));
  }

  private async run(action: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);

    try {
      await action();
    } catch (exception) {
      this.error.set(SalePage.describeError(exception));
      this.clearToastLater();
    } finally {
      this.busy.set(false);
    }
  }

  private showToast(message: string): void {
    this.toast.set(message);
    this.clearToastLater();
  }

  private clearToastLater(): void {
    if (this.toastTimer) {
      clearTimeout(this.toastTimer);
    }

    this.toastTimer = setTimeout(() => {
      this.toast.set(null);
      this.error.set(null);
    }, 2600);
  }

  private static describeError(exception: unknown): string {
    const status = (exception as { status?: number })?.status;
    const body = (exception as { error?: { detail?: string; title?: string } })?.error;
    const title = body?.title;

    if (title === 'vuelto_requiere_efectivo') {
      return 'El vuelto solo se entrega en efectivo.';
    }

    if (title === 'pago_insuficiente') {
      return 'El pago no cubre el total de la venta.';
    }

    if (title === 'pagos_requeridos') {
      return 'Elige un medio de pago.';
    }

    if (title === 'moneda_distinta') {
      return 'El carrito está en otra moneda. Vacíalo para cambiarla.';
    }

    // El agente explica el motivo real (venta en curso, tope de ventas en espera, carrito vacío).
    if (body?.detail) {
      return body.detail;
    }

    if (status === 401) {
      return 'Token del agente inválido. Reinicia el servicio de la caja.';
    }

    if (status === 404) {
      return 'Ese producto o medio de pago ya no existe en esta caja.';
    }

    return 'No se pudo completar la operación. Revisa el agente local.';
  }

  private static nowLabel(): string {
    return formatTime();
  }
}
