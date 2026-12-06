export interface CartLineView {
  lineId: string;
  description: string;
  quantityMilli: number;
  unitPriceMinor: number;
  netMinor: number;
  taxMinor: number;
  totalMinor: number;
  variantId: string | null;
  salesUnit: 'Unit' | 'Kilogram';
  discountMinor: number;
  discountBasisPoints: number;
}

export interface CartView {
  cartId: string | null;
  currency: string;
  customerName: string | null;
  lines: CartLineView[];
  netMinor: number;
  taxMinor: number;
  totalMinor: number;
  count: number;
  discountMinor: number;
}

export interface CatalogItem {
  variantId: string;
  productId: string;
  name: string;
  variantName: string | null;
  sku: string | null;
  barcode: string | null;
  priceMinor: number;
  currency: string;
  taxRateBp: number;
  taxName: string;
  categoryId: string | null;
  categoryName: string | null;
  saleUnit: 'Unit' | 'Kilogram';
}

export interface CatalogCategory {
  id: string;
  name: string;
}

export interface PaymentMethodView {
  id: string;
  code: string;
  name: string;
  currency: string;
  kind: string;
  affectsDrawer: boolean;
  requiresReference: boolean;
  offlinePolicy: string;
  unavailableOffline: boolean;
}

export interface PaymentRequestDto {
  methodId: string;
  amountMinor: number;
  reference?: string | null;
}

export interface ShiftView {
  sessionId: string;
  status: 'Open' | 'Closed';
  openedByName: string;
  openedAt: string;
  closedAt: string | null;
  openingFloatMinor: number;
  cashSalesMinor: number;
  withdrawalsMinor: number;
  depositsMinor: number;
  expectedCashMinor: number;
  countedMinor: number | null;
  differenceMinor: number | null;
  currency: string;
  cashReturnsMinor: number;
  closedByName: string | null;
  notes: string | null;
}

export interface AgentHealth {
  terminalId: string;
  name: string;
  online: boolean;
  offlineHours: number;
  requiresAttention: boolean;
  pendingEvents: number;
  lastAckedSequence: number;
  lastSyncAt: string | null;
  clockDriftSeconds: number;
  lastError: string | null;
  pricesIncludeTax: boolean;
  displayCurrency: 'Ves' | 'Usd' | 'Both';
  cartCurrency: 'Ves' | 'Usd' | 'Both';
  printerEnabled: boolean;
  scaleEnabled: boolean;
  usdRate: number | null;
  serverTime: string;
}

/** Estado de la impresora térmica de esta caja. */
export interface PrinterStatusView {
  enabled: boolean;
  kind: string;
  target: string;
  lastSentAt: string | null;
  lastError: string | null;
}

/** Estado de la báscula de esta caja. */
export interface ScaleStatusView {
  enabled: boolean;
  kind: string;
  target: string;
}

export interface SaleResult {
  saleId: string;
  totalMinor: number;
  currency: string;
  createdAt: string;
}

export const EMPTY_CART: CartView = {
  cartId: null,
  currency: 'VES',
  customerName: null,
  lines: [],
  netMinor: 0,
  taxMinor: 0,
  totalMinor: 0,
  count: 0,
  discountMinor: 0,
};

/** Venta apartada tal como la lista el cajero. */
export interface HeldCartView {
  cartId: string;
  customerName: string | null;
  count: number;
  totalMinor: number;
  currency: string;
  heldAt: string;
}

export interface HoldResult {
  cart: CartView;
  held: HeldCartView[];
}

export interface AdminProductRow {
  productId: string;
  name: string;
  categoryId: string | null;
  categoryName: string | null;
  taxRateId: string;
  taxName: string;
  tracksStock: boolean;
  isActive: boolean;
  variantId: string;
  variantName: string | null;
  sku: string | null;
  barcode: string | null;
  priceMinor: number;
  currency: string;
  priceMode: string;
  referenceMinor: number;
  saleUnit: string;
}

export interface TaxRateView {
  id: string;
  name: string;
  rateBp: number;
  isDefault: boolean;
}

export interface MethodTotal {
  methodName: string;
  totalMinor: number;
  count: number;
}

export interface CashierTotal {
  cashierName: string | null;
  totalMinor: number;
  count: number;
}

export interface ProductTotal {
  description: string;
  quantityMilli: number;
  totalMinor: number;
}

export interface DayReport {
  date: string;
  salesCount: number;
  totalMinor: number;
  averageTicketMinor: number;
  byMethod: MethodTotal[];
  byCashier: CashierTotal[];
  topProducts: ProductTotal[];
  returnsCount: number;
  returnsTotalMinor: number;
}

export interface SaleRow {
  saleId: string;
  number: string;
  totalMinor: number;
  currency: string;
  createdAt: string;
  status: string;
  kind: 'Sale' | 'Return';
  cashierName: string | null;
  originalSaleId: string | null;
  returnedTotalMinor: number;
}

export interface SaleDetailLine {
  saleLineId: string;
  description: string;
  quantityMilli: number;
  unitPriceMinor: number;
  discountMinor: number;
  discountBasisPoints: number;
  netMinor: number;
  taxMinor: number;
  totalMinor: number;
  saleUnit: 'Unit' | 'Kilogram';
  returnedQuantityMilli: number;
}

export interface SaleDetailPayment {
  methodName: string;
  amountMinor: number;
  changeMinor: number;
  reference: string | null;
}

export interface SaleDetail {
  sale: SaleRow;
  lines: SaleDetailLine[];
  payments: SaleDetailPayment[];
  returnReason: string | null;
}

export interface ReturnLinePayload {
  saleLineId: string;
  quantityMilli: number;
}

export interface ReturnPayload {
  lines: ReturnLinePayload[];
  reason: string | null;
  paymentMethodId: string | null;
}

export interface TicketLine {
  description: string;
  quantityMilli: number;
  unitPriceMinor: number;
  totalMinor: number;
  saleUnit: 'Unit' | 'Kilogram';
  discountMinor: number;
  discountBasisPoints: number;
}

export interface TicketPayment {
  methodName: string;
  amountMinor: number;
  changeMinor: number;
}

export interface TicketRate {
  source: string;
  rate: number;
  version: number;
}

export interface TicketDocument {
  businessName: string;
  terminalId: string;
  cashierName: string | null;
  createdAt: string;
  saleId: string;
  lines: TicketLine[];
  netMinor: number;
  taxMinor: number;
  totalMinor: number;
  payments: TicketPayment[];
  currency: string;
  changeMinor: number;
  businessTaxId: string | null;
  businessAddress: string | null;
  businessPhone: string | null;
  footer: string | null;
  rates: TicketRate[] | null;
  referenceUsdMinor: number | null;
  usdRate: number | null;
  kind: 'Sale' | 'Return';
  originalSaleId: string | null;
  discountMinor: number;
  returnReason: string | null;
}

export interface ImportResult {
  created: number;
  updated: number;
  skipped: number;
  errors: string[];
}

/** Línea tal como se muestra al cliente (sin costos ni datos internos). */
export interface DisplayLine {
  description: string;
  quantityMilli: number;
  unitPriceMinor: number;
  totalMinor: number;
}

export interface DisplayPayment {
  methodName: string;
  amountMinor: number;
  changeMinor: number;
}

export interface DisplayView {
  businessName: string;
  terminalName: string;
  customerName: string | null;
  currency: string;
  displayCurrency: 'Ves' | 'Usd' | 'Both';
  state: 'sale' | 'paid' | 'idle';
  lines: DisplayLine[];
  netMinor: number;
  taxMinor: number;
  totalMinor: number;
  payments: DisplayPayment[];
  changeMinor: number;
  usdRate: number | null;
  usdRateVersion: number | null;
  saleId: string | null;
  updatedAt: string;
}

export interface ProductVariantPayload {
  id: string | null;
  name: string | null;
  sku: string | null;
  barcode: string | null;
  priceMinor: number;
  currency: string;
  priceMode: string;
  referenceMinor: number;
  saleUnit: 'Unit' | 'Kilogram';
}

export interface ProductPayload {
  name: string;
  categoryId: string | null;
  taxRateId: string | null;
  tracksStock: boolean;
  variants: ProductVariantPayload[];
}

export interface ExchangeRateView {
  source: string;
  rate: number;
  effectiveFrom: string;
  version: number;
}

/** Estado de la actualización automática desde el BCV. */
export interface RateSyncView {
  enabled: boolean;
  intervalMinutes: number;
  lastAttemptAt: string | null;
  lastSuccessAt: string | null;
  lastError: string | null;
  source: string;
}

export interface RateSyncResponse {
  settings: BusinessSettingsView;
  changed: boolean;
  usd: number | null;
  eur: number | null;
  validityDate: string | null;
  error: string | null;
}

export interface BusinessSettingsView {
  name: string;
  taxId: string | null;
  address: string | null;
  phone: string | null;
  pricesIncludeTax: boolean;
  roundingMinor: number;
  ticketFooter: string | null;
  setupCompleted: boolean;
  displayCurrency: 'Ves' | 'Usd' | 'Both';
  cartCurrency: 'Ves' | 'Usd' | 'Both';
  taxRatePercent: number;
  rates: ExchangeRateView[];
  rateSync: RateSyncView | null;
}

export interface SettingsPayload {
  name: string;
  taxId: string | null;
  address: string | null;
  phone: string | null;
  pricesIncludeTax: boolean;
  roundingMinor: number;
  ticketFooter: string | null;
  displayCurrency: 'Ves' | 'Usd' | 'Both';
  cartCurrency: 'Ves' | 'Usd' | 'Both';
  taxRatePercent: number;
}

export interface UserRow {
  id: string;
  name: string;
  role: string;
  isActive: boolean;
}

export interface SetupStatus {
  completed: boolean;
  hasUsers: boolean;
}

export interface SetupPayload {
  businessName: string;
  taxId: string | null;
  adminName: string;
  adminPin: string;
  bcvUsd: number | null;
  bcvEur: number | null;
  pricesIncludeTax: boolean;
  phone: string | null;
  address: string | null;
}
