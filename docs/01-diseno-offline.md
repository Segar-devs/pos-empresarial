# Diseño Offline-First — Mecánica concreta

Documento de decisiones ejecutables. Cada sección resuelve un problema que, mal resuelto,
solo se descubre en producción.

---

## 1. Fuentes de verdad

| Dato | Autoridad | Regla |
|---|---|---|
| Venta, pago, movimiento de caja, movimiento de inventario | **Terminal que lo generó** | Es un hecho consumado. El servidor lo acepta siempre. |
| Catálogo, precios, impuestos, tasa de cambio | **Servidor** | El terminal solo los consume y los versiona. |
| Cupos de inventario, folios fiscales | **Servidor** | Los asigna, expira y redistribuye. |
| Turno de caja | **Terminal dueño del turno** | El servidor solo consolida. |
| Cliente creado offline | **Terminal** | Se inserta; conflictos de campos los resuelve el servidor. |
| Configuración de la terminal | **Terminal** | Configuración global: servidor. |

Regla transversal: **nada se sobrescribe**. Toda corrección es una operación compensatoria
nueva, con referencia a la original.

---

## 2. El carrito vive en el agente

```
Angular  ──IPC──▶  Electron main  ──HTTP localhost──▶  Pos Agent
   ▲                                                      │
   └──────────── proyección (solo lectura) ◀──────────────┘
```

- `POST /local/cart/items` → el agente calcula línea, impuestos, descuentos y total.
- La UI **nunca** suma ni aplica IVA. Recibe `CartView` ya calculado.
- El carrito se persiste en SQLite (`cart`, `cart_line`) con TTL configurable (8 h).
- Electron puede cerrarse y reabrir: el carrito sigue ahí.
- Un solo carrito activo por terminal y turno; abrir otro requiere cerrar el primero.

Esto hace que "reanudar venta interrumpida" sea gratis y elimina la duplicación de reglas.

---

## 3. Dinero y cantidades en persistencia

| Capa | Tipo | Justificación |
|---|---|---|
| Dominio C# | `decimal` | Cálculo exacto, redondeo explícito |
| PostgreSQL | `bigint` unidades mínimas + columna de moneda | Un `numeric` suelto pierde la moneda y obliga a un convertidor por entidad. Las vistas de reporte exponen `numeric` para BI |
| SQLite | `long` unidades mínimas (dinero) · `long` milésimas (cantidad) | **EF Core mapea `decimal` a TEXT en SQLite**: `ORDER BY` y `SUM()` se rompen |
| JSON / contratos | `string` decimal (`"125.50"`) | Evita el `number` de JavaScript |

Ambos almacenes usan el **mismo tipo físico** (`bigint`) para los importes, con la moneda en
columna aparte. Es la única forma de que un importe en Bs y otro en USD no se confundan al
sumar, y evita mantener dos convertidores con reglas distintas.

Reglas de redondeo (fijas, documentadas en ADR):

- Importe de línea: redondeo *half-up* a 2 decimales.
- Impuesto: se calcula por línea y se suma; nunca sobre el total.
- Vuelto: se calcula en la moneda de pago, redondeado a la denominación mínima disponible.
- Conversión USD→VES: redondeo a 2 decimales, con la tasa congelada en la venta.

Doble moneda: cada `Money` lleva su moneda y operar dos monedas distintas lanza excepción.
La venta guarda importes en la moneda de cobro **y** en la moneda base, para que un informe
histórico no dependa de la tasa actual.

---

## 4. Tiempo y orden

Cada evento:

```jsonc
{
  "eventId": "0192f3a1-...",      // UUIDv7, ordenable por tiempo
  "terminalId": "T-0007",
  "sequence": 184223,              // monotónico por terminal, sin huecos
  "occurredAtLocal": "2026-11-14T14:32:07.123Z",
  "occurredAtServer": null,        // lo pone el servidor al recibir
  "schemaVersion": 3,
  "type": "SaleRegistered"
}
```

- **Orden**: `terminalId + sequence`. Nunca timestamps.
- **UUIDv7**, no v4: ordena por tiempo y mantiene localidad de índice en PostgreSQL y SQLite.
- **Desfase de reloj**: el servidor calcula `occurredAtServer − occurredAtLocal` en cada push.
  Desfase > 2 min → alerta al operador; > 15 min → `clock_skew` en auditoría.
- **Día contable**: una venta pertenece al **turno**, no al día calendario. Un turno que cruza
  medianoche produce un solo informe Z.

---

## 5. Cupos de inventario offline

### 5.1 Principio

El terminal **siempre** vende contra su cupo, esté online u offline. Un solo camino de código,
sin bifurcaciones que solo se prueban en el peor momento.

```
disponible_local = cupo_otorgado − consumido − devuelto
```

### 5.2 Otorgamiento

```
disponible_central = existencia_física − Σ(cupos_activos_restantes) − Σ(reservas)
cupo = ceil(venta_promedio_diaria_terminal × dias_cobertura)
cupo = clamp(cupo, 1, tope_por_terminal)
```

`dias_cobertura` por defecto 3. Reparto equitativo entre terminales es un error: la caja
principal se queda sin cupo el primer día.

### 5.3 Ciclo de vida

| Estado | Evento | Efecto |
|---|---|---|
| `Active` | Otorgado | Suma a `Σcupos_activos` |
| `Depleted` | Consumido 100 % | Terminal pide reabastecimiento |
| `Expired` | TTL vencido (72 h) | Resto vuelve al pool |
| `Returned` | Sync reporta restos | Resto vuelve al pool |
| `OverQuota` | Venta posterior al TTL | Se acepta, se crea discrepancia |

### 5.4 Cuando se agota

1. Online → pide más; el servidor otorga en la misma llamada.
2. Offline → se bloquea **ese producto**, no la venta completa. El cajero sigue cobrando el resto.
3. Excepción supervisada con **PIN del encargado** (decisión confirmada), auditada como
   `over_quota_sale` con usuario autorizador, terminal y motivo.

### 5.5 La sobreventa ya ocurrió

Si un terminal vende sobre su cupo (TTL vencido, excepción, reloj manipulado), el servidor
**acepta la venta** y registra:

```
stock_discrepancy {
  product_id, terminal_id, sale_id,
  expected, actual, delta,
  severity: 'warning' | 'critical',
  resolution: 'pending' | 'adjusted' | 'accepted'
}
```

Se muestra en el reporte de conciliación y exige resolución antes del cierre contable.
El stock puede quedar negativo: eso es un **dato verdadero**, no un error a esconder.

---

## 6. Folios fiscales

Mismo patrón que los cupos, con consecuencias legales.

```sql
FiscalRange (
  terminal_id, prefix, from_number, to_number,
  current_number, status, expires_at, granted_at
)
```

- Asignación por terminal, autorizada previamente ante el ente fiscal.
- Consumo **dentro de la misma transacción local** que la venta. Si no hay folio, no hay venta.
- Alertas al 80 %, bloqueo preventivo al 95 %.
- El rango sobrante vuelve al pool **solo** si la normativa lo permite.
- Reimpresión usa el mismo número y se marca `REIMPRESIÓN` — nunca consume folio nuevo.
- Anulación no libera el folio: emite nota de crédito.

### 6.1 Adaptador fiscal (modo fiscal confirmado)

El negocio opera en **modo fiscal**. La forma concreta queda como proveedor intercambiable:

```csharp
interface IFiscalProvider {
    FiscalCapabilities Capabilities { get; }
    Task<FiscalDocument> IssueAsync(FiscalRequest request, CancellationToken ct);
    Task<FiscalDocument> CreditNoteAsync(CreditNoteRequest request, CancellationToken ct);
    Task<FiscalDocument> ReprintAsync(DocumentId id, CancellationToken ct);
}

record FiscalCapabilities(
    bool IsAuthorityOnTotals,   // la impresora manda sobre los importes
    bool WorksOffline,          // puede emitir sin red
    bool OwnNumbering);         // numera la impresora, no el agente
```

Implementaciones previstas:

| Proveedor | Autoridad de totales | Offline | Folios |
|---|---|---|---|
| `HomologatedPrinterProvider` | **Sí** | Sí | Propios de la impresora |
| `DigitalInvoiceProvider` (SENIAT digital) | No | No → contingencia | Asignados por el agente |
| `PreprintedFormsProvider` (imprenta autorizada) | No | Sí | Preimpresos |

Con `IsAuthorityOnTotals = true` el flujo cambia: el agente **envía las líneas y acepta los
totales devueltos**, en lugar de imponer los suyos. Esto se resuelve en fase 2 y no afecta la
fase 0, pero el contrato debe existir desde el principio para no reescribir el motor de ventas.

**Pendiente de confirmar:** cuál de los tres. Conviene definirlo con el contador.

---

## 7. Doble tasa: BCV USD y BCV EUR

Venezuela mantiene precios en divisa y cobra en bolívares. Existen **dos tasas oficiales
simultáneas** (Bs por USD y Bs por EUR), y cada producto puede estar referenciado a una de
ellas. Modelar esto como "una tasa global" es el error clásico: obliga a partir el catálogo en
dos o a mentir en los precios.

### 7.1 Tasas como series versionadas

```sql
ExchangeRate (
  id,
  source         text,          -- 'BCV_USD' | 'BCV_EUR' | 'MANUAL'
  quote          text,          -- 'VES'
  rate           numeric(18,6), -- bolívares por 1 unidad de la divisa
  effective_from timestamptz,
  version        bigint,
  UNIQUE (source, effective_from)
)
```

Dos series independientes: cada una con su `effective_from`, su `version` y su propio control de
obsolescencia. La tasa del euro **no se deriva** del dólar; se publica aparte.

Cruce cuando haga falta (cobrar en USD un producto fijado en EUR):

```
EUR/USD = rate(BCV_USD) / rate(BCV_EUR)
```

Sin una tercera tasa que mantener.

### 7.2 Referencia de precio por producto

```sql
ProductPrice (
  product_id, price_list_id,
  pricing_mode text,   -- 'FIXED_VES' | 'DERIVED'
  currency     text,   -- 'VES' | 'USD' | 'EUR'
  amount       numeric(18,4),
  rate_source  text,   -- 'NONE' | 'BCV_USD' | 'BCV_EUR'
  rounding_rule text   -- '0.01' | '0.10' | '1.00' | 'UP_0.10' | 'UP_1.00'
)
```

- `FIXED_VES`: precio clavado en bolívares; el dueño lo ajusta a mano. No depende de la tasa.
- `DERIVED` + `USD` + `BCV_USD`: referencia en dólares, se cobra en Bs a la tasa del día.
- `DERIVED` + `EUR` + `BCV_EUR`: igual, referenciado al euro.

**La referencia es por producto, no global.** Un catálogo mixto —unos en USD, otros en EUR,
otros fijos en Bs— es normal y debe funcionar sin configuración especial.

### 7.3 Cálculo en la venta

```
precio_bs = round(amount × rate(rate_source) , rounding_rule)
```

La línea de venta congela, sin excepción:

```
currency_reference, amount_reference,
rate_source, rate_value, rate_version, rate_effective_from,
unit_price_bs, line_total_bs,
rate_is_stale, computed_at
```

Una venta de 4 líneas puede usar 2 tasas distintas. Es correcto: cada línea conserva la suya.

### 7.4 Redondeo

En Bs el redondeo no es cosmético: define el precio de góndola. Se aplica **al precio unitario**,
no al total, para que el ticket sea reproducible y el cliente pueda verificar la cuenta.

### 7.5 Obsolescencia: dos relojes y un riesgo amplificado

```
stale(source) = (now − effective_from(source)) > stale_after_hours(source)
```

Si el precio es `DERIVED`, **una tasa rancia desactualiza todo el catálogo a la vez**. No es un
producto mal precio: son todos.

Por eso el umbral se evalúa **por tasa**, no por producto: 24 h → banner; 48 h → requiere
supervisor. Configurable por negocio. Un producto `FIXED_VES` nunca se ve afectado.

### 7.6 Cobro y vuelto en moneda distinta al precio

El medio de pago tiene su propia moneda, independiente de cómo se fijó el precio.

```sql
SalePayment (
  currency 'VES' | 'USD' | 'EUR',
  amount, rate_source, rate_value, rate_version,
  amount_in_bs
)
```

- Cliente paga en USD efectivo un producto fijado en EUR → cruce de §7.1.
- El vuelto se entrega **en la moneda del pago**, redondeado a `change_rounding`
  (`0.01` | `0.10` | `1.00` | `5.00`), porque no hay billetes de 1 céntimo.
- El total se expresa en Bs (moneda de cuenta) y se guarda también convertido para informes.

### 7.7 Nunca revalorizar

El servidor no recalcula una venta pasada con la tasa actual. Si la tasa usada no era la
vigente, se marca `stale_rate_sale` y se reporta. Corregir = nota de crédito, nunca edición.

### 7.8 Qué está implementado hoy

La primera versión resuelve lo que el negocio pidió, con menos piezas que el diseño completo:

| Diseño | Implementación actual |
|---|---|
| Listas de precio por sucursal | Una sola: el precio vive en `product_variant` |
| `pricing_mode` + `rate_source` | `PriceMode`: `FixedVes`, `FromUsd`, `FromEur` |
| `amount` en 4 decimales | `ReferenceMinor` en centavos de la divisa |
| `rounding_rule` por precio | Un redondeo por negocio: 0,01 / 0,10 / 1,00 Bs |
| Serie de tasa versionada | `exchange_rate` con `Version` por serie (BCV USD y BCV EUR) |
| Línea congela tasa, valor y versión | La línea guarda `RateSource`, `RateMicros` y `RateVersion` |
| Lector de la tasa oficial | `BcvSiteParser` + `RateSyncWorker`: lee `bcv.org.ve` cada hora |
| `stale_rate` por vencimiento | No implementado: se muestra la última lectura, no se bloquea |

El precio en Bs se congela en la línea al agregarla, junto con la tasa que lo produjo. Si la tasa
cambia con el carrito abierto, el carrito mantiene el precio con el que se mostró, y la venta
guarda ese importe y esa versión de tasa.

El ticket imprime la tasa aplicada (`Tasa BCV USD 36.5432`), que es lo que permite explicar el
precio al cliente y auditar la venta meses después.

**Actualización automática.** El agente consulta la portada del BCV (no hay API oficial), extrae
las tasas de los bloques `id="dolar"` e `id="euro"` y crea una versión nueva **solo si el valor
cambió**. Los números vienen en formato venezolano (`1.010,56078251`). Si el sitio falla, la tasa
anterior sigue vigente y el error queda registrado en `rate_sync_state`.

**Pendiente antes de facturar en serio:** marcar automáticamente las ventas cobradas con una tasa
vencida y avisar en caja cuando la tasa vigente tenga más de 24 h.

---

## 8. Protocolo de sincronización

### 8.1 Push (terminal → servidor)

```
POST /sync/push
{
  "terminalId": "T-0007",
  "fromSequence": 184100,
  "events": [ ... ≤500, ordenados por sequence ... ]
}
```

Servidor, en una transacción:

1. `INSERT INTO Inbox (terminal_id, sequence, event_id, ...) ON CONFLICT DO NOTHING`.
2. Si `fromSequence != lastApplied + 1` → `409 { expectedSequence }`. El terminal reenvía el hueco.
3. Aplica el evento.
4. Registra en `SyncLog`.

Respuesta:

```jsonc
{
  "ackedThrough": 184600,
  "rejected": [{ "sequence": 184233, "reason": "over_quota", "exceptionId": "..." }],
  "serverTime": "2026-11-14T18:03:11Z",
  "clockDriftSeconds": 41
}
```

**Idempotencia:** doble clave única — `(terminal_id, sequence)` y `event_id`. Reenviar el mismo
lote diez veces no crea nada.

**Evento envenenado:** se registra en `sync_exceptions`, la secuencia avanza, la cola sigue.
Nunca se bloquea la sincronización por un evento.

### 8.2 Pull (servidor → terminal)

```
GET /sync/pull?cursor=88210&limit=1000
```

Un `ChangeLog` global con `version` monotónica registra cambios de catálogo, precios,
impuestos, clientes, cupos, tasas y configuración. El terminal guarda `last_pulled_version`.

- Cursor demasiado viejo (fuera del `ChangeLog` retenido) → `410` → el terminal pide snapshot
  completo.
- Emparejamiento inicial → snapshot.

### 8.3 SignalR

Solo publica `SyncAvailable`. El terminal entonces hace un pull normal. **Si SignalR cae, no se
pierde nada**: solo se sincroniza en el siguiente ciclo. SignalR nunca transporta datos de
negocio ni es condición de correctitud.

### 8.4 Aprovisionamiento

Código de emparejamiento de 8 caracteres generado en el panel → el agente canjea por
`terminalId` + certificado de cliente + configuración inicial + snapshot.

### 8.5 Colisión de secuencia (terminal reinstalada)

Si se borra la base local sin renovar la identidad, las secuencias vuelven a 1 y chocan con
las ya aplicadas. **Confundir eso con un reenvío borra ventas en silencio**: el servidor ve la
secuencia ocupada, la salta y confirma el lote.

Regla: al recibir una secuencia ya aplicada se compara el `eventId`.

| Caso | Resultado |
|---|---|
| Mismo `eventId` | Reenvío legítimo: se ignora y se confirma |
| `eventId` distinto | **409 `secuencia_reutilizada`**: no se aplica nada |

El agente marca `requiresAttention`, deja de reintentar en cada ciclo y muestra el problema en
`/local/health`. La única salida es reaprovisionar la terminal con identidad nueva o autorizar
un reinicio de secuencia con auditoría. Nunca se descarta la venta.

### 8.6 Evento corrupto (tombstone)

Un payload ilegible no puede saltarse: dejaría un hueco de secuencia permanente y el servidor
rechazaría todos los envíos posteriores de esa caja.

Se sustituye el evento por un `EventCorrupted` **en la misma posición de la secuencia**, con el
`eventId`, tipo y agregado originales. La cola avanza y la anomalía queda para conciliación.

---

## 9. Resolución de conflictos por tipo

| Tipo | Gana | Mecanismo |
|---|---|---|
| Venta / pago / movimiento | Terminal | Se acepta; anomalía si viola regla |
| Precio de línea histórica | Terminal (congelado) | El servidor no reprecio |
| Catálogo, impuestos, tasa | Servidor | Sobrescribe la copia local al hacer pull |
| Cliente | Servidor en campos maestros; terminal en altas | Unión por documento fiscal |
| Turno | Terminal dueño | Consolidación, nunca edición |
| Cupo | Servidor | Recalculado en cada sync |
| Configuración global | Servidor | Pull |
| Configuración de terminal | Terminal | Se reporta al servidor como dato |

---

## 10. Medios de pago

Decisión del negocio: **el precio se muestra en USD o en Bs, y el cobro admite muchos medios.**

Los medios de pago cambian constantemente en Venezuela (Pago Móvil, Zelle, USDT, bancos nuevos).
Un `enum` en el código obliga a una migración por cada uno: **son datos, no código**.

### 10.1 Catálogo

```sql
PaymentMethod (
  id, code, name,
  currency           text,    -- 'VES' | 'USD' | 'EUR' | 'ANY'
  kind               text,    -- 'CASH' | 'CARD' | 'TRANSFER' | 'WALLET' | 'CREDIT'
  affects_drawer     boolean, -- entra al arqueo físico
  requires_reference boolean,
  requires_supervisor boolean,
  offline_policy     text,    -- 'ALLOWED' | 'STORE_AND_FORWARD' | 'ONLINE_ONLY'
  max_offline_amount numeric(18,4),
  sort_order, is_active
)

PaymentMethodField (          -- campos del comprobante, por método
  payment_method_id, key, label, type, required, pattern
)
```

`Payment.details` guarda el comprobante como JSON: banco, teléfono, referencia, últimos 4
dígitos, código de autorización. Añadir un método nuevo es insertar filas, no recompilar.

### 10.2 Política offline por método

| `offline_policy` | Significado | Ejemplos |
|---|---|---|
| `ALLOWED` | Se cobra sin red | Efectivo Bs, efectivo USD, efectivo EUR |
| `STORE_AND_FORWARD` | Offline con límite y confirmación posterior | Punto de venta con autorización diferida |
| `ONLINE_ONLY` | Bloqueado sin conexión | Pago Móvil, transferencia, Zelle, PayPal, USDT |

Regla no negociable: **nunca marcar como cobrado un pago electrónico sin confirmación del
proveedor**. Si el método es `ONLINE_ONLY`, offline se muestra deshabilitado con el motivo
visible, en lugar de aceptarse y fallar después.

### 10.3 Pago mixto

Una venta puede tener N pagos en monedas distintas. El vuelto se entrega **en la moneda del pago
que lo genera**, redondeado a la denominación mínima de esa moneda (`change_rounding`).

### 10.4 Arqueo por moneda

Si se cobra en Bs y en USD en efectivo, son **dos gavetas lógicas**:

```sql
CashCount (shift_id, currency, expected, counted, difference)
```

Sumar monedas distintas en un solo arqueo produce diferencias fantasma todos los días.

### 10.5 Visualización

`display_currencies` por sucursal: `['USD','VES']`. Un producto referenciado en EUR se muestra
convertido a Bs; la tasa usada queda impresa en el ticket aunque no se muestre en pantalla.

## 11. Límites de operación offline

```jsonc
{
  "warnOfflineHours": 24,
  "blockNewSalesHours": 72,
  "quotaTtlHours": 72,
  "staleRateHours": 24,
  "staleRateBlockHours": 48,
  "fiscalRangeLowPct": 80,
  "fiscalRangeBlockPct": 95
}
```

Estado visible permanentemente en la barra superior del POS: `EN LÍNEA` / `OFFLINE 3 h` /
`OFFLINE — REVISAR`. Un cajero que no sabe que está offline es un problema de diseño.

---

## 12. Seguridad del canal local

```
Renderer (Angular)
   │  IPC (contextBridge) — sin token, sin HTTP
   ▼
Electron main
   │  HTTP 127.0.0.1  +  X-Agent-Token
   ▼
Pos Agent (solo loopback)
```

- Agente escucha **únicamente** en `127.0.0.1` y `::1`.
- Token de 32 bytes generado en la instalación, guardado con DPAPI (Windows) o libsecret
  (Linux). Nunca en el renderer, nunca en `localStorage`.
- El renderer **no** habla HTTP con el agente: todo pasa por IPC del proceso principal. Esto
  elimina CORS, XSS contra el agente y filtración del token.
- Comparación en tiempo constante; límite de tasa.
- `contextIsolation: true`, `nodeIntegration: false`, `sandbox: true`.
- Un usuario con acceso físico puede llamar al agente: eso se mitiga con sesión y PIN, no con
  secretos.

Agente → servidor: TLS con certificado de cliente por terminal, no solo API key.

---

## 13. Bundles de interfaz versionados

```
GET /ui/manifest
[{ "version": "2026.11.14-3", "sha256": "...", "signature": "...",
   "minAgentVersion": "1.4.0", "apiVersion": 3, "url": "..." }]
```

- Descarga a `%APPDATA%/pos/ui/<version>/`, verifica SHA-256 y **firma Ed25519**.
- Swap atómico por puntero; se conservan las 2 versiones anteriores.
- **Nunca** se intercambia con una venta abierta; se aplica al cerrar turno o al reiniciar.
- Si `apiVersion` no es compatible con el agente, el bundle se ignora.
- Rollback = repuntar el puntero. Sin reinstalar Electron.

---

## 14. Impresión idempotente

```
PrintJob: pending → printing → done
                   ↘ failed → retry (máx. 5, backoff) → manual
```

- `print_job_id` único por documento: reintentar no imprime dos veces.
- Reimpresión explícita crea un job nuevo con `is_reprint = true` y encabezado `REIMPRESIÓN`.
- ESC/POS crudo: USB y red (9100). 58 mm y 80 mm.
- Cajón de dinero por pulso ESC/POS (`ESC p 0 25 250`).
- **La impresora nunca bloquea la venta**: la venta ya está confirmada en SQLite antes de
  encolar la impresión.

---

## 15. Retención local

| Dato | Retención |
|---|---|
| Outbox sin sincronizar | Para siempre |
| Ventas sincronizadas | 90 días con detalle; luego agregado |
| Documentos fiscales | Según normativa (mínimo 5-10 años) |
| Catálogo | Completo, siempre |
| Logs | 30 días, rotados |

Mantenimiento: `wal_checkpoint(TRUNCATE)` al cerrar turno, `PRAGMA integrity_check` al arrancar,
`VACUUM` mensual. Backup de SQLite al cerrar turno y antes de cada migración.

---

## 16. Esquema local mínimo

```sql
terminal_config, user, user_pin,
product, product_variant, barcode, tax_rate, price_list,
customer,

cash_shift, cash_movement,
cart, cart_line,
sale, sale_line, sale_tax, sale_payment, sale_fiscal,
stock_movement, stock_projection,
quota_allocation, fiscal_range,
exchange_rate,

outbox_event, sync_state, sync_exception,
print_job, audit_log,
```

`stock_projection` es derivada: se reconstruye desde `stock_movement`. Si divergen, gana el
libro mayor.

---

## 17. Concurrencia en SQLite y EF Core

- SQLite no tiene `rowversion`. Concurrency token: `long Version` incrementado en
  `SaveChanges` y marcado `IsConcurrencyToken()`.
- Un solo escritor: el agente es el único proceso que abre el archivo.
- `PRAGMA journal_mode=WAL`, `busy_timeout=5000`, `synchronous=FULL` para documentos fiscales
  y ventas.
- Los dos proveedores (SQLite y PostgreSQL) **no comparten migraciones**. Contextos separados,
  mapeos separados, mismo dominio.

---

## 18. Arnés de caos

Sin esto, las pruebas de §17 de la spec no son repetibles ni demostrables.

```
tools/chaos  →  proxy TCP entre agente y servidor
               ├─ cortar (drop)      ├─ latencia variable
               ├─ perder respuestas  ├─ duplicar
               ├─ reordenar          └─ reloj desplazado
```

Escenarios automatizados:

| Escenario | Verificación |
|---|---|
| Corte durante `POST /sync/push` | Sin duplicados al reconectar |
| Corte durante la transacción local | Venta entera o inexistente, nunca a medias |
| Kill -9 del agente con venta abierta | Carrito recuperado desde SQLite |
| Reinicio de la PC midiendo | Outbox intacto |
| Reenvío del mismo lote 10 veces | Una sola venta |
| Hueco de secuencia | `409` y recuperación |
| Evento envenenado | Cola sigue, excepción registrada |
| Cupo agotado offline | Bloqueo del producto, venta del resto |
| Tasa rancia 30 h | Venta permitida con marca `stale` |
| Folio al 95 % | Bloqueo preventivo |
| Impresora desconectada | Venta confirmada, job en cola |
| Cierre de turno sin red | Z válido localmente, conciliado al sincronizar |
| 2 terminales, última unidad | Una gana, la otra registra discrepancia |
| 72 h offline | Bloqueo con anulación supervisada |
