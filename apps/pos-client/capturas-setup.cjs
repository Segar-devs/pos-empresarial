const { chromium } = require('playwright');

/**
 * Recorre el asistente de primer arranque contra una base vacía y deja capturas.
 * Requiere el agente en 5199 apuntando a una base sin configurar y `ng serve` en 4200.
 */
async function main() {
  const browser = await chromium.launch({ channel: 'msedge' });
  const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });

  await page.goto('http://localhost:4200');
  await page.waitForTimeout(900);
  await page.screenshot({ path: 'capturas/setup-1-negocio.png' });

  await page.getByPlaceholder('Bodega La Esquina').fill('Panadería El Trigal');
  await page.getByLabel('Tipo de RIF').selectOption('G');
  await page.getByPlaceholder('12345678-9').fill('409876543');
  await page.getByPlaceholder('0414-0000000').fill('0414-1234567');
  await page.getByPlaceholder('Av. Principal, local 4').fill('Calle 5, local 2, Barquisimeto');
  await page.getByRole('button', { name: 'Continuar' }).click();

  await page.waitForTimeout(300);
  await page.getByPlaceholder('36,5432').fill('36,5432');
  await page.getByPlaceholder('39,8123').fill('42,1234');
  await page.waitForTimeout(300);
  await page.screenshot({ path: 'capturas/setup-2-tasas.png' });

  await page.getByRole('button', { name: 'Continuar' }).click();
  await page.waitForTimeout(300);
  await page.getByPlaceholder('María González').fill('María González');
  const pins = page.getByPlaceholder('4 a 8 dígitos');
  await pins.nth(0).fill('2468');
  await pins.nth(1).fill('2468');
  await page.screenshot({ path: 'capturas/setup-3-admin.png' });

  await page.getByRole('button', { name: 'Crear negocio y entrar' }).click();
  await page.waitForTimeout(1500);
  await page.screenshot({ path: 'capturas/setup-4-venta.png' });

  const carrito = await page.getByRole('heading', { name: 'Carrito' }).isVisible();

  await browser.close();
  console.log(JSON.stringify({ entroALaVenta: carrito }));
}

main().catch((error) => {
  console.error(error);
  process.exit(1);
});
