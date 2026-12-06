import { HttpClient, HttpHeaders, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AGENT } from './config';
import { AgentHealth, AdminProductRow, BusinessSettingsView, CartView, CatalogCategory, CatalogItem, DayReport, DisplayView, HeldCartView, HoldResult, ImportResult, PaymentMethodView, PaymentRequestDto, PrinterStatusView, ProductPayload, RateSyncResponse, ReturnPayload, SaleDetail, SaleResult, SaleRow, ScaleStatusView, SettingsPayload, SetupPayload, SetupStatus, ShiftView, TaxRateView, TicketDocument, UserRow } from './models';

/**
 * Cliente de la API local del POS Agent.
 *
 * El navegador nunca calcula importes: envía qué producto o qué importe, y recibe el carrito
 * ya calculado por el agente, que es quien tiene las reglas.
 */
@Injectable({ providedIn: 'root' })
export class AgentApi {
  private readonly http = inject(HttpClient);

  private readonly headers = new HttpHeaders({
    'X-Agent-Token': AGENT.token,
  });

  private readonly options = { headers: this.headers };

  health(): Promise<AgentHealth> {
    return firstValueFrom(this.http.get<AgentHealth>(`${AGENT.baseUrl}/health`));
  }

  catalog(search?: string, categoryId?: string | null, limit = 60): Promise<CatalogItem[]> {
    let params = new HttpParams().set('limit', limit);

    if (search) {
      params = params.set('search', search);
    }

    if (categoryId) {
      params = params.set('categoryId', categoryId);
    }

    return firstValueFrom(
      this.http.get<CatalogItem[]>(`${AGENT.baseUrl}/catalog`, { ...this.options, params }),
    );
  }

  categories(): Promise<CatalogCategory[]> {
    return firstValueFrom(
      this.http.get<CatalogCategory[]>(`${AGENT.baseUrl}/catalog/categories`, this.options),
    );
  }

  cart(): Promise<CartView> {
    return firstValueFrom(this.http.get<CartView>(`${AGENT.baseUrl}/cart`, this.options));
  }

  addVariant(variantId: string, quantityMilli = 1000): Promise<CartView> {
    return firstValueFrom(
      this.http.post<CartView>(
        `${AGENT.baseUrl}/cart/lines`,
        { variantId, quantityMilli },
        this.options,
      ),
    );
  }

  addFreeAmount(amountMinor: number, currency: string, description = 'Importe libre'): Promise<CartView> {
    return firstValueFrom(
      this.http.post<CartView>(
        `${AGENT.baseUrl}/cart/lines`,
        { amountMinor, currency, description },
        this.options,
      ),
    );
  }

  removeLine(lineId: string): Promise<CartView> {
    return firstValueFrom(
      this.http.delete<CartView>(`${AGENT.baseUrl}/cart/lines/${lineId}`, this.options),
    );
  }

  clearCart(): Promise<CartView> {
    return firstValueFrom(this.http.delete<CartView>(`${AGENT.baseUrl}/cart`, this.options));
  }

  /** Cambia cantidad y/o descuento de una línea. El agente recalcula el total. */
  updateLine(
    lineId: string,
    payload: { quantityMilli?: number; discountBasisPoints?: number },
  ): Promise<CartView> {
    return firstValueFrom(
      this.http.patch<CartView>(`${AGENT.baseUrl}/cart/lines/${lineId}`, payload, this.options),
    );
  }

  /** Descuento general: reemplaza el de todas las líneas. */
  setCartDiscount(discountBasisPoints: number): Promise<CartView> {
    return firstValueFrom(
      this.http.patch<CartView>(
        `${AGENT.baseUrl}/cart/discount`,
        { discountBasisPoints },
        this.options,
      ),
    );
  }

  // ------------------------------------------------------------------ ventas

  sales(date: string | null = null, limit = 100): Promise<SaleRow[]> {
    const query = date ? `?date=${date}&limit=${limit}` : `?limit=${limit}`;

    return firstValueFrom(
      this.http.get<SaleRow[]>(`${AGENT.baseUrl}/sales${query}`, this.options),
    );
  }

  saleDetail(saleId: string): Promise<SaleDetail> {
    return firstValueFrom(
      this.http.get<SaleDetail>(`${AGENT.baseUrl}/sales/${saleId}`, this.options),
    );
  }

  returnSale(saleId: string, payload: ReturnPayload): Promise<SaleResult> {
    return firstValueFrom(
      this.http.post<SaleResult>(`${AGENT.baseUrl}/sales/${saleId}/returns`, payload, this.options),
    );
  }

  // ------------------------------------------------------------ ventas en espera

  heldCarts(): Promise<HeldCartView[]> {
    return firstValueFrom(
      this.http.get<HeldCartView[]>(`${AGENT.baseUrl}/cart/held`, this.options),
    );
  }

  holdCart(customerName: string | null): Promise<HoldResult> {
    return firstValueFrom(
      this.http.post<HoldResult>(
        `${AGENT.baseUrl}/cart/hold`,
        { customerName },
        this.options,
      ),
    );
  }

  resumeHeldCart(cartId: string): Promise<CartView> {
    return firstValueFrom(
      this.http.post<CartView>(
        `${AGENT.baseUrl}/cart/held/${cartId}/resume`,
        {},
        this.options,
      ),
    );
  }

  discardHeldCart(cartId: string): Promise<void> {
    return firstValueFrom(
      this.http.delete<void>(`${AGENT.baseUrl}/cart/held/${cartId}`, this.options),
    );
  }

  checkout(payments: PaymentRequestDto[], cashierName?: string): Promise<SaleResult> {
    return firstValueFrom(
      this.http.post<SaleResult>(
        `${AGENT.baseUrl}/cart/checkout`,
        { cashierName: cashierName ?? null, payments },
        this.options,
      ),
    );
  }

  paymentMethods(): Promise<PaymentMethodView[]> {
    return firstValueFrom(
      this.http.get<PaymentMethodView[]>(`${AGENT.baseUrl}/payments`, this.options),
    );
  }

  shift(): Promise<ShiftView | null> {
    return firstValueFrom(this.http.get<ShiftView | null>(`${AGENT.baseUrl}/cash`, this.options));
  }

  openShift(openingFloatMinor: number): Promise<ShiftView> {
    return firstValueFrom(
      this.http.post<ShiftView>(`${AGENT.baseUrl}/cash/open`, { openingFloatMinor }, this.options),
    );
  }

  shiftMovement(kind: 'Withdrawal' | 'Deposit', amountMinor: number, reason?: string): Promise<ShiftView> {
    return firstValueFrom(
      this.http.post<ShiftView>(
        `${AGENT.baseUrl}/cash/movements`,
        { kind, amountMinor, reason: reason ?? null },
        this.options,
      ),
    );
  }

  closeShift(countedMinor: number, notes?: string): Promise<ShiftView> {
    return firstValueFrom(
      this.http.post<ShiftView>(
        `${AGENT.baseUrl}/cash/close`,
        { countedMinor, notes: notes ?? null },
        this.options,
      ),
    );
  }

  // ------------------------------------------------------------- administración

  adminProducts(includeInactive = false): Promise<AdminProductRow[]> {
    const params = new HttpParams().set('includeInactive', includeInactive);

    return firstValueFrom(
      this.http.get<AdminProductRow[]>(`${AGENT.baseUrl}/catalog/products`, { ...this.options, params }),
    );
  }

  taxes(): Promise<TaxRateView[]> {
    return firstValueFrom(this.http.get<TaxRateView[]>(`${AGENT.baseUrl}/catalog/taxes`, this.options));
  }

  createProduct(payload: ProductPayload): Promise<{ productId: string }> {
    return firstValueFrom(
      this.http.post<{ productId: string }>(`${AGENT.baseUrl}/catalog/products`, payload, this.options),
    );
  }

  updateProduct(productId: string, payload: ProductPayload): Promise<void> {
    return firstValueFrom(
      this.http.put<void>(`${AGENT.baseUrl}/catalog/products/${productId}`, payload, this.options),
    );
  }

  deactivateProduct(productId: string): Promise<void> {
    return firstValueFrom(
      this.http.delete<void>(`${AGENT.baseUrl}/catalog/products/${productId}`, this.options),
    );
  }

  importProducts(csv: string): Promise<ImportResult> {
    return firstValueFrom(
      this.http.post<ImportResult>(`${AGENT.baseUrl}/catalog/import`, { csv }, this.options),
    );
  }

  dayReport(date: string): Promise<DayReport> {
    const params = new HttpParams().set('date', date);

    return firstValueFrom(
      this.http.get<DayReport>(`${AGENT.baseUrl}/reports/day`, { ...this.options, params }),
    );
  }

  ticket(saleId: string): Promise<TicketDocument> {
    return firstValueFrom(
      this.http.get<TicketDocument>(`${AGENT.baseUrl}/sales/${saleId}/ticket`, this.options),
    );
  }

  /** Vista de la pantalla del cliente. No necesita sesión: solo el token de la máquina. */
  display(): Promise<DisplayView> {
    return firstValueFrom(
      this.http.get<DisplayView>(`${AGENT.baseUrl}/display`, this.options),
    );
  }

  /** Peso de la báscula configurada, en gramos. */
  readScale(): Promise<{ grams: number }> {
    return firstValueFrom(
      this.http.get<{ grams: number }>(`${AGENT.baseUrl}/scale/weight`, this.options),
    );
  }

  /** Envía el ticket a la impresora térmica configurada. */
  printTicket(saleId: string): Promise<{ sent: boolean; bytes: number; target: string }> {
    return firstValueFrom(
      this.http.post<{ sent: boolean; bytes: number; target: string }>(
        `${AGENT.baseUrl}/print/ticket/${saleId}`,
        {},
        this.options,
      ),
    );
  }

  /** Estado de la impresora: si hay una configurada, a dónde apunta y cuándo imprimió. */
  printerStatus(): Promise<PrinterStatusView> {
    return firstValueFrom(
      this.http.get<PrinterStatusView>(`${AGENT.baseUrl}/print`, this.options),
    );
  }

  /** Ticket corto de prueba para ajustar el ancho y el cajón. */
  printTest(): Promise<{ sent: boolean; bytes: number; target: string }> {
    return firstValueFrom(
      this.http.post<{ sent: boolean; bytes: number; target: string }>(
        `${AGENT.baseUrl}/print/test`,
        {},
        this.options,
      ),
    );
  }

  /** Cierre de turno en papel (arqueo con firma). */
  printShift(sessionId: string): Promise<{ sent: boolean; bytes: number; target: string }> {
    return firstValueFrom(
      this.http.post<{ sent: boolean; bytes: number; target: string }>(
        `${AGENT.baseUrl}/print/shift/${sessionId}`,
        {},
        this.options,
      ),
    );
  }

  /** Abre la gaveta sin imprimir nada. */
  openDrawer(): Promise<{ opened: boolean; target: string }> {
    return firstValueFrom(
      this.http.post<{ opened: boolean; target: string }>(
        `${AGENT.baseUrl}/print/drawer`,
        {},
        this.options,
      ),
    );
  }

  /** Estado de la báscula configurada. */
  scaleStatus(): Promise<ScaleStatusView> {
    return firstValueFrom(
      this.http.get<ScaleStatusView>(`${AGENT.baseUrl}/scale`, this.options),
    );
  }

  /** Fija el peso de la báscula simulada, para probar sin el equipo. */
  simulateScale(grams: number): Promise<void> {
    return firstValueFrom(
      this.http.post<void>(`${AGENT.baseUrl}/scale/simulate`, { grams }, this.options),
    );
  }

  // ---------------------------------------------------- ajustes, usuarios y arranque

  settings(): Promise<BusinessSettingsView> {
    return firstValueFrom(
      this.http.get<BusinessSettingsView>(`${AGENT.baseUrl}/settings`, this.options),
    );
  }

  updateSettings(payload: SettingsPayload): Promise<BusinessSettingsView> {
    return firstValueFrom(
      this.http.put<BusinessSettingsView>(`${AGENT.baseUrl}/settings`, payload, this.options),
    );
  }

  /** Actualizar la tasa recalcula el precio de todo el catálogo referenciado en esa divisa. */
  setRate(source: 'BcvUsd' | 'BcvEur', rate: number): Promise<BusinessSettingsView> {
    return firstValueFrom(
      this.http.put<BusinessSettingsView>(
        `${AGENT.baseUrl}/settings/rates`,
        { source, rate },
        this.options,
      ),
    );
  }

  /** Fuerza una consulta al sitio del BCV ahora mismo. */
  syncRates(): Promise<RateSyncResponse> {
    return firstValueFrom(
      this.http.post<RateSyncResponse>(
        `${AGENT.baseUrl}/settings/rates/sync`,
        {},
        this.options,
      ),
    );
  }

  users(includeInactive = true): Promise<UserRow[]> {
    const params = new HttpParams().set('includeInactive', includeInactive);

    return firstValueFrom(
      this.http.get<UserRow[]>(`${AGENT.baseUrl}/users`, { ...this.options, params }),
    );
  }

  createUser(name: string, role: string, pin: string): Promise<{ userId: string }> {
    return firstValueFrom(
      this.http.post<{ userId: string }>(
        `${AGENT.baseUrl}/users`,
        { name, role, pin },
        this.options,
      ),
    );
  }

  updateUser(id: string, name: string, role: string, pin: string | null): Promise<void> {
    return firstValueFrom(
      this.http.put<void>(`${AGENT.baseUrl}/users/${id}`, { name, role, pin }, this.options),
    );
  }

  deactivateUser(id: string): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`${AGENT.baseUrl}/users/${id}`, this.options));
  }

  setupStatus(): Promise<SetupStatus> {
    return firstValueFrom(this.http.get<SetupStatus>(`${AGENT.baseUrl}/setup`, this.options));
  }

  completeSetup(payload: SetupPayload): Promise<{ completed: boolean; userId: string }> {
    return firstValueFrom(
      this.http.post<{ completed: boolean; userId: string }>(
        `${AGENT.baseUrl}/setup`,
        payload,
        this.options,
      ),
    );
  }
}
