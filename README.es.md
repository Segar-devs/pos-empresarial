# POS Empresarial

**Punto de venta local-first para comercios venezolanos.** Cada caja vende sin red y
sincroniza cuando vuelve la conexión; el servidor central consolida, concilia y audita.

Angular 22 · .NET 10 · PostgreSQL 17 · SQLite (outbox) · Playwright

![Venta](docs/screenshots/01-venta.png)

---

## 🧭 Qué resuelve

Un POS de mostrador no puede depender de internet. Si la red se cae a media venta, la
caja tiene que seguir cobrando y cuadrar sola después. Ese es el problema que ataca
este sistema.

| Problema real | Cómo lo resuelve |
|---|---|
| "Se cayó el internet y no puedo cobrar" | La caja escribe en SQLite local; la venta no espera al servidor |
| "El servidor se enteró de la venta tres días después" | Bandeja de salida (outbox) con eventos idempotentes y reintentos |
| "Dos cajas venden el mismo producto y descuadran el stock" | Folios y eventos por terminal; el servidor concilia y detecta conflictos |
| "No sé qué pasó con esta venta" | Trazabilidad completa: evento local, envío, recepción y auditoría |
| "Cobro en bolívares pero compro en dólares" | Doble moneda con tasas BCV, impuestos y totales por moneda |
| "El cajero no puede tocar la administración" | Roles y permisos: dueño, administrador, cajero |

---

## 🖼️ Capturas

| Venta | Cobro | Catálogo |
|---|---|---|
| ![Venta](docs/screenshots/01-venta.png) | ![Cobro](docs/screenshots/02-cobro.png) | ![Productos](docs/screenshots/03-productos.png) |

| Descuento | Devolución | Ticket |
|---|---|---|
| ![Descuento](docs/screenshots/04-descuento.png) | ![Devolución](docs/screenshots/05-devolucion.png) | ![Ticket](docs/screenshots/06-ticket.png) |

| Ventas | Equipos | Usuarios y roles |
|---|---|---|
| ![Ventas](docs/screenshots/07-ventas.png) | ![Equipos](docs/screenshots/08-equipos.png) | ![Usuarios](docs/screenshots/09-usuarios.png) |

| Ajustes | Pantalla del cliente | Bloqueo |
|---|---|---|
| ![Ajustes](docs/screenshots/10-ajustes.png) | ![Pantalla cliente](docs/screenshots/11-pantalla-cliente.png) | ![Bloqueo](docs/screenshots/12-lock.png) |

---

## 🛠️ Stack

| Parte | Tecnología |
|---|---|
| Cliente de caja | Angular 22 + TypeScript (SPA de escritorio para mostrador) |
| Servidor central | ASP.NET Core (.NET 10) con capas Domain / Application / Contracts |
| Persistencia central | PostgreSQL 17 con EF Core, Inbox y ChangeLog |
| Persistencia local | SQLite con outbox por terminal |
| Sincronización | Protocolo propio de eventos idempotentes por terminal |
| Hardware | ESC/POS (impresora y cajón), báscula, pantalla del cliente |
| Pruebas | xUnit + pruebas de integración contra PostgreSQL real · Vitest · Playwright (E2E) |

---

## 🏗️ Arquitectura

```
Caja (por terminal)                     Servidor central
┌──────────────────────────┐            ┌───────────────────────────┐
│ Angular 22 (mostrador)   │            │ ASP.NET Core (.NET 10)    │
│        ↓                 │            │        ↑                  │
│ Agente local (.NET)      │  eventos   │ Pos.Api                   │
│  SQLite + Outbox  ───────┼───────────→│  Inbox + ChangeLog        │
│  ESC/POS, báscula        │  idempot.  │  PostgreSQL 17            │
└──────────────────────────┘            └───────────────────────────┘
```

Cada venta se escribe primero en local y queda en la bandeja de salida. El agente la
envía cuando hay red. El servidor recibe eventos idempotentes: si un envío se repite,
no se duplica la venta. El stock se concilia por terminal y cualquier conflicto queda
registrado para revisión.

```
backend/
  Pos.Domain/                  dinero, cantidades y reglas (sin dependencias)
  Pos.Application/             casos de uso
  Pos.Contracts/               DTOs y sobres de sincronización
  Pos.Infrastructure.Sqlite/   almacén local del agente (Outbox)
  Pos.Infrastructure.Postgres/ servidor central (Inbox, ChangeLog)
  Pos.Sync/                    cupos, folios y scheduler del agente
  Pos.Hardware/                ESC/POS, cajón, báscula, fiscal
  Pos.LocalAgent/              servicio local por caja (en desarrollo)
  Pos.Api/                     servidor central
  Pos.Worker/                  trabajos en segundo plano
apps/pos-client/               cliente Angular del mostrador
tests/                         Pos.UnitTests · Pos.IntegrationTests
infra/db/                      bootstrap SQL
docs/                          plan maestro, diseño offline, decisiones, inventario
```

---

## 📊 Estado

| Capa | Pruebas | Estado |
|---|---|---|
| Backend (.NET) | **250** unitarias e integración contra PostgreSQL real | ✅ |
| Cliente (lógica pura) | **70** | ✅ |
| E2E (Playwright contra el stack) | **19** | ✅ |

Incluye pruebas de aceptación **offline** (vender sin red y sincronizar al volver) y de
**multi-caja con caos de red** (dos terminales, cortes y reconexión).

En desarrollo activo: agente local por caja y sincronización de catálogo en segundo plano.

---

## Requisitos

| Herramienta | Versión |
|---|---|
| .NET SDK | 10.0.404 |
| PostgreSQL | 17.9 |
| Node.js | 24 + Angular CLI 22 |

Los binarios de PostgreSQL están en `C:\Program Files\PostgreSQL\17\bin` y **no** están en el PATH.

---

## Base de datos

### Crear la base de desarrollo (una sola vez)

Conectado a la base `postgres` como superusuario, ejecutar `infra/db/00-bootstrap.sql`.
Crea el rol `pos_app` (sin privilegios de superusuario ni de `CREATEDB`) y la base `pos_dev`.

### Base de pruebas

Las pruebas de integración necesitan una base **aparte**, cuyo nombre contenga `test`:

```sql
CREATE DATABASE pos_test WITH OWNER = pos_app ENCODING = 'UTF8' TEMPLATE = template0;
```

El fixture borra y recrea el esquema `public` en cada corrida.

### Migraciones

```powershell
$env:POS_CENTRAL_DB = "Host=127.0.0.1;Port=5432;Database=pos_dev;Username=pos_app;Password=***;"
dotnet ef database update -p backend/Pos.Infrastructure.Postgres -s backend/Pos.Api
```

---

## Ejecutar

```powershell
$env:POS_CENTRAL_DB = "Host=127.0.0.1;Port=5432;Database=pos_dev;Username=pos_app;Password=***;"
dotnet run --project backend/Pos.Api
```

La API escucha en `http://localhost:5122` (lo define `launchSettings.json`).

### Verificar

```powershell
Invoke-RestMethod http://localhost:5122/health
```

### POS Agent (una caja)

Cada terminal ejecuta su propio agente. La configuración va por `Agent` en `appsettings.json`
o por variables de entorno con doble guion bajo.

```powershell
$env:Agent__TerminalId   = 'T-0001'
$env:Agent__DatabasePath = 'C:\PosAgent\caja1.db'
$env:Agent__CentralUrl   = 'http://192.168.1.10:5122/'
$env:Agent__SeedDemoData = 'true'   # solo desarrollo: catálogo y usuarios de demo
dotnet run --project backend/Pos.LocalAgent --no-launch-profile
```

El agente escucha **solo en `127.0.0.1:5199`**. Todas las rutas salvo `/local/health` exigen
el header `X-Agent-Token`. El token se genera en el primer arranque:

```
%LOCALAPPDATA%\PosAgent\agent.token
```

| Endpoint | Uso |
|---|---|
| `GET /local/health` | Conexión, pendientes, horas offline, si requiere atención |
| `GET /local/setup` | Si el equipo ya está configurado (primer arranque) |
| `POST /local/setup` | Registra negocio, tasas y administrador. Sin sesión, una sola vez |
| `GET/PUT /local/settings` | Datos del negocio y redondeo |
| `PUT /local/settings/rates` | Tasa BCV USD o EUR cargada a mano, versionada |
| `POST /local/settings/rates/sync` | Consulta el sitio del BCV ahora y versiona lo que cambió |
| `GET/POST/PUT/DELETE /local/users` | Alta, edición y baja de usuarios (solo administrador) |
| `GET /local/display` | Vista de solo lectura para la pantalla del cliente (sin sesión) |
| `GET /local/cart/held` | Ventas apartadas de esta caja |
| `POST /local/cart/hold` | Aparta la venta actual con un nombre opcional |
| `POST /local/cart/held/{id}/resume` | Devuelve una venta apartada al mostrador |
| `DELETE /local/cart/held/{id}` | Descarta una venta apartada (queda como abandonada) |
| `POST /local/sales` | Registra venta y la encola en la misma transacción |
| `GET /local/sales` | Últimas ventas de la caja |

### Primer arranque

Un equipo nuevo no tiene negocio ni usuarios. El cliente muestra un asistente que pide:

1. Datos del negocio (nombre, RIF con su tipo J/G, teléfono, dirección, si el precio incluye IVA).
2. Tasas del BCV en dólares y, opcionalmente, en euros.
3. Nombre y PIN del administrador. Al terminar, ese usuario entra directo.

Desde **Administración → Ajustes** se cambian los datos y las tasas; desde **Usuarios** el
administrador crea al resto del personal. El PIN se verifica en el equipo, así que se puede
entrar sin conexión.

`Agent__SeedDemoData=true` siembra catálogo y usuarios de demostración (solo desarrollo y
pruebas). En una instalación real debe quedar en `false`.

### Tasas del BCV

El BCV no publica una API, así que el agente lee la **portada oficial** (`www.bcv.org.ve`), toma
las tasas de los bloques `id="dolar"` e `id="euro"` y las guarda versionadas. Se consulta cada
hora y **solo se crea una versión nueva si el valor cambió**.

```powershell
$env:Agent__Bcv__Enabled        = 'true'    # false = carga manual
$env:Agent__Bcv__Url            = 'https://www.bcv.org.ve/'
$env:Agent__Bcv__IntervalMinutes = '60'
$env:Agent__Bcv__TimeoutSeconds  = '20'
```

En **Ajustes** se ve la última lectura y el error del último intento, con un botón **Actualizar
ahora**. Si el sitio falla, la tasa anterior sigue vigente y las ventas no se detienen: la
automatización nunca puede bloquear la caja.

La lectura está aislada en `BcvSiteParser` (probada contra el HTML real) e `IBcvRateSource`, así
que si mañana aparece una API oficial solo se cambia esa implementación.

### Impresora y báscula

Se configuran por `Agent:Printer` y `Agent:Scale`; sin equipos el POS vende igual. La impresora
tiene cuatro modos y la báscula tres, pensados para poder **probar todo sin comprar el hardware**:

```powershell
# Impresora: escribe el ESC/POS real a un archivo (modo de prueba)
$env:Agent__Printer__Kind    = 'File'
$env:Agent__Printer__Address = 'C:\PosAgent\prints'
$env:Agent__Printer__Width   = '42'       # 42 columnas = 80 mm; 32 = 58 mm
$env:Agent__Printer__OpenDrawer = 'true'  # abre el cajón al imprimir

# Báscula: el peso se fija por API, sin balanza conectada
$env:Agent__Scale__Kind = 'Simulated'
```

| Impresora | Dirección | Uso |
|---|---|---|
| `Disabled` | — | Sin impresora: la interfaz usa el diálogo del sistema |
| `File` | carpeta | Pruebas: deja el ticket binario en disco |
| `Network` | `192.168.1.50:9100` | Térmica de red (RAW, el estándar) |
| `Serial` | `COM3` | USB que se monta como puerto serie |

| Báscula | Dirección | Uso |
|---|---|---|
| `None` | — | El peso se teclea en la ventana de peso |
| `Simulated` | — | El peso se fija con `POST /local/scale/simulate` |
| `Serial` | `COM3` | Balanza que manda el peso por serie |

```http
GET  /local/print                  # estado, destino, última impresión y último error
POST /local/print/test             # ticket corto de prueba (ancho, letra, cajón)
POST /local/print/ticket/{saleId}  # ticket real
GET  /local/scale                  # estado de la báscula
GET  /local/scale/weight           # peso en gramos
POST /local/scale/simulate         { "grams": 2500 }
```

En **Ajustes → Equipos** se ve el estado real de la caja: destino, última impresión, último error,
un botón **Imprimir prueba**, la lectura de la báscula y —en modo simulado— el peso a fijar. Un
fallo de impresión **no bloquea la venta**: el dinero ya está cobrado y el ticket se puede
reintentar.

El transporte (archivo, red, serie) y la lectura de la balanza están aislados en
`IPrinterTransport` y `ScaleParser`; conectar el equipo definitivo solo cambia el destino.

### Moneda en pantalla

El cobro es siempre en bolívares: es la moneda de cuenta y la que exige la caja. Lo que se puede
elegir es **cómo se muestran los importes**, con dos ajustes independientes en `Ajustes`:

| Ajuste | Dónde manda |
|---|---|
| **Moneda en el carrito** | Precios del catálogo, líneas del carrito y total |
| **Moneda en la pantalla del cliente** | Segundo monitor |

Reglas de cada modo:

| Modo | Catálogo | Carrito | Total |
|---|---|---|---|
| **Solo bolívares** | `Bs 12,00` | Bs | `Bs 125,50` |
| **Bolívares + dólares** | `$ 0,01` (solo dólares) | Bs | `Bs 125,50` + `≈ $ 0,14` |
| **Dólares + bolívares** | `$ 0,01` | USD | `$ 0,14` |

En el modo "ambos" el dólar aparece **una sola vez por superficie**: en la tarjeta del producto y
como referencia del total. Las líneas no repiten la conversión, para que el carrito se lea rápido y
no haya diferencias de centavos entre la suma de líneas y el total.

El **ticket no depende de esos ajustes**: siempre lleva el total en bolívares, que es lo que se
cobra, y su referencia en dólares debajo (si hay tasa).



### Ventas en espera

Cuando un cliente se demora o le surge algo, el cajero pulsa **En espera**, escribe un nombre
opcional y la venta sale del mostrador con sus líneas y sus precios intactos. Al volver, se
retoma desde la misma hoja; si no compra, se descarta.

- Solo puede haber **una venta activa**: para retomar otra hay que cobrar, apartar o vaciar la
  actual (el agente lo impide con un 409 explicado).
- El tope es de **20 ventas en espera**.
- Descartar **no borra**: la marca como abandonada, para poder auditar qué se dejó de cobrar.

### Pantalla del cliente

`Pantalla cliente` en la barra abre `/pantalla` en una ventana aparte, para arrastrarla al
segundo monitor. Es una vista de **solo lectura** que no necesita sesión: muestra el carrito, el
total en Bs, la referencia en dólares y, al cobrar, el pago y el vuelto durante 45 segundos.

No expone costos, usuarios ni ajustes. Si el agente no responde, avisa en la esquina y sigue
reintentando; nunca bloquea la caja.

---

## Pruebas

Tres niveles, cada uno con un objetivo distinto.

### Backend (250)

```powershell
$env:POS_TEST_DB = "Host=127.0.0.1;Port=5432;Database=pos_test;Username=pos_app;Password=***;"
dotnet test backend/Pos.sln
```

Reglas de negocio, persistencia y protocolo de sincronización.

### Frontend: lógica pura (70)

```powershell
cd apps/pos-client
npx ng test --watch=false
```

`money.ts` (lectura de importes y tasas), `payment-math.ts` (pago dividido, vuelto y bloqueos),
`pricing.ts` (precio en Bs de un producto referenciado en divisa) y `rif.ts` (documento J/G con
guiones automáticos). **La aritmética del cobro vive en un módulo puro** para poder probarla sin
montar el componente.

### E2E contra el stack real (19)

```powershell
cd apps/pos-client
npx playwright test
```

Levanta un agente propio (puerto 5210, base `e2e-agent.db`) y un dev server con proxy
`proxy.e2e.json` (puerto 4210). No toca tu entorno de desarrollo.

| Prueba | Qué verifica |
|---|---|
| Bloqueo | PIN incorrecto se rechaza; el correcto entra |
| Venta exacta | Carrito, total, cobro con Enter y ticket impreso con el total correcto |
| Pago dividido | Dos medios, cobertura exacta y **dos pagos en el backend** |
| Administración | El dueño ve el menú y entra a Productos |
| Permisos | El cajero no ve el menú y `/admin` lo devuelve a la venta |
| Tasa BCV | Cambiar la tasa en Ajustes mueve el precio en Bs del producto y del catálogo |
| RIF | Elegir J/G y teclear el código arma los guiones y guarda `G-40987654-3` |
| Ventas en espera | Apartar con nombre, retomar y descartar sin perder las líneas |
| Pantalla del cliente | Muestra el carrito y el vuelto sin sesión de cajero |
| Moneda | Catálogo en dólares, carrito y pantalla configurados por separado |
| IVA | El alta no pregunta impuesto; el producto toma el de Ajustes |
| SKU | Un producto se guarda sin SKU y la columna se oculta si nadie lo usa |
| Peso | 7,5 kg de un producto por kilo se cobran y se imprimen como tal |
| Báscula | La báscula simulada fija 6 kg y la venta se cobra por ese peso |
| Equipos | Ajustes muestra la impresora, imprime una prueba y lee la báscula |
| Cantidad y descuento | El botón + sube la cantidad y el 10 % se ve en el carrito y en el ticket |
| Devolución | Desde Ventas se devuelve una unidad y queda la nota con su motivo |
| Cierre de turno | El arqueo se imprime y el cajón se abre desde la hoja del turno |
| Usuarios | El administrador crea un cajero y ese cajero entra con su PIN |

La automatización del BCV se prueba en el backend (parser contra HTML real y servicio con una
fuente falsa). En E2E se apaga (`Agent__Bcv__Enabled=false`) para que la suite no dependa de
internet ni de la tasa que publique el banco ese día.

### Lo que estas pruebas garantizan (y lo que no)

El cliente **no calcula reglas de negocio**: muestra lo que el agente devuelve. Por eso las
pruebas del frontend no reimplementan impuestos ni precios; verifican tres cosas:

1. Que los importes que se teclean y se muestran son exactos (centavos, coma decimal).
2. Que el flujo no permite llegar a un cobro que el backend va a rechazar.
3. Que lo que llega al backend es lo que el cajero vio en pantalla.

La autoridad sigue siendo el agente: si el cliente y el agente discrepan, gana el agente y la
venta se rechaza con un mensaje.


```powershell
$env:POS_TEST_DB = "Host=127.0.0.1;Port=5432;Database=pos_test;Username=pos_app;Password=***;"
dotnet test backend/Pos.sln
```

| Proyecto | Qué cubre |
|---|---|
| `Pos.UnitTests` | Dinero, cantidades, descuentos, redondeo, impuestos, ESC/POS y cierre de turno |
| `Pos.IntegrationTests` | Almacén SQLite, carrito, devoluciones, reportes, protocolo de sync y fallos de red |

### Prueba de aceptación offline

```powershell
powershell -File tools\acceptance\e2e-offline.ps1
```

Levanta el servidor y una caja, vende, **apaga el servidor**, vende sin conexión, reinicia el
agente, vuelve a levantar el servidor y verifica en PostgreSQL que no se perdió ni se duplicó
nada. Requiere que `pos_dev` exista.

### Prueba de aceptación multi-caja con caos

```powershell
powershell -File tools\acceptance\e2e-multicaja.ps1
```

Dos cajas (`T-E2E-A` y `T-E2E-B`) con bases separadas. Venden con conexión, se apaga el
servidor, siguen vendiendo, se reinicia una caja a la fuerza, vuelve el servidor y ambas
sincronizan. Después la caja B se reinicia con **fallos de red al 100 %**
(`Agent__ChaosFailureRate`): acumula sin perder nada y drena la cola al quitar el caos.

Resultado esperado: 7 eventos, 7 únicos, 2 terminales, sin duplicados.

### Caos de red

```powershell
$env:Agent__ChaosFailureRate = '0.3'   # 0 a 1
$env:Agent__ChaosLatencyMs  = '500'
```

El `ChaosHandler` simula fallos y latencia en el cliente HTTP del agente. En producción queda en
0 y el paso es transparente.

---

## Cliente Angular

```powershell
cd apps/pos-client
npm start
```

Abre `http://localhost:4200`. El cliente habla con el agente **solo** a través del proxy de
desarrollo (`proxy.conf.json` → `127.0.0.1:5199`), así que no hay CORS ni puertos cruzados.

Requiere que el agente corra con el mismo token que declara `src/app/core/config.ts`:

```powershell
$env:Agent__Token = 'dev-token'
```

En escritorio, ese token lo inyecta el proceso principal de Electron desde
`%LOCALAPPDATA%\PosAgent\agent.token`; nunca se sirve al navegador.

### Teclado

| Tecla | Acción |
|---|---|
| `F2` o `/` | Enfocar la búsqueda |
| `Enter` en la búsqueda | Agrega el primer resultado (así funciona un lector de códigos) |
| `Ctrl+Enter` o `F12` | Cobrar |
| `Esc` | Limpiar búsqueda o cerrar el importe libre |
| `0`–`9`, `,` | Importe libre (dentro del modal) |

### Catálogo

```http
GET /local/catalog?search=cafe&categoryId=<guid>&limit=60
GET /local/catalog/categories
```

La búsqueda **ignora tildes** (`cafe` encuentra `Café molido`) y prioriza el SKU o el código
de barras exacto. El filtro se hace en memoria sobre el catálogo local: son cientos de filas y
la corrección vale más que microoptimizar SQL.

El agente siembra un catálogo de demostración la primera vez que arranca con la base vacía
(`CatalogSeeder`): 17 variantes en 6 categorías, con IVA 16 % y productos exentos. En producción
el catálogo llegará por el `ChangeLog` del servidor central.

### Cantidades y descuentos

En el carrito, cada línea por unidad tiene **− / +**; las de peso abren el teclado para corregir
los kilos sin borrar la línea. El botón **%** de la línea —o el del encabezado para todo el
carrito— abre el descuento en porcentaje (0–100 %). El descuento general **reemplaza** el de cada
línea. Todo se recalcula en el agente; la interfaz solo muestra el resultado.

### Carrito con impuestos

```http
POST  /local/cart/lines  { "variantId": "<guid>", "quantityMilli": 1000 }
POST  /local/cart/lines  { "amountMinor": 25000, "currency": "VES" }
PATCH /local/cart/lines/{lineId}  { "quantityMilli": 3000, "discountBasisPoints": 1000 }
PATCH /local/cart/discount       { "discountBasisPoints": 1000 }
```

El agente congela en cada línea el precio, la tasa y el modo (con o sin impuesto incluido). El
impuesto se calcula **por línea**, no sobre el total: si se calcula sobre la suma, el ticket no
cuadra por un céntimo.

La cantidad se corrige con el mismo endpoint (`1000` = una unidad). El descuento va en **puntos
base** (`1000` = 10 %) y se aplica sobre el bruto de la línea: primero se descuenta y después se
calcula el IVA, para que la base impresa en el ticket cuadre con el impuesto. El descuento general
reemplaza el de cada línea, no se suma. La venta guarda una copia de las líneas con su descuento,
así que el ticket se puede reimprimir sin depender del carrito.

### Cobro y medios de pago

```http
GET  /local/payments
POST /local/cart/checkout
{
  "cashierName": null,
  "payments": [{ "methodId": "<guid>", "amountMinor": 19200, "reference": null }]
}
```

Reglas que aplica el agente antes de registrar la venta:

- Sin pagos → **400** `pagos_requeridos`.
- La suma no cubre el total → **409** `pago_insuficiente` con `requiredMinor` y `paidMinor`.
- Vuelto solo si hay un medio que afecta al cajón: **409** `vuelto_requiere_efectivo`.
- Un medio `OnlineOnly` se deshabilita sin conexión; el servidor no lo acepta si se fuerza.
- La venta, sus pagos y el evento de Outbox se guardan **en la misma transacción**.

Medios sembrados: Efectivo Bs, Pago Móvil, Transferencia, Punto de venta y Crédito interno.
Son datos, no código: añadir Zelle o USDT es insertar una fila.

El evento `SaleRegistered` va en **schemaVersion 2** e incluye el desglose de pagos, para que el
servidor pueda consolidar por medio de pago sin consultar la terminal.

## Acceso y roles

La caja se bloquea al abrir y pide **PIN**, no correo ni contraseña: el cajero elige su nombre y
marca 4–8 dígitos. El hash (PBKDF2-SHA256 con sal) vive en el SQLite de la terminal, así que el
login **funciona sin internet**.

```http
GET  /local/auth/users
POST /local/auth/login   { "userId": "<guid>", "pin": "1234" }
POST /local/auth/logout
GET  /local/auth/me
```

Reglas:

- 5 intentos fallidos bloquean la cuenta 1 minuto.
- La sesión caduca a los 15 minutos de inactividad y se desliza con cada petición.
- La sesión vive en memoria del agente: un reinicio exige volver a entrar.
- Toda la API local salvo `/local/health` y `/local/auth/*` exige `X-Session-Token`.
- **El cajero de la venta sale de la sesión**, nunca de lo que envíe el cliente.

Usuarios sembrados (cambiar en producción):

| Usuario | Rol | PIN |
|---|---|---|
| Dueño | Administrador | `1111` |
| Luis | Supervisor | `2222` |
| Ana | Cajero | `1234` |

## Administración

Solo **Administrador** y **Supervisor** entran al panel (`/admin`). El cajero nunca ve el enlace.

### Productos

```http
GET    /local/catalog/products?includeInactive=true
POST   /local/catalog/products
PUT    /local/catalog/products/{id}
DELETE /local/catalog/products/{id}      # baja lógica
POST   /local/catalog/import             { "csv": "sku,barcode,nombre,..." }
```

- La baja **desactiva**; no borra. Una venta histórica referencia esas variantes.
- Un SKU o código de barras repetido se rechaza con un mensaje concreto.
- Al editar, las presentaciones que se quitan se desactivan solas.

**CSV de importación** (encabezado obligatorio; `nombre` y `precio` son requeridos, `sku` es opcional):

```
sku,barcode,nombre,variante,categoria,impuesto,precio,moneda,unidad
AGU-600,7591234500019,Agua mineral 600 ml,,Bebidas,IVA 16 %,"12,50",VES
POLLO-1,,Pollo entero,,Carnicería,IVA 16 %,10.00,USD,kg
```

Los SKU existentes se actualizan, las categorías que no existen se crean, y una fila mala se
reporta sin frenar el resto. Una fila **sin SKU crea** un producto nuevo: para actualizar uno
existente hace falta que la fila traiga su SKU. El formulario de producto no pide categoría ni
obliga a usar SKU: si se deja vacío, el producto se guarda sin código interno.

La columna **`unidad`** acepta `kg` para los productos que se venden por peso; sin ella, se vende
por unidad. En la caja, tocar un producto por kilo abre un teclado de peso: se escribe `7,5` o
`0,250` y el agente calcula el importe con el precio por kilo. El carrito y el ticket muestran
`7,5 kg × precio/kg`.

El **IVA tampoco se pregunta por producto**: se configura una vez en `Ajustes → IVA (%)` y todos
los productos nuevos lo toman. Cambiar ese porcentaje recalcula los productos que lo usan, porque
la venta lee la tasa del impuesto al agregar la línea; las ventas ya cerradas conservan la suya.

Un producto **exento** solo se puede dar de alta por CSV (`impuesto = Exento`): el formulario usa
siempre el IVA configurado.

### Reportes

```http
GET /local/reports/day?date=2026-11-15
GET /local/reports/shift/{sessionId}
```

El del día devuelve ventas, total, ticket promedio, desglose por medio de pago, por cajero y los
diez productos más vendidos, además de las devoluciones. El total es **ventas − devoluciones**. Se
calcula sobre las ventas locales, así que funciona sin conexión.

### Ventas y devoluciones

```http
GET  /local/sales?date=2026-11-21&limit=100
GET  /local/sales/{saleId}
POST /local/sales/{saleId}/returns
{ "lines": [{ "saleLineId": "<guid>", "quantityMilli": 1000 }],
  "reason": "Cambio de talla", "paymentMethodId": "<guid>" }
```

La devolución es un documento propio (`SaleKind.Return`) que apunta a la venta original: la venta
no se borra ni se reescribe. Se puede devolver **todo o parte**, línea por línea, y el agente
rechaza devolver más de lo que queda. El reembolso sale por el medio elegido (por defecto,
efectivo), deja su movimiento negativo en la gaveta, su evento `SaleReturned` en la cola de sync y
su ticket marcado como **DEVOLUCIÓN**. Solo Administrador y Supervisor pueden registrar devoluciones.

### Ticket

```http
GET /local/sales/{saleId}/ticket          # documento para pantalla/impresión
GET /local/sales/{saleId}/ticket/escpos   # bytes ESC/POS (58/80 mm)
```

El documento es independiente del formato: la interfaz lo muestra en pantalla y, con impresora
configurada, el **agente envía los bytes ESC/POS** al equipo (archivo, red o serie). Sin impresora
se usa el diálogo del sistema. El ticket sale de las líneas guardadas con la venta, con la tasa y
el descuento congelados. Una devolución imprime `DEVOLUCION` y el número del ticket original.

---

## Turno de caja

```http
GET  /local/cash
POST /local/cash/open       { "openingFloatMinor": 10000 }
POST /local/cash/movements  { "kind": "Withdrawal", "amountMinor": 2500, "reason": "Compra de bolsas" }
POST /local/cash/close      { "countedMinor": 12400, "notes": "Cierre del día" }
POST /local/print/shift/{sessionId}   # cierre en papel con arqueo y firma
POST /local/print/drawer              # abre la gaveta sin imprimir
```

Reglas:

- **Un solo turno abierto por terminal.** Un turno es de la caja, no de la sucursal: dos cajas
  no comparten gaveta.
- **Sin turno abierto no se vende**: el cobro devuelve **409** `sin_turno`.
- El efectivo esperado se **deriva**, nunca se escribe a mano:
  `fondo + ventas en efectivo − devoluciones − retiros + entradas`.
- Una venta anota a la gaveta el **neto**: importe cobrado menos el vuelto entregado.
- Una devolución en efectivo anota un movimiento **negativo**.
- El cierre guarda contado, diferencia y quién lo hizo. No se puede editar después.
- Abrir con fondo `0` es válido; cerrar contando `0` también. Después de cerrar, la hoja del turno
  ofrece **Imprimir cierre** y el botón **Cajón** sigue disponible mientras el turno está abierto.

---

## Protocolo de sincronización

### Registrar una terminal

```http
POST /api/terminals
{ "terminalId": "T-0001", "name": "Caja 1", "branchId": "11111111-1111-1111-1111-111111111111" }
```

### Enviar eventos

```http
POST /api/sync/push
{
  "terminalId": "T-0001",
  "fromSequence": 1,
  "events": [
    { "eventId": "<uuidv7>", "terminalId": "T-0001", "sequence": 1,
      "type": "SaleRegistered", "aggregateId": "S-1", "schemaVersion": 1,
      "occurredAtLocal": "2026-11-14T06:00:00Z", "payload": { "total": "125.50" } }
  ]
}
```

Garantías verificadas por pruebas:

- Reenviar el mismo lote **no duplica**.
- Un hueco de secuencia devuelve **409** con `expectedSequence`.
- La secuencia **nunca retrocede**.
- Una terminal no registrada devuelve **404**.

### Traer cambios maestros

```http
GET /api/sync/pull?cursor=0&limit=200
```

Cursor demasiado antiguo → **410**, la terminal debe pedir una instantánea completa.

---

## Notas de seguridad

- La aplicación se conecta como `pos_app`, nunca como `postgres`.
- `pos_app` **no** tiene `CREATEDB` ni superusuario.
- Las cadenas de conexión van por variable de entorno (`POS_CENTRAL_DB`, `POS_TEST_DB`),
  nunca en el repositorio.
- La contraseña del superusuario local es débil; conviene cambiarla antes de cualquier
  despliegue fuera de este equipo.

---

[English](README.md) | **Español**

## Licencia

Propietaria. Copyright © 2026 Segar Devs. Todos los derechos reservados.
Se permite leer y evaluar el código; no se autoriza su uso, copia, modificación ni distribución sin permiso escrito.
Ver [LICENSE](LICENSE).
