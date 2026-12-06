# Inventario del sistema — estado real

Fecha: 2026-11-15. Refleja lo que **existe en código y está verificado**, no lo que está planeado.

---

## 1. Vista general

```
┌──────────────────────────┐
│  POS Agent (una por caja) │  API localhost + SQLite + Outbox
│  .NET 10 · 127.0.0.1:5199 │
└────────────┬─────────────┘
             │ REST + token
┌────────────▼─────────────┐
│  Servidor central         │  PostgreSQL 17 · Inbox · ChangeLog
│  .NET 10 · :5122          │
└──────────────────────────┘
             ▲
┌────────────┴─────────────┐
│  Cliente Angular 22       │  zoneless · signals · PrimeNG no usado
│  :4200 (dev)              │
└──────────────────────────┘
```

La caja **no depende** del servidor para cobrar. El servidor consolida, deduplica y audita.

---

## 2. Proyectos .NET

| Proyecto | Archivos | Estado |
|---|---:|---|
| `Pos.Domain` | 13 | Implementado |
| `Pos.Contracts` | 3 | Implementado |
| `Pos.Infrastructure.Sqlite` | 14 + 4 migraciones | Implementado |
| `Pos.Infrastructure.Postgres` | 9 + 1 migración | Implementado |
| `Pos.LocalAgent` | 10 | Implementado |
| `Pos.Api` | 3 | Implementado |
| `Pos.Application` | 0 | **Vacío** (reservado) |
| `Pos.Sync` | 0 | **Vacío** (reservado) |
| `Pos.Hardware` | 0 | **Vacío** (reservado) |
| `Pos.Worker` | 2 | Esqueleto del template |

---

## 3. Dominio (`Pos.Domain`)

**Dinero y cantidades**
- `Money`: importe en unidades mínimas + moneda obligatoria. Sumar monedas distintas lanza excepción.
- `Quantity`: milésimas (1,350 kg = 1350).
- `RoundingRule`: redondeo de góndola (céntimo, décima, bolívar, hacia arriba).
- `Currency`: VES, USD, EUR.

**Precios e impuestos**
- `Pricing.Compute`: base, impuesto y total por línea.
- Soporta precio **con IVA incluido** y **sin IVA**.
- Redondeo por línea, nunca sobre la suma.

**Catálogo**
- `Category`, `TaxRate` (fracción; 0,16 = 16 %).
- `Product` + `ProductVariant` (SKU, código de barras, precio, moneda).
- Variantes desde el inicio: tallas/colores sin migrar después.

**Ventas y pagos**
- `Sale`, `SalePayment`.
- `PaymentMethod`: código, nombre, tipo, moneda, afecta cajón, requiere referencia, política offline.
- `PaymentKind`: Cash, Card, Transfer, Wallet, Credit.
- `OfflinePolicy`: Allowed, StoreAndForward, OnlineOnly.
- `PaymentIntent` / `PaymentRequest`.
- Excepciones: carrito vacío, moneda distinta, pago insuficiente, vuelto sin efectivo, medio inexistente.

**Configuración**
- `BusinessSettings.PricesIncludeTax` (por defecto `true`).

---

## 4. POS Agent (`Pos.LocalAgent`)

### Endpoints

| Método | Ruta | Uso |
|---|---|---|
| GET | `/local/health` | Estado, pendientes, horas offline |
| GET | `/local/setup` | Si el equipo ya está configurado |
| POST | `/local/setup` | Negocio, tasas y administrador (sin sesión, una vez) |
| GET | `/local/auth/users` | Usuarios para la pantalla de bloqueo |
| POST | `/local/auth/login` | Login por PIN |
| POST | `/local/auth/logout` | Cierra la sesión |
| GET | `/local/auth/me` | Valida la sesión guardada |
| GET | `/local/catalog` | Búsqueda por nombre, SKU o código |
| GET | `/local/catalog/categories` | Categorías |
| GET | `/local/catalog/products` | Catálogo plano para administración |
| GET | `/local/catalog/taxes` | Impuestos |
| POST/PUT/DELETE | `/local/catalog/products[/{id}]` | Alta, edición y baja |
| POST | `/local/catalog/import` | Importación CSV |
| GET | `/local/payments` | Medios de pago y disponibilidad offline |
| GET | `/local/cart` | Carrito activo |
| POST | `/local/cart/lines` | Agrega variante o importe libre |
| DELETE | `/local/cart/lines/{id}` | Quita línea |
| DELETE | `/local/cart` | Vacía |
| POST | `/local/cart/checkout` | Cobra con pagos |
| POST/DELETE | `/local/cart/held[/{id}]` | Ventas en espera: listar, apartar, retomar, descartar |
| GET | `/local/display` | Pantalla del cliente (solo lectura, sin sesión) |
| POST/GET | `/local/sales` | Venta directa / últimas ventas |
| GET | `/local/sales/{id}/ticket` | Ticket JSON o ESC/POS |
| GET | `/local/cash`, `POST /local/cash/*` | Turno: abrir, movimientos, cerrar |
| GET | `/local/reports/day` | Reporte del día |
| GET/PUT | `/local/settings` | Datos del negocio, IVA incluido, redondeo |
| PUT | `/local/settings/rates` | Tasa BCV USD/EUR cargada a mano, versionada |
| POST | `/local/settings/rates/sync` | Consulta el BCV ahora y versiona lo que cambió |
| GET/POST/PUT/DELETE | `/local/users[/{id}]` | Gestión de usuarios (administrador) |
| GET/POST | `/local/print[/test]` | Estado de la impresora y ticket de prueba |
| POST | `/local/print/ticket/{id}` | Envía el ticket ESC/POS a la impresora configurada |
| POST | `/local/print/shift/{id}` | Cierre de turno con arqueo y firma |
| POST | `/local/print/drawer` | Abre la gaveta sin imprimir |
| GET | `/local/scale`, `/local/scale/weight` | Estado y lectura de la báscula |
| POST | `/local/scale/simulate` | Fija el peso de la báscula simulada |
| PATCH | `/local/cart/lines/{id}` | Cambia cantidad y descuento de una línea |
| PATCH | `/local/cart/discount` | Descuento general del carrito |
| GET | `/local/sales?date=` | Historial de ventas y devoluciones |
| GET | `/local/sales/{id}` | Detalle con lo que queda por devolver |
| POST | `/local/sales/{id}/returns` | Devolución total o parcial (solo gerencia) |

Todas exigen `X-Agent-Token`. Además, salvo `/local/health`, `/local/auth` y `/local/setup`,
exigen `X-Session-Token` de una persona autenticada.

### Servicios

- `SaleRecorder`: venta + líneas + pagos + evento de Outbox en **una sola transacción**.
- `CartService`: carrito persistido, precio resuelto por tasa, cantidad y descuento, ventas en espera, validación de pagos y vuelto.
- `ReturnService`: devolución total o parcial, control de lo ya devuelto, reembolso y movimiento de gaveta.
- `SalesQueryService`: historial y detalle de ventas, con lo que queda por devolver.
- `CatalogService`: búsqueda **ignorando tildes**, en memoria sobre el catálogo local.
- `SettingsService`: negocio, redondeo y series de tasa con su versión.
- `SetupService`: primer arranque transaccional (negocio + tasas + administrador).
- `UsersService`: alta, edición y baja lógica con guarda del último administrador.
- `TicketService`: datos del negocio, líneas guardadas, tasas aplicadas y cierre de turno.
- `RateSyncService` + `RateSyncWorker`: lee el BCV cada hora y versiona lo que cambió.
- `BcvSiteParser`: extrae las tasas del HTML oficial; probado contra el sitio real.
- `CatalogSeeder`: 17 variantes y 6 categorías (solo demo).
- `TaxRateSeeder`: IVA 16 %, IVA 8 % y exento en toda instalación.
- `PaymentMethodSeeder`: 5 medios.
- `OutboxSyncWorker` + `OutboxSyncService`: envío con backoff, tombstones y detección de colisiones.
- `PrinterService` + `IPrinterTransport`: ESC/POS a archivo, red o serie; cajón incluido.
- `ScaleService` + `ScaleParser`: báscula simulada o serie; el peso se interpreta y se pasa a gramos.
- `AgentRuntimeState`: conexión, horas offline, requiere atención.
- `AgentTokenMiddleware` + `SessionMiddleware`: token de máquina y sesión de persona.

### Almacén local (SQLite)

`outbox_event`, `sync_state`, `sale`, `sale_payment`, `cart`, `cart_line`,
`category`, `tax_rate`, `product`, `product_variant`, `payment_method`, `app_user`,
`cash_session`, `cash_movement`, `business_settings`, `exchange_rate`, `rate_sync_state`.

`cart_line` guarda el precio en Bs **y** la tasa aplicada (`RateSource`, `RateMicros`,
`RateVersion`): una venta se puede auditar cuando la tasa ya cambió. `cart` guarda además el
nombre del cliente y la hora en que se apartó (`HeldAt`) para las ventas en espera.

WAL activo, `synchronous=FULL`, `busy_timeout`, `foreign_keys=ON`, fechas como entero Unix.

---

## 5. Servidor central (`Pos.Api`)

### Endpoints (5)

| Método | Ruta | Uso |
|---|---|---|
| GET | `/health` | Estado de la base |
| POST | `/api/terminals` | Alta de terminal |
| GET | `/api/terminals/{id}` | Consulta |
| POST | `/api/sync/push` | Recibe eventos |
| GET | `/api/sync/pull` | Entrega cambios maestros |

### Base (PostgreSQL 17)

`inbox_message`, `terminal`, `sync_exception`, `change_log`.
Extensiones `pg_trgm` y `unaccent`.

### Garantías implementadas

- **Idempotencia** por doble clave (`terminal_id`+`sequence`, `eventId`).
- **Huecos**: 409 con `expectedSequence`.
- **Colisión de secuencia**: 409 `secuencia_reutilizada` (terminal reinstalada sin renovar identidad).
- **Evento corrupto**: tombstone `EventCorrupted` en la misma posición.
- **Cursor** de pull con 410 si es demasiado antiguo.
- **Desfase de reloj** medido en cada push.
- Los eventos nunca rechazan una venta: las anomalías van a `sync_exception`.

---

## 6. Cliente (`apps/pos-client`)

Angular 22, zoneless, standalone, signals, `OnPush`.

**Pantallas y piezas**
- Asistente de primer arranque: negocio (RIF J/G con guiones automáticos), tasas BCV y
  administrador. Entra directo al terminar.
- Bloqueo por usuario con teclado numérico y PIN.
- Barra superior: terminal, estado (`EN LÍNEA` / `SIN CONEXIÓN`), cola, reloj.
- Banner offline con horas acumuladas; banner de atención si la terminal requiere reaprovisionarse.
- Catálogo: buscador, grilla de tarjetas con color por categoría y chips de categoría **solo si existen**.
- SKU opcional: si se deja vacío el producto se guarda sin código; la columna se oculta si nadie lo usa.
- Venta por peso: los productos por kilo abren un teclado de peso y el carrito muestra `7,5 kg`.
- Carrito: líneas con − / + para la cantidad, descuento por línea o general, quitar y vaciar.
- Hoja de cobro: medios, teclado, recibido, vuelto en vivo, importe exacto, confirmar.
- Modal de importe libre y modal de ticket con RIF, dirección y tasa aplicada.
- Panel: Productos (con precio fijo en Bs, en USD o en EUR), Ventas, Reportes, Ajustes y Usuarios.
- Ventas: historial del día, reimpresión del ticket y devolución total o parcial.
- Cierre de turno imprimible y botón de cajón.
- Ventas en espera: apartar la venta con el nombre del cliente, retomar o descartar.
- Pantalla del cliente: ruta `/pantalla`, sin sesión, con el carrito y el vuelto.
- Ajustes en cuatro secciones (Negocio · Impuestos · Monedas · Equipos): datos, IVA y redondeo, monedas y tasas, impresora y báscula.
- Usuarios: alta, edición, cambio de PIN y baja, con el rol de cada persona.

**Teclado**
`F2`/`/` busca · `Enter` agrega el primer resultado · `Ctrl+Enter` cobra · `Esc` limpia.

**Movimiento**
Animaciones de 120–220 ms sobre `transform` y `opacity`, sin bloquear el cobro. Todo se apaga
con `prefers-reduced-motion`.

---

## 7. Pruebas

| Proyecto | Pruebas | Cubre |
|---|---:|---|
| `Pos.UnitTests` | 115 | Dinero, cantidades, descuentos, redondeo, impuestos, precio por tasa, ESC/POS, impresora, báscula, cierre de turno, parser del BCV |
| `Pos.IntegrationTests` | 135 | SQLite, sync contra PostgreSQL, carrito, cantidad y descuento, venta por peso, devoluciones, tasas congeladas, ventas en espera, catálogo, ajustes, IVA, usuarios, arranque, tasas |
| Cliente (vitest) | 70 | Importes, pesos, fechas de 12 horas, tasas, conversión a dólares, pago dividido, precio derivado y RIF |
| E2E (Playwright) | 19 | Login, venta, pago dividido, permisos, tasa, RIF, ventas en espera, pantalla del cliente, moneda, IVA, SKU opcional, peso, equipos, cantidad, descuento, devoluciones, cierre, usuarios |

**Total: 339.**

Casos notables: reenvío sin duplicar, hueco de secuencia, colisión, tombstone, carrito que
sobrevive al reinicio, impuesto por línea vs. sobre la suma, vuelto asignado al efectivo,
búsqueda sin tildes, cambio de tasa que mueve el catálogo, versión de tasa congelada en la línea,
primer arranque idempotente y guarda del último administrador.

---

## 8. Herramientas y documentación

- `tools/acceptance/e2e-offline.ps1`: prueba de aceptación de punta a punta (apaga el servidor, vende, reinicia, reconecta, verifica en PostgreSQL).
- `infra/db/00-bootstrap.sql`: rol y base de desarrollo.
- `docs/00-plan-maestro.md`, `01-diseno-offline.md`, `02-guia-decisiones.md`.
- `README.md` con runbook completo.

---

## 9. Lo que **no** existe todavía

| Falta | Impacto |
|---|---|
| Emisión de `ChangeLog` | El catálogo no baja del servidor; se siembra o importa local |
| CRUD de categorías | Nacen del CSV de importación o del seed; el alta de producto ya no las pide |
| Producto exento desde la interfaz | El alta usa el IVA configurado; exento solo por CSV |
| Báscula serie/USB | Hay modo simulado; sin balanza física probada |
| Impresora térmica | Hay archivo, red y serie; sin equipo físico probado |
| Aviso de tasa vieja (>24 h) | Se muestra la última lectura, pero no se bloquea la venta |
| Cajón y terminal de pago | El cajón va por la impresora cuando hay una; sin terminal de pago |
| Facturación fiscal | Sin folios ni impresora homologada |
| Electron | El cliente corre en navegador |
| Consolidación de reportes entre cajas | Cada terminal reporta lo suyo |
| Reaprovisionar terminal desde el panel | Una colisión de secuencia exige intervención manual |
| Inventario con cantidades | `TracksStock` existe como bandera, pero no hay existencias ni alertas |
| Clientes y fiado | No se guarda el cliente ni hay cuenta corriente |
| Descuento por importe fijo | Solo hay descuento porcentual |
| Devolver ventas anteriores a este cambio | Las ventas viejas no tienen líneas y no se pueden devolver por línea |
