# POS Empresarial

**[English](README.md)** · [Español](README.es.md)

**Local-first point of sale for retail stores.** Every till sells without a network and
syncs when the connection returns; the central server consolidates, reconciles and audits.

Angular 22 · .NET 10 · PostgreSQL 17 · SQLite (outbox) · Playwright

![Sale](docs/screenshots/01-venta.png)

---

## What it solves

A counter POS cannot depend on the internet. If the network drops mid-sale, the till has
to keep charging and reconcile later. That is the problem this system attacks.

| Real problem | How it solves it |
|---|---|
| "The internet dropped and I can't charge" | The till writes to local SQLite; a sale never waits for the server |
| "The server learned about the sale three days later" | Outbox with idempotent events and retries |
| "Two tills sell the same item and stock breaks" | Per-terminal folios and events; the server reconciles and flags conflicts |
| "I don't know what happened to this sale" | Full traceability: local event, send, receive and audit |
| "I charge in bolívares but buy in dollars" | Dual currency with BCV rates, taxes and totals per currency |
| "The cashier must not touch administration" | Roles and permissions: owner, admin, cashier |

---

## Screenshots

| Sale | Payment | Catalog |
|---|---|---|
| ![Sale](docs/screenshots/01-venta.png) | ![Payment](docs/screenshots/02-cobro.png) | ![Products](docs/screenshots/03-productos.png) |

| Discount | Return | Ticket |
|---|---|---|
| ![Discount](docs/screenshots/04-descuento.png) | ![Return](docs/screenshots/05-devolucion.png) | ![Ticket](docs/screenshots/06-ticket.png) |

| Sales | Devices | Users & roles |
|---|---|---|
| ![Sales](docs/screenshots/07-ventas.png) | ![Devices](docs/screenshots/08-equipos.png) | ![Users](docs/screenshots/09-usuarios.png) |

| Settings | Customer display | Lock screen |
|---|---|---|
| ![Settings](docs/screenshots/10-ajustes.png) | ![Customer display](docs/screenshots/11-pantalla-cliente.png) | ![Lock](docs/screenshots/12-lock.png) |

---

## Stack

| Part | Technology |
|---|---|
| Cashier client | Angular 22 + TypeScript (desktop SPA) |
| Central server | ASP.NET Core (.NET 10) with Domain / Application / Contracts layers |
| Central persistence | PostgreSQL 17 with EF Core, Inbox and ChangeLog |
| Local persistence | SQLite with a per-terminal outbox |
| Sync | Custom protocol with idempotent events per terminal |
| Hardware | ESC/POS (printer and drawer), scale, customer display |
| Tests | xUnit + integration tests against real PostgreSQL · Vitest · Playwright (E2E) |

---

## Architecture

```
Till (per terminal)                     Central server
┌──────────────────────────┐            ┌───────────────────────────┐
│ Angular 22 (counter)     │            │ ASP.NET Core (.NET 10)    │
│        ↓                 │            │        ↑                  │
│ Local agent (.NET)       │  events    │ Pos.Api                   │
│  SQLite + Outbox  ───────┼───────────→│  Inbox + ChangeLog        │
│  ESC/POS, scale          │  idempot.  │  PostgreSQL 17            │
└──────────────────────────┘            └───────────────────────────┘
```

Every sale is written locally first and queued in the outbox. The agent sends it when
there is a network. The server receives idempotent events: a repeated send does not
duplicate the sale. Stock is reconciled per terminal and conflicts are recorded for review.

```
backend/
  Pos.Domain/                  money, quantities and rules (no dependencies)
  Pos.Application/             use cases
  Pos.Contracts/               DTOs and sync envelopes
  Pos.Infrastructure.Sqlite/   local agent store (Outbox)
  Pos.Infrastructure.Postgres/ central server (Inbox, ChangeLog)
  Pos.Sync/                    quotas, folios and agent scheduler
  Pos.Hardware/                ESC/POS, drawer, scale, fiscal
  Pos.LocalAgent/              per-till local service
  Pos.Api/                     central server
  Pos.Worker/                  background jobs
apps/pos-client/               Angular cashier client
tests/                         Pos.UnitTests · Pos.IntegrationTests
infra/db/                      SQL bootstrap
docs/                          master plan, offline design, decisions, inventory
```

---

## Status

| Layer | Tests | Status |
|---|---|---|
| Backend (.NET) | **250** unit and integration tests against real PostgreSQL | ✅ |
| Client (pure logic) | **70** | ✅ |
| E2E (Playwright against the stack) | **19** | ✅ |

Includes **offline** acceptance tests (sell without network and sync on return) and
**multi-till chaos** tests (two terminals, disconnections and reconnection).

In active development: per-till local agent and background catalog sync.

---

## Requirements

| Tool | Version |
|---|---|
| .NET SDK | 10.0.404 |
| PostgreSQL | 17 |
| Node.js | 24 + Angular CLI 22 |

---

## Run it

```bash
# database (once, as superuser)
psql -f infra/db/00-bootstrap.sql

# API
dotnet run --project backend/Pos.Api

# client
cd apps/pos-client && npm install && npm start
```

---

## License

Proprietary. Copyright © 2026 Segar Devs. All rights reserved.
Reading and evaluation allowed; use, copying, modification or distribution without
written permission is not. See [LICENSE](LICENSE).
