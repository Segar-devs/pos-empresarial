import { defineConfig } from '@playwright/test';
import { resolve } from 'node:path';

const printsDir = resolve(process.cwd(), '..', '..', '.local', 'e2e-prints');

/**
 * E2E contra el stack real: agente .NET + SQLite + Angular.
 *
 * Usa puertos y base de datos propios (5210 / 4210 / e2e-agent.db) para no tocar el entorno de
 * desarrollo. El servidor central no se levanta: el agente acumula pendientes y la venta
 * funciona igual, que es lo que interesa probar en la interfaz.
 *
 * La base se borra en el mismo comando que arranca el agente: Playwright levanta los servidores
 * antes del `globalSetup`, así que allí el archivo ya estaría abierto y bloqueado.
 */
export default defineConfig({
  testDir: './e2e',
  timeout: 60_000,
  expect: { timeout: 8_000 },
  fullyParallel: false,
  workers: 1,
  retries: 0,
  reporter: [['list']],
  use: {
    baseURL: 'http://localhost:4210',
    channel: 'msedge',
    headless: true,
    viewport: { width: 1440, height: 900 },
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  webServer: [
    {
      command:
        "powershell -NoProfile -Command \"Remove-Item '..\\..\\backend\\Pos.LocalAgent\\e2e-agent.db*', 'e2e-agent.db*' -Force -ErrorAction SilentlyContinue; dotnet run --project ../../backend/Pos.LocalAgent --no-launch-profile\"",
      url: 'http://127.0.0.1:5210/local/health',
      timeout: 180_000,
      reuseExistingServer: false,
      env: {
        Agent__TerminalId: 'T-E2E-UI',
        Agent__Name: 'Caja E2E',
        Agent__Token: 'dev-token',
        Agent__SeedDemoData: 'true',
        Agent__Bcv__Enabled: 'false',
        Agent__Printer__Kind: 'File',
        Agent__Printer__Address: printsDir,
        Agent__Scale__Kind: 'Simulated',
        Agent__DatabasePath: 'e2e-agent.db',
        Agent__CentralUrl: 'http://127.0.0.1:5999/',
        Agent__ListenUrl: 'http://127.0.0.1:5210',
        Agent__SyncIntervalSeconds: '30',
      },
    },
    {
      command: 'npx ng serve --port 4210 --proxy-config proxy.e2e.json',
      url: 'http://localhost:4210',
      timeout: 180_000,
      reuseExistingServer: false,
    },
  ],
});
