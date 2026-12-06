# POS Empresarial — Plan Maestro v2

**Arquitectura:** Local-First / Offline-First · **Fecha:** 2026-11-14 · **Estado:** propuesta

> Documento complementario obligatorio: `01-diseno-offline.md`. Ahí están los algoritmos
> concretos (cupos, relojes, dinero en SQLite, folios fiscales, protocolo de sync).

---

## 1. Veredicto

La v2 es **estrictamente superior** a la v1 y a mi propuesta anterior. Tres decisiones son
las correctas y las defendería igual:

1. **POS Agent como servicio local.** Es la pieza que faltaba. Centraliza el dominio en C#,
   sobrevive al cierre de Electron, da acceso controlado a hardware y mantiene SQLite fuera
   del renderer. Un POS que depende de una ventana de Electron para cobrar está mal
   diseñado, sin importar lo bueno que sea el backend.
2. **Cupos de inventario offline por terminal.** Es la respuesta correcta a la sobreventa.
   Mi propuesta de "offline = solo lectura" era segura pero comercialmente inútil; los cupos
   resuelven el problema real sin bloquear la operación.
3. **Núcleo de dominio compartido entre agente y servidor.** Elimina la clase de bug más
   cara de este tipo de sistema: dos implementaciones de impuestos que se desincronizan.

Lo que sigue son las correcciones, no las objeciones.

---

## 2. Las ocho cosas que van a romper si no se diseñan ahora

Ordenadas por costo de arreglarlas tarde.

### 2.1 El carrito debe vivir en el POS Agent, no en Angular

La spec dice "el cliente no decide importes" y "no duplicar reglas en TS y C#", pero no dice
dónde vive el carrito. Si vive en Angular:

- Angular necesita precios, impuestos y descuentos para pintar totales → **reglas duplicadas**,
  exactamente lo que la spec prohíbe.
- Si Electron se cierra o crashea, se pierde la venta en curso.
- "Reanudar venta interrumpida" se vuelve imposible.

**Decisión:** el carrito es un agregado del agente, persistido en SQLite con TTL. La UI es una
proyección de solo lectura que se re-renderiza tras cada operación. Latencia en localhost:
1-2 ms, imperceptible. El cliente nunca calcula un total; lo muestra.

### 2.2 `decimal` en SQLite no existe, y nadie lo descubre hasta producción

EF Core mapea `decimal` a **TEXT** en SQLite. Consecuencia: `ORDER BY total` ordena
lexicográficamente (`"9.00"` > `"100.00"`) y `SUM()` falla. En PostgreSQL funciona; en el
agente no.

**Decisión:** en persistencia, **dinero como `long` en unidades mínimas** y **cantidades como
`long` en milésimas** (1,5 kg = 1500). Todo agregable en SQL, sin floats, sin TEXT. El dominio
C# trabaja con `decimal`; la conversión ocurre en el borde del repositorio.

### 2.3 Son dos tasas, no una, y ambas caducan offline

Venezuela: precios referenciados en USD **o** en EUR, cobro en bolívares, con tasa BCV de cada
divisa. Modelar "una tasa global" obliga a partir el catálogo en dos. Y una tasa rancia
desactualiza el catálogo entero, no un producto.

**Decisión:** dos series de tasa independientes y versionadas; la referencia (`BCV_USD`,
`BCV_EUR` o `FIXED_VES`) es **atributo de cada producto**. La línea de venta congela tasa,
versión y origen. Detalle completo en `01-diseno-offline.md` §7.

### 2.4 Los folios fiscales son un recurso escaso, igual que el inventario

En Venezuela —y en casi toda LATAM— los rangos de numeración fiscal se autorizan **antes** de
usarlos. Un terminal offline solo puede emitir documentos dentro de su rango preasignado. Si
se agota, **no hay factura legal**, aunque haya stock y efectivo.

**Decisión:** el rango de folios por terminal se asigna, se monitorea y se agota exactamente
como un cupo de inventario. Alertas al 80 % y bloqueo preventivo al 95 %. Este es el límite
duro real del offline, no el stock: puedes vender sin existencias con autorización, pero no
puedes facturar sin folios.

**Riesgo mayor:** si el país exige impresora fiscal homologada, **la impresora es la autoridad
de los totales**, no el agente. Eso invalida "el agente calcula todo". Hay que decidir antes de
la fase 2 si el adaptador fiscal es autoridad o solo impresor.

### 2.5 El reloj de cada terminal miente

Equipos con hora adelantada, usuarios que la cambian, CMOS sin batería. Si el orden de los
eventos depende de timestamps, la auditoría y los informes Z son irrecuperables.

**Decisión:** el orden lo da `terminal_id + secuencia` (entero monotónico), nunca la hora. Cada
evento lleva `occurred_at_local`, `occurred_at_server` y `sequence`. El servidor mide el
desfase en cada sync y avisa si supera 2 minutos.

### 2.6 La sincronización jamás puede rechazar una venta ya cobrada

Un cliente pagó. La venta es un hecho, no una propuesta. Si el servidor la rechaza porque
viola una regla, se pierde dinero real y el operador no tiene forma de arreglarlo.

**Decisión:** el servidor **acepta siempre** el hecho y registra la anomalía como excepción
conciliable (`stock_discrepancy`, `price_out_of_band`, `stale_rate`, `over_quota`). Reporte de
conciliación obligatorio antes del cierre contable. Corregir = movimiento compensatorio, nunca
borrar ni reescribir.

### 2.7 Un evento envenenado no puede bloquear la cola

Si un evento falla siempre y el agente reintenta en orden estricto, esa terminal deja de
sincronizar para siempre. Es el bug clásico de las colas de salida.

**Decisión:** secuencia avanza siempre. Los eventos con error de negocio van a
`sync_exceptions`, se marcan `needs_review` y el flujo continúa. Solo los errores de
infraestructura reintentan el mismo evento.

### 2.8 El offline sin límite temporal es irreconciliable

"Conservar todo hasta que pueda sincronizar" suena bien y termina mal: una terminal olvidada
tres semanas genera divergencia imposible de auditar.

**Decisión:** umbrales configurables — aviso a las 24 h, advertencia bloqueante a las 48 h,
bloqueo de ventas nuevas a las 72 h con anulación por supervisor. Aplica a cupos y a folios.

---

## 3. Otros huecos de la spec

| Hueco | Consecuencia | Resolución propuesta |
|---|---|---|
| Medios de pago como `enum` | Cada método nuevo (Pago Móvil, Zelle, USDT) exige migración | Catálogo en base de datos con campos dinámicos. `01-diseno-offline.md` §10 |
| Sin arqueo por moneda | Diferencias fantasma si se cobra en Bs y USD | `CashCount` por moneda, no un total único |
| Sin política de cambio de precios offline | Terminal vende a precio viejo, dueño reclama | El precio de la línea es inmutable; el servidor acepta y marca `price_out_of_band` si el desvío supera tolerancia |
| Sin límite de retención local | SQLite crece a GB en 2 años | Purgar ventas sincronizadas >90 días; conservar documentos fiscales y agregados |
| SignalR sin regla de uso | Se vuelve dependencia oculta de correctitud | SignalR **solo** notifica "hay datos nuevos"; la sincronización real es pull por REST |
| Sin identidad de terminal | Eventos sin origen confiable | Aprovisionamiento con código de emparejamiento → `terminal_id` + certificado de cliente |
| "API local segura" sin definición | Cualquier proceso local la llama | Bind a `127.0.0.1` + secreto por instalación en DPAPI/SecretService, rotado al reinstalar |
| Informes ausentes | No hay cierre de turno | Informe Z local por turno; consolidado en servidor (fase 2) |
| Sin turnos por terminal | Dos cajas comparten un turno y descuadran | El turno es **de la terminal**, no de la sucursal |
| Sin plan de respaldo local | Se pierde el día | Backup de SQLite al cerrar turno y antes de cada migración |

---

## 4. `dev/pos-app` v0.9.0: qué hacer

93 archivos, dominio real y correcto. `money.ts` usa **centavos enteros** (bien), `tax.ts`
congela la tasa en la venta (bien), soporta IVA incluido y excluido (bien). Está mejor
modelado que la mayoría del software del rubro.

Pero está construido sobre la premisa opuesta a la v2: **las reglas viven en TypeScript dentro
del cliente**. En la nueva arquitectura eso es lo prohibido.

**Recomendación (no borrar, no migrar todavía):**

1. **Conservarlo como prototipo de UX y referencia de dominio.** Sus pantallas resuelven
   problemas reales (venta por peso, devoluciones, por cobrar, PIN, cierre de caja) que hay que
   replicar en Angular igual.
2. **Usarlo como suite de paridad.** Portar sus reglas a C# y ejecutar ambas implementaciones
   contra los mismos casos: si `money.ts` y `Money.cs` no coinciden al centavo, hay un bug.
   Es la forma más barata de portar un dominio sin perder comportamiento.
3. **Móvil no vende offline.** Si el móvil también vende, hay que duplicar el dominio (o
   compilar C# a nativo), que es justo lo que la spec prohíbe. Alcance móvil: consulta,
   conteos, dashboard y movimientos autorizados contra el servidor, como ya dice tu §12.

---

## 5. Módulos

```
┌───────────────────────────────────────────────────────────────┐
│                  SERVIDOR CENTRAL (ASP.NET Core 10)           │
│  Catálogo · Ventas · Caja · Inventario · Clientes · Cupos     │
│  Folios · Reportes · Usuarios · Sucursales · Conciliación     │
│  Infra: PostgreSQL 17 · Inbox · SignalR · Background Services │
└──────────────────────────┬────────────────────────────────────┘
                           │ REST (LAN) + SignalR (aviso)
┌──────────────────────────┴────────────────────────────────────┐
│                POS AGENT (servicio .NET 10)                   │
│  Núcleo de dominio compartido (Pos.Domain/Application)        │
│  Carrito persistido · Ventas · Turno · Inventario local       │
│  Outbox · Sincronizador · Hardware · SQLite (WAL)             │
│  API localhost autenticada                                    │
└──────────────────────────┬────────────────────────────────────┘
                           │ HTTP localhost + secreto
┌──────────────────────────┴────────────────────────────────────┐
│         ELECTRON + ANGULAR (solo presentación)                │
│  Recursos versionados con rollback · Sin reglas de negocio    │
└───────────────────────────────────────────────────────────────┘
```

---

## 6. Estructura del repositorio

```
POS-EMPRESARIAL/
├── apps/
│   ├── pos-client/            # Angular (presentación)
│   ├── pos-desktop/           # Electron: shell, updater, hardware IPC
│   └── pos-mobile/            # Ionic (fase 6)
├── backend/
│   ├── Pos.Domain/            # entidades y reglas — sin dependencias
│   ├── Pos.Application/       # casos de uso compartidos
│   ├── Pos.Contracts/         # DTOs, eventos, versiones de contrato
│   ├── Pos.Infrastructure.Sqlite/
│   ├── Pos.Infrastructure.Postgres/
│   ├── Pos.LocalAgent/        # host del agente (servicio + API localhost)
│   ├── Pos.Sync/              # Outbox, Inbox, protocolo, cupos, folios
│   ├── Pos.Hardware/          # ESC/POS, cajón, báscula, lector, fiscal
│   ├── Pos.Api/               # servidor central
│   └── Pos.Worker/            # jobs: reconciliación, respaldos, cupos
├── tests/
│   ├── Pos.UnitTests/         # reglas: dinero, impuestos, cupos, folios
│   ├── Pos.DomainParityTests/ # C# vs pos-app (money.ts, tax.ts)
│   ├── Pos.IntegrationTests/  # Testcontainers: PostgreSQL real
│   ├── Pos.SyncTests/         # particiones, duplicados, orden, reinicios
│   └── Pos.EndToEndTests/     # Playwright contra Electron
├── infra/
│   ├── compose.yaml           # desarrollo
│   ├── deploy/windows/
│   └── backups/
├── tools/
│   ├── seed/
│   └── chaos/                 # proxy con particiones programables
└── docs/
    ├── adr/
    └── manuales/
```

Añadido respecto a tu §4: `Pos.Contracts` (forma de los eventos, versionada) y
`Pos.DomainParityTests`. Sin contratos versionados, un agente viejo y un servidor nuevo se
rompen en silencio durante la actualización escalonada.

---

## 7. Roadmap

Duraciones para **una persona a jornada completa**, con pruebas incluidas.

### Fase 0 — Esqueleto local-first (3-4 semanas)

No es una semana: tu prueba de aceptación es un test de sistemas distribuidos. Incluye además
el **arnés de caos** (proxy TCP con particiones programables y reloj virtual) sin el cual las
pruebas de §17 no son repetibles.

Entregables: dos terminales + agente + SQLite + servidor + PostgreSQL + Outbox/Inbox +
aprovechamiento + `tools/chaos`.

**Aceptación:** tu §15 completa, automatizada, más: matar el agente en medio de una venta y
verificar que la venta existe o no existe, nunca a medias.

### Fase 1 — Núcleo comercial (3-4 semanas)

Dinero, impuestos, monedas y tasa versionada, catálogo con variantes y códigos, clientes,
libro mayor de inventario, usuarios y roles, turnos.

**Aceptación:** suite de paridad C#↔TS en verde; el saldo de inventario cuadra con los
movimientos; una tasa vieja se marca rancia.

### Fase 2 — Motor de ventas local (4-6 semanas)

Carrito persistido, venta, pagos divididos, vuelto, descuentos, turno completo con arqueo,
informe Z, ticket ESC/POS, anulación con autorización, numeración fiscal.

**Aceptación:** una jornada completa de ventas en una terminal, con el servidor apagado, y el
cierre de turno imprime un Z legible con la diferencia de arqueo.

### Fase 3 — Sincronización real (4-6 semanas)

Cupos, reabastecimiento, TTL, conciliación de folios, excepciones, conflictos por tipo de dato,
reporte de conciliación, actualización escalonada de contratos.

**Aceptación:** §15 y §17 completas con dos terminales y caos programado; cero duplicados y
cero ventas perdidas.

### Fase 4 — Hardware y escritorio (3-4 semanas)

Electron endurecido, impresora térmica real, cajón, báscula, lector, bundles de UI versionados
con firma y rollback, auto-update del shell.

**Aceptación:** instalador en PC limpia; rollback de UI probado; cambio de frontend sin
reinstalar Electron.

### Fase 5 — Resiliencia y piloto (3-4 semanas)

Seguridad, respaldos con simulacro de restauración, observabilidad, piloto en un negocio real
con acompañamiento.

### Fase 6 — Móvil limitado (3 semanas)

Ionic reutilizando `pos-core`; consultas, conteos y dashboard. Sin venta offline.

**Total a v1 operable: 5-7 meses. Piloto real: mes 6-7.** Esta arquitectura cuesta más y
entrega más; subestimarlo es lo que hace fracasar los proyectos offline-first.

---

## 8. Prerrequisitos en este equipo

| Herramienta | Estado |
|---|---|
| Node 24.15 · Angular CLI 22.2.6 · Git 2.54 | ✅ |
| .NET SDK 10.0.404 | ✅ |
| PostgreSQL 17.9 (servicio `postgresql-x64-17`) + pgAdmin 4 | ✅ |
| Docker Desktop (solo desarrollo) | ❌ — no bloquea: se usa PostgreSQL nativo |
| Android Studio (fase 6) | ❌ |

Notas del entorno:

- `psql.exe` está en `C:\Program Files\PostgreSQL\17\bin` y **no** está en el PATH.
- La autenticación es `scram-sha-256`; la aplicación usa el rol `pos_app`, nunca `postgres`.
- Bootstrap de la base: `infra/db/00-bootstrap.sql`.

```powershell
# Pendiente solo si se quiere aislar el entorno de desarrollo en contenedores.
winget install Docker.DockerDesktop
dotnet tool install --global dotnet-ef
```

---

## 9. Preguntas que bloquean el diseño

**Resueltas:** Venezuela · modo fiscal **sí** · sobreventa con PIN del encargado · precios
mostrados solo en USD/Bs · cobro multimétodo.

Pendientes:

1. **Subtipo fiscal** (bloquea la fase 2, no la 0): impresora homologada, facturación digital o
   imprenta autorizada. Si es homologada, la impresora manda sobre los totales (§2.4).
2. **¿Cuántas terminales y sucursales en el piloto?** Define si el servidor central es un equipo
   de escritorio o un servidor real.
3. **Hardware.** Ver `02-guia-decisiones.md`. No hace falta comprarlo hoy, solo saber qué se usará.
4. **`pos-app`**: ¿lo dejo intacto como referencia (recomendado) o lo archivo?

---

## 10. Estado de implementación — fase 0

**Hecho y verificado:**

| Pieza | Estado |
|---|---|
| SDK .NET 10.0.404 | ✅ instalado |
| Solución de 10 proyectos + 2 de pruebas | ✅ compila sin advertencias |
| `Money` / `Quantity` / `RoundingRule` | ✅ 18 pruebas unitarias |
| Almacén local SQLite (WAL, Outbox, idempotencia) | ✅ 5 pruebas de integración |
| `CentralDbContext` + migraciones aplicadas | ✅ PostgreSQL 17 y SQLite |
| `POST /api/sync/push` idempotente, huecos y colisiones | ✅ 14 pruebas contra PostgreSQL real |
| `GET /api/sync/pull` con `ChangeLog` y cursor | ✅ paginación y expiración |
| POS Agent: API localhost con token, venta + Outbox atómico | ✅ 6 pruebas |
| Sincronizador del agente: reintentos, backoff, tombstones | ✅ 6 pruebas |
| Catálogo: productos, variantes, categorías, SKU y código de barras | ✅ 6 pruebas |
| Impuestos por línea con precio incluido o excluido | ✅ 7 pruebas |
| Cliente Angular: grilla, búsqueda sin tildes, carrito con desglose | ✅ verificado en navegador |
| Medios de pago configurables y cobro con vuelto | ✅ 6 pruebas |
| Hoja de cobro con teclado y validación en vivo | ✅ verificado en navegador |
| Login por PIN, sesiones y roles | ✅ 13 pruebas |
| Bloqueo de caja y cierre de sesión en la interfaz | ✅ verificado en navegador |
| Turno de caja: apertura, retiros, entradas y arqueo | ✅ 10 pruebas |
| Catálogo editable: alta, edición, baja e importación CSV | ✅ 9 pruebas |
| Reportes del día y del turno | ✅ 5 pruebas |
| Ticket ESC/POS y vista de impresión | ✅ verificado por API |
| Panel de administración con menú por rol | ✅ compila y verificado por API |
| Ajustes del negocio: datos, IVA incluido y redondeo | ✅ 2 pruebas |
| Doble tasa BCV USD/EUR versionada con precio derivado | ✅ 8 pruebas + E2E |
| Tasa congelada en la línea de venta y en el ticket | ✅ 5 pruebas |
| Asistente de primer arranque: negocio, tasas y administrador | ✅ 3 pruebas + capturas |
| RIF con tipo J/G y guiones automáticos | ✅ 17 pruebas de cliente + E2E |
| Tasas automáticas desde el sitio del BCV | ✅ 21 pruebas + verificado contra el sitio real |
| Ventas en espera con nombre del cliente | ✅ 7 pruebas + E2E |
| Pantalla del cliente de solo lectura | ✅ E2E + capturas |
| Moneda por separado: catálogo en USD, carrito y pantalla configurables | ✅ 5 pruebas + E2E; el ticket siempre lleva ambos |
| IVA configurado una sola vez en Ajustes | ✅ 3 pruebas + E2E; el alta de producto no lo pregunta |
| Venta por peso: variante por kilo con teclado de peso | ✅ 4 pruebas + E2E |
| Cantidad y descuento por línea (o general) con recálculo | ✅ pruebas de integración + E2E |
| Devoluciones totales y parciales con nota propia | ✅ pruebas de integración + E2E |
| Historial de ventas con reimpresión del ticket | ✅ pruebas de integración + E2E |
| Cierre de turno imprimible con arqueo | ✅ pruebas unitarias + E2E |
| Apertura de cajón sin imprimir | ✅ prueba unitaria + E2E |
| Impresora ESC/POS por archivo, red o serie, con cajón | ✅ 10 pruebas + E2E; sin equipo físico probado |
| Báscula simulada y serie, con lectura en la venta | ✅ 16 pruebas + E2E; sin balanza física probada |
| Ajustes → Equipos: estado, prueba de impresión y lectura de peso | ✅ E2E |
| Gestión de usuarios con PIN local y guardas | ✅ 5 pruebas + E2E |
| Impuestos base de Venezuela en toda instalación | ✅ 3 pruebas |
| Inyector de fallos de red (caos) | ✅ 4 pruebas |
| Prueba de aceptación multi-caja con caos | ✅ 7 eventos, 0 duplicados |
| Prueba de aceptación offline de punta a punta | ✅ `tools/acceptance/e2e-offline.ps1` |

**Total: 339 pruebas de backend (115 unitarias + 135 de integración), 70 de cliente y 19 E2E.**

**Falta para cerrar la fase 0:**

1. Emisión de `ChangeLog` al modificar el catálogo central (hoy el catálogo se siembra local).
2. Arnés de caos con cortes programados, pérdida de respuestas y duplicación.
3. Reaprovisionamiento de terminal desde el panel (la colisión hoy exige intervención manual).
4. Segundo terminal en la prueba de aceptación.
5. Bloqueo por tasa vencida: hoy se muestra la última lectura, pero no se impide vender con una
   tasa de hace días.
6. Probar la impresora y la báscula con el equipo físico: el transporte y el parser están listos,
   pero solo se validaron contra archivo, red simulada y báscula simulada.

**Siguiente fase (comercial):**

- CRUD de categorías desde la interfaz (hoy nacen del CSV de importación).
- Ventas por peso con báscula o entrada manual de cantidad.
- Aviso bloqueante cuando la tasa vigente tenga más de 24 h.

**Hallazgos de la prueba de aceptación:**

- Reinstalar la base local reutilizando la identidad **perdía ventas en silencio**. Corregido:
  ahora es un 409 `secuencia_reutilizada` que exige reaprovisionar.
- El indicador de conexión mentía durante el timeout del socket. Corregido con sondeo y
  timeout de 5 s.

**Riesgo abierto:** la contraseña del superusuario local de PostgreSQL es débil. Antes de
cualquier despliegue fuera de este equipo debe cambiarse, y `pos_app` ya está limitado a lo
mínimo (sin `CREATEDB`, sin superusuario).
