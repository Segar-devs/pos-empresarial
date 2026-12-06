import { expect, request, test, APIRequestContext, Page } from '@playwright/test';

const AGENT = 'http://127.0.0.1:5210';
const HEADERS = { 'X-Agent-Token': 'dev-token' };

async function apiAgent(): Promise<APIRequestContext> {
  return request.newContext({ baseURL: AGENT, extraHTTPHeaders: HEADERS });
}

async function sessionToken(ctx: APIRequestContext): Promise<string> {
  const users = await (await ctx.get('/local/auth/users')).json();
  const ana = users.find((user: { name: string }) => user.name === 'Ana');

  const login = await (await ctx.post('/local/auth/login', {
    data: { userId: ana.id, pin: '1234' },
  })).json();

  return login.token;
}

/** Sesión del dueño, para preparar datos que la interfaz luego muestra. */
async function ownerToken(ctx: APIRequestContext): Promise<string> {
  const users = await (await ctx.get('/local/auth/users')).json();
  const owner = users.find((user: { name: string }) => user.name === 'Dueño');

  const login = await (await ctx.post('/local/auth/login', {
    data: { userId: owner.id, pin: '1111' },
  })).json();

  return login.token;
}

/**
 * Deja la caja lista antes de cada prueba: turno abierto y carrito vacío.
 *
 * Se hace por API y no por la interfaz para que un fallo del formulario no contamine el resto:
 * lo que se prueba aquí es la venta, no la apertura de caja.
 */
test.beforeEach(async () => {
  const ctx = await apiAgent();
  const token = await sessionToken(ctx);

  await ctx.post('/local/cash/open', {
    headers: { 'X-Session-Token': token },
    data: { openingFloatMinor: 0 },
  });

  await ctx.delete('/local/cart', { headers: { 'X-Session-Token': token } });

  await ctx.dispose();
});

async function loginByPin(page: Page, nombre: string, pin: string): Promise<void> {
  await page.goto('/');
  await expect(page.getByRole('heading', { name: '¿Quién está en la caja?' })).toBeVisible();

  await page.locator('button.user', { hasText: nombre }).click();

  for (const digito of pin) {
    await page.keyboard.press(digito);
  }

  await page.keyboard.press('Enter');

  await expect(page.getByRole('button', { name: `${nombre} · Salir` })).toBeVisible();
}

async function agregar(page: Page, producto: string): Promise<void> {
  await page.locator('button.card', { hasText: producto }).click();
}

async function abrirCobro(page: Page): Promise<void> {
  await page.getByRole('button', { name: 'Cobrar' }).click();
  await expect(page.getByRole('dialog', { name: 'Cobrar' })).toBeVisible();
}

test('el bloqueo rechaza un PIN incorrecto y acepta el correcto', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByRole('heading', { name: '¿Quién está en la caja?' })).toBeVisible();

  await page.locator('button.user', { hasText: 'Ana' }).click();

  for (const digito of '9999') {
    await page.keyboard.press(digito);
  }

  await page.keyboard.press('Enter');

  await expect(page.getByText('PIN incorrecto.')).toBeVisible();

  await loginByPin(page, 'Ana', '1234');
  await expect(page.getByRole('heading', { name: 'Carrito' })).toBeVisible();
});

test('una venta en efectivo se cobra exacta y genera su ticket', async ({ page }) => {
  await loginByPin(page, 'Ana', '1234');

  await agregar(page, 'Agua mineral 600 ml');

  await expect(page.getByRole('button', { name: 'Quitar Agua mineral 600 ml' })).toBeVisible();
  await expect(page.locator('.row--total')).toContainText('Bs 12,00');

  await abrirCobro(page);

  // Enter sin importe = total exacto con el medio seleccionado (efectivo).
  await page.keyboard.press('Enter');

  await expect(page.getByText('0 ítems')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Ticket' })).toBeEnabled();

  await page.getByRole('button', { name: 'Ticket' }).click();

  const ticket = page.getByRole('dialog', { name: 'Ticket' });
  await expect(ticket).toBeVisible();
  await expect(ticket.getByText('Bodega La Esquina')).toBeVisible();
  await expect(ticket.getByText('TOTAL', { exact: true })).toBeVisible();
  await expect(ticket.getByText('Agua mineral 600 ml')).toBeVisible();
  await expect(ticket.getByText('Ref. USD')).toBeVisible();

  const ctx = await apiAgent();
  const token = await sessionToken(ctx);
  const sales = await (await ctx.get('/local/sales?limit=1', { headers: { 'X-Session-Token': token } })).json();

  expect(sales[0].totalMinor).toBe(1200);

  await ctx.dispose();
});

test('el pago dividido cobra con dos medios y el backend lo registra', async ({ page }) => {
  await loginByPin(page, 'Ana', '1234');

  await agregar(page, 'Café molido 250 g');
  await expect(page.locator('.row--total')).toContainText('Bs 78,50');

  await abrirCobro(page);

  // Primero 50,00 en efectivo; el resto con punto de venta.
  for (const digito of '50') {
    await page.keyboard.press(digito);
  }

  await page.getByRole('button', { name: 'Agregar pago' }).click();

  await expect(page.getByText('Falta')).toBeVisible();

  await page.getByRole('button', { name: 'Punto de venta' }).click();
  await page.keyboard.press('Enter');

  await expect(page.getByText('0 ítems')).toBeVisible();

  const ctx = await apiAgent();
  const token = await sessionToken(ctx);
  const sales = await (await ctx.get('/local/sales?limit=1', { headers: { 'X-Session-Token': token } })).json();
  const ticket = await (await ctx.get(`/local/sales/${sales[0].saleId}/ticket`, {
    headers: { 'X-Session-Token': token },
  })).json();

  expect(ticket.totalMinor).toBe(7850);
  expect(ticket.payments).toHaveLength(2);
  expect(ticket.payments.reduce((sum: number, p: { amountMinor: number }) => sum + p.amountMinor, 0)).toBe(7850);

  await ctx.dispose();
});

test('el menú de administración solo existe para el dueño', async ({ page }) => {
  await loginByPin(page, 'Dueño', '1111');

  await expect(page.getByRole('link', { name: 'Administración' })).toBeVisible();

  await page.getByRole('link', { name: 'Administración' }).click();
  await expect(page.getByRole('heading', { name: 'Productos' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Nuevo producto' })).toBeVisible();
});

test('el cajero no tiene acceso al panel de administración', async ({ page }) => {
  await loginByPin(page, 'Ana', '1234');

  await expect(page.getByRole('link', { name: 'Administración' })).toHaveCount(0);

  await page.goto('/admin');

  // El guard lo devuelve a la venta.
  await expect(page.getByRole('heading', { name: 'Carrito' })).toBeVisible();
});

test('actualizar la tasa del dólar recalcula el precio en góndola', async ({ page }) => {
  const ctx = await apiAgent();
  const owner = await ownerToken(ctx);

  const taxes = await (
    await ctx.get('/local/catalog/taxes', { headers: { 'X-Session-Token': owner } })
  ).json();
  const iva = taxes.find((x: { name: string }) => x.name.startsWith('IVA'));

  // Producto referenciado en dólares: 10,00 USD. Su precio en Bs lo pone la tasa.
  await ctx.post('/local/catalog/products', {
    headers: { 'X-Session-Token': owner },
    data: {
      name: 'Producto Dólar E2E',
      categoryId: null,
      taxRateId: iva.id,
      tracksStock: false,
      variants: [
        {
          id: null,
          name: null,
          sku: 'DOL-E2E',
          barcode: null,
          priceMinor: 0,
          currency: 'VES',
          priceMode: 'FromUsd',
          referenceMinor: 1000,
        },
      ],
    },
  });

  await loginByPin(page, 'Dueño', '1111');
  await page.getByRole('link', { name: 'Administración' }).click();
  await page.getByRole('link', { name: 'Ajustes' }).click();
  await page.getByRole('tab', { name: 'Monedas' }).click();

  const dolar = page.locator('.rate', { hasText: 'Dólar BCV' });
  await dolar.getByPlaceholder('Nueva tasa, ej. 36,5432').fill('40');
  await dolar.getByRole('button', { name: 'Actualizar' }).click();

  await expect(page.getByText('Tasa del dólar actualizada.')).toBeVisible();
  await expect(dolar).toContainText('Bs 40,00');

  // 10,00 USD × 40,00 = 400,00 Bs, sin editar el producto.
  await page.getByRole('link', { name: 'Productos' }).click();
  await page.getByPlaceholder('Buscar por nombre, SKU o código…').fill('DOL-E2E');
  await expect(page.locator('tr', { hasText: 'DOL-E2E' })).toContainText('Bs 400,00');

  const catalog = await (
    await ctx.get('/local/catalog?search=DOL-E2E', { headers: { 'X-Session-Token': owner } })
  ).json();

  expect(catalog[0].priceMinor).toBe(40000);

  await ctx.dispose();
});

test('el RIF acomoda los guiones y deja elegir empresa o gobierno', async ({ page }) => {
  await loginByPin(page, 'Dueño', '1111');
  await page.getByRole('link', { name: 'Administración' }).click();
  await page.getByRole('link', { name: 'Ajustes' }).click();

  const codigo = page.getByPlaceholder('12345678-9');

  // El RIF sembrado se separa solo en letra + código.
  await expect(codigo).toHaveValue('12345678-9');

  await codigo.fill('409876543');
  await expect(codigo).toHaveValue('40987654-3');

  await page.getByLabel('Tipo de RIF').selectOption('G');
  await page.getByRole('button', { name: 'Guardar datos' }).click();

  await expect(page.getByText('Datos del negocio guardados.')).toBeVisible();

  const ctx = await apiAgent();
  const owner = await ownerToken(ctx);
  const settings = await (
    await ctx.get('/local/settings', { headers: { 'X-Session-Token': owner } })
  ).json();

  expect(settings.taxId).toBe('G-40987654-3');

  await ctx.dispose();
});

test('una venta se aparta con el nombre del cliente y se retoma después', async ({ page }) => {
  await loginByPin(page, 'Ana', '1234');

  // Cliente A deja dos productos y va a buscar algo.
  await agregar(page, 'Agua mineral 600 ml');
  await agregar(page, 'Pan campesino');
  await expect(page.locator('.row--total')).toContainText('Bs 47,00');

  await page.getByRole('button', { name: 'En espera' }).click();

  const sheet = page.getByRole('dialog', { name: 'Ventas en espera' });
  await expect(sheet).toBeVisible();

  await sheet.getByPlaceholder('Nombre del cliente (opcional)').fill('Cliente A');
  await sheet.getByRole('button', { name: 'Guardar actual' }).click();

  // El mostrador queda libre y la venta aparece en la lista.
  await expect(page.getByText('Todavía no hay ítems.')).toBeVisible();
  await expect(page.getByRole('button', { name: 'En espera' })).toContainText('1');

  // Cliente B ya está siendo atendido: no se puede traer otra venta encima.
  await agregar(page, 'Café molido 250 g');
  await page.getByRole('button', { name: 'En espera' }).click();
  await sheet.getByRole('button', { name: 'Retomar' }).click();
  await expect(sheet.getByText('Ya hay una venta en curso')).toBeVisible();

  // Se cierra la de B y se retoma la de A, con su nombre.
  await sheet.getByRole('button', { name: 'Cerrar' }).click();
  await page.getByRole('button', { name: 'Vaciar' }).click();
  await expect(page.getByText('Todavía no hay ítems.')).toBeVisible();

  await page.getByRole('button', { name: 'En espera' }).click();
  await sheet.getByRole('button', { name: 'Retomar' }).click();

  await expect(page.locator('.customer')).toContainText('Cliente A');
  await expect(page.locator('.row--total')).toContainText('Bs 47,00');
  await expect(page.getByRole('button', { name: 'Quitar Pan campesino' })).toBeVisible();

  // Si el cliente no compra, la venta se descarta.
  await page.getByRole('button', { name: 'En espera' }).click();
  await sheet.getByRole('button', { name: 'Guardar actual' }).click();
  await page.getByRole('button', { name: 'En espera' }).click();
  await sheet.getByRole('button', { name: 'Descartar' }).click();
  await sheet.getByRole('button', { name: 'Confirmar' }).click();

  await expect(sheet.getByText('No hay ventas en espera.')).toBeVisible();
  await expect(page.getByRole('button', { name: 'En espera' })).not.toContainText('1');
});

test('la pantalla del cliente muestra el carrito y el cobro sin iniciar sesión', async ({ page }) => {
  const ctx = await apiAgent();
  const token = await sessionToken(ctx);

  const catalog = await (
    await ctx.get('/local/catalog?search=AGU-600', { headers: { 'X-Session-Token': token } })
  ).json();

  await ctx.post('/local/cart/lines', {
    headers: { 'X-Session-Token': token },
    data: { variantId: catalog[0].variantId, quantityMilli: 1000 },
  });

  await page.goto('/pantalla');

  // Sin login: la pantalla del cliente no necesita una persona autenticada.
  await expect(page.getByText('Agua mineral 600 ml')).toBeVisible();
  await expect(page.locator('.total')).toContainText('Bs 12,00');

  // El negocio muestra bolívares y la referencia en dólares, calculada con la tasa vigente.
  const owner = await ownerToken(ctx);
  const settings = await (
    await ctx.get('/local/settings', { headers: { 'X-Session-Token': owner } })
  ).json();
  const usdRate = settings.rates.find((x: { source: string }) => x.source === 'BcvUsd').rate;
  const expected = new Intl.NumberFormat('es-VE', {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  }).format(Math.round(1200 / usdRate) / 100);

  await expect(page.locator('.ref')).toContainText(`Ref. $ ${expected}`);

  const methods = await (
    await ctx.get('/local/payments', { headers: { 'X-Session-Token': token } })
  ).json();
  const efectivo = methods.find((x: { code: string }) => x.code === 'cash_ves');

  await ctx.post('/local/cart/checkout', {
    headers: { 'X-Session-Token': token },
    data: { payments: [{ methodId: efectivo.id, amountMinor: 2000 }] },
  });

  await ctx.dispose();

  // Tras cobrar, el cliente alcanza a ver que quedó pagado y su vuelto.
  await expect(page.getByText('PAGADO')).toBeVisible();
  await expect(page.getByText('Su vuelto')).toBeVisible();
  await expect(page.locator('.row--change')).toContainText('Bs 8,00');
});

test('la moneda del carrito y la de la pantalla se eligen por separado', async ({ page }) => {
  await loginByPin(page, 'Dueño', '1111');
  await agregar(page, 'Agua mineral 600 ml');

  // Por defecto (ambos): los productos en dólares y el total en Bs con su referencia.
  await expect(page.locator('.card__price').first()).toContainText('$');
  await expect(page.locator('.ref-line')).toContainText('≈ $');

  const irAVenta = async () => page.getByRole('link', { name: '← Venta' }).click();
  const irAAjustes = async () => {
    await page.getByRole('link', { name: 'Administración' }).click();
    await page.getByRole('link', { name: 'Ajustes' }).click();
    await page.getByRole('tab', { name: 'Monedas' }).click();
  };
  const guardar = async () => {
    await page.getByRole('button', { name: 'Guardar datos' }).click();
    await expect(page.getByText('Datos del negocio guardados.')).toBeVisible();
  };

  // Pantalla del cliente solo en bolívares; el carrito no cambia.
  await irAAjustes();
  await page.getByLabel('Moneda en la pantalla del cliente').selectOption('Ves');
  await guardar();
  await irAVenta();

  await expect(page.locator('.ref-line')).toContainText('≈ $');

  const display = await page.context().newPage();
  await display.goto('/pantalla');
  await expect(display.locator('.total')).toContainText('Bs 12,00');
  await expect(display.locator('.ref')).toHaveCount(0);
  await display.close();

  // Carrito solo bolívares: productos y total en Bs, sin referencia.
  await irAAjustes();
  await page.getByLabel('Moneda en el carrito').selectOption('Ves');
  await guardar();
  await irAVenta();

  await expect(page.locator('.card__price').first()).toContainText('Bs');
  await expect(page.locator('.ref-line')).toHaveCount(0);
  await expect(page.locator('.total-value')).toContainText('Bs 12,00');

  // Carrito solo dólares: productos y total en dólares.
  await irAAjustes();
  await page.getByLabel('Moneda en el carrito').selectOption('Usd');
  await guardar();
  await irAVenta();

  await expect(page.locator('.card__price').first()).toContainText('$');
  await expect(page.locator('.total-value')).toContainText('$');
  await expect(page.locator('.ref-line')).toHaveCount(0);

  // Se deja como estaba para no alterar las demás pruebas.
  await irAAjustes();
  await page.getByLabel('Moneda en el carrito').selectOption('Both');
  await page.getByLabel('Moneda en la pantalla del cliente').selectOption('Both');
  await guardar();

  const ctx = await apiAgent();
  const owner = await ownerToken(ctx);
  const settings = await (
    await ctx.get('/local/settings', { headers: { 'X-Session-Token': owner } })
  ).json();

  expect(settings.cartCurrency).toBe('Both');
  expect(settings.displayCurrency).toBe('Both');

  await ctx.dispose();
});

test('un producto nuevo toma el IVA configurado en Ajustes', async ({ page }) => {
  await loginByPin(page, 'Dueño', '1111');
  await page.getByRole('link', { name: 'Administración' }).click();

  await page.getByRole('button', { name: 'Nuevo producto' }).click();

  const dialog = page.getByRole('dialog');

  // El formulario ya no pregunta impuesto ni categoría.
  await expect(dialog.getByText('Impuesto', { exact: true })).toHaveCount(0);
  await expect(dialog.getByText('Categoría', { exact: true })).toHaveCount(0);

  await dialog.locator('.fields input').first().fill('Producto nuevo E2E');
  await dialog.locator('.variant-row input').nth(1).fill('NUEVO-E2E');
  await dialog.locator('.variant-row .price').fill('100');
  await dialog.getByRole('button', { name: 'Crear producto' }).click();

  await expect(page.locator('tr', { hasText: 'NUEVO-E2E' })).toBeVisible();

  const ctx = await apiAgent();
  const owner = await ownerToken(ctx);
  const rows = await (
    await ctx.get('/local/catalog/products?includeInactive=true', {
      headers: { 'X-Session-Token': owner },
    })
  ).json();

  const row = rows.find((x: { sku: string }) => x.sku === 'NUEVO-E2E');

  expect(row.taxName).toMatch(/IVA/);

  await ctx.dispose();
});

test('un producto se guarda sin SKU', async ({ page }) => {
  await loginByPin(page, 'Dueño', '1111');
  await page.getByRole('link', { name: 'Administración' }).click();
  await page.getByRole('button', { name: 'Nuevo producto' }).click();

  const dialog = page.getByRole('dialog');

  await dialog.locator('.fields input').first().fill('Producto sin SKU E2E');
  await dialog.locator('.variant-row .price').fill('50');

  // El SKU se deja vacío a propósito.
  await expect(dialog.getByPlaceholder('SKU (opcional)')).toHaveValue('');

  // Se agrega una segunda presentación y se deja vacía: no debe impedir guardar.
  await dialog.getByRole('button', { name: /Otra presentación/ }).click();
  await expect(dialog.locator('.variant-row')).toHaveCount(2);

  await dialog.getByRole('button', { name: 'Crear producto' }).click();

  await expect(page.locator('tr', { hasText: 'Producto sin SKU E2E' })).toBeVisible();

  const ctx = await apiAgent();
  const owner = await ownerToken(ctx);
  const rows = await (
    await ctx.get('/local/catalog/products?includeInactive=true', {
      headers: { 'X-Session-Token': owner },
    })
  ).json();

  const productRows = rows.filter((x: { name: string }) => x.name === 'Producto sin SKU E2E');

  expect(productRows).toHaveLength(1);
  expect(productRows[0].sku).toBeNull();

  await ctx.dispose();
});

test('un producto por kilo se cobra por el peso real', async ({ page }) => {
  const ctx = await apiAgent();
  const owner = await ownerToken(ctx);

  const taxes = await (
    await ctx.get('/local/catalog/taxes', { headers: { 'X-Session-Token': owner } })
  ).json();
  const iva = taxes.find((x: { name: string }) => x.name.startsWith('IVA'));

  // Pollo a Bs 10,00 el kilo.
  await ctx.post('/local/catalog/products', {
    headers: { 'X-Session-Token': owner },
    data: {
      name: 'Pollo por kilo E2E',
      categoryId: null,
      taxRateId: iva.id,
      tracksStock: false,
      variants: [
        {
          id: null,
          name: null,
          sku: 'POLLO-KG-E2E',
          barcode: null,
          priceMinor: 1000,
          currency: 'VES',
          priceMode: 'FixedVes',
          referenceMinor: 0,
          saleUnit: 'Kilogram',
        },
      ],
    },
  });

  await loginByPin(page, 'Ana', '1234');
  await page.locator('button.card', { hasText: 'Pollo por kilo E2E' }).click();

  const scale = page.getByRole('dialog', { name: 'Pesar producto' });
  await expect(scale).toBeVisible();

  for (const key of '7,5') {
    await page.keyboard.press(key);
  }

  await expect(scale.locator('.entry__value')).toContainText('7,5 kg');
  await expect(scale.locator('.weight-total')).toContainText('Bs 75,00');

  await page.keyboard.press('Enter');

  await expect(page.locator('.row--total')).toContainText('Bs 75,00');
  await expect(page.locator('.unit')).toContainText('7,5 kg');

  await abrirCobro(page);
  await page.keyboard.press('Enter');
  await expect(page.getByText('0 ítems')).toBeVisible();

  await page.getByRole('button', { name: 'Ticket' }).click();

  const ticket = page.getByRole('dialog', { name: 'Ticket' });

  await expect(ticket.getByText('7,5 kg')).toBeVisible();
  await expect(ticket.locator('.row.total')).toContainText('Bs 75,00');

  await ctx.dispose();
});

test('la báscula simulada y la impresora a archivo funcionan sin hardware', async ({ page }) => {
  const ctx = await apiAgent();
  const owner = await ownerToken(ctx);
  const token = await sessionToken(ctx);

  const taxes = await (
    await ctx.get('/local/catalog/taxes', { headers: { 'X-Session-Token': owner } })
  ).json();
  const iva = taxes.find((x: { name: string }) => x.name.startsWith('IVA'));

  await ctx.post('/local/catalog/products', {
    headers: { 'X-Session-Token': owner },
    data: {
      name: 'Producto báscula E2E',
      categoryId: null,
      taxRateId: iva.id,
      tracksStock: false,
      variants: [
        {
          id: null,
          name: null,
          sku: 'BASCULA-E2E',
          barcode: null,
          priceMinor: 1000,
          currency: 'VES',
          priceMode: 'FixedVes',
          referenceMinor: 0,
          saleUnit: 'Kilogram',
        },
      ],
    },
  });

  // La báscula simulada devuelve 6 kg.
  await ctx.post('/local/scale/simulate', {
    headers: { 'X-Session-Token': owner },
    data: { grams: 6000 },
  });

  await loginByPin(page, 'Ana', '1234');
  await page.locator('button.card', { hasText: 'Producto báscula E2E' }).click();

  await page.getByRole('button', { name: 'Leer báscula' }).click();

  const scale = page.getByRole('dialog', { name: 'Pesar producto' });

  await expect(scale.locator('.entry__value')).toContainText('6 kg');

  await page.keyboard.press('Enter');
  await expect(page.locator('.row--total')).toContainText('Bs 60,00');

  await abrirCobro(page);
  await page.keyboard.press('Enter');
  await expect(page.getByText('0 ítems')).toBeVisible();

  const sales = await (
    await ctx.get('/local/sales?limit=1', { headers: { 'X-Session-Token': token } })
  ).json();

  const printed = await ctx.post(`/local/print/ticket/${sales[0].saleId}`, {
    headers: { 'X-Session-Token': token },
    data: {},
  });

  expect(printed.ok()).toBe(true);

  const body = await printed.json();

  expect(body.sent).toBe(true);
  expect(body.bytes).toBeGreaterThan(100);

  const status = await (
    await ctx.get('/local/print', { headers: { 'X-Session-Token': token } })
  ).json();

  expect(status.enabled).toBe(true);
  expect(status.lastSentAt).not.toBeNull();

  await ctx.dispose();
});

test('Ajustes muestra los equipos y permite probar impresora y báscula sin hardware', async ({ page }) => {
  await loginByPin(page, 'Dueño', '1111');
  await page.getByRole('link', { name: 'Administración' }).click();
  await page.getByRole('link', { name: 'Ajustes' }).click();
  await page.getByRole('tab', { name: 'Equipos' }).click();

  await expect(page.locator('.badge', { hasText: 'Configurada' })).toBeVisible();
  await expect(page.getByText('Báscula simulada')).toBeVisible();

  // Se fijan 2,5 kg en la báscula simulada y se leen.
  await page.getByLabel('Peso simulado (gramos)').fill('2500');
  await page.getByRole('button', { name: 'Fijar peso' }).click();
  await page.getByRole('button', { name: 'Leer peso' }).click();

  await expect(page.locator('.read')).toContainText('2500 g');

  await page.getByRole('button', { name: 'Imprimir prueba' }).click();

  await expect(page.getByText('Ticket de prueba enviado')).toBeVisible();
  await expect(page.getByText('Todavía no ha impreso')).toHaveCount(0);
});

test('la cantidad se ajusta con +/− y el descuento se ve en el ticket', async ({ page }) => {
  await loginByPin(page, 'Ana', '1234');

  await page.getByRole('button', { name: 'Importe libre' }).click();
  for (const key of '10') await page.keyboard.press(key);
  await page.keyboard.press('Enter');

  await page.getByRole('button', { name: /Agregar una unidad/ }).click();
  await expect(page.locator('.row--total')).toContainText('Bs 20,00');

  await page.getByRole('button', { name: 'Descuento', exact: true }).click();

  const discount = page.getByRole('dialog', { name: 'Descuento' });
  await expect(discount).toBeVisible();
  await discount.getByPlaceholder('0').fill('10');
  await discount.getByRole('button', { name: 'Aplicar descuento' }).click();

  await expect(page.locator('.tag-disc')).toContainText('10');
  await expect(page.locator('.row--total')).toContainText('Bs 18,00');
  await expect(page.getByText('Incluye descuento')).toBeVisible();

  await abrirCobro(page);
  await page.keyboard.press('Enter');

  await expect(page.getByText('0 ítems')).toBeVisible();
  await page.getByRole('button', { name: 'Ticket' }).click();

  const ticket = page.getByRole('dialog', { name: 'Ticket' });
  await expect(ticket.getByText(/10%/)).toBeVisible();
  await expect(ticket.getByText('Bs 18,00').first()).toBeVisible();
});

test('una venta se devuelve en parte desde el historial y queda su nota', async ({ page }) => {
  const ctx = await apiAgent();
  const token = await sessionToken(ctx);
  const headers = { 'X-Session-Token': token };

  const methods = await (await ctx.get('/local/payments', { headers })).json();
  const cash = methods.find((x: { affectsDrawer: boolean }) => x.affectsDrawer);

  await ctx.post('/local/cart/lines', {
    headers,
    data: { amountMinor: 10000, currency: 'VES', description: 'Devolución E2E' },
  });

  const cart = await (await ctx.get('/local/cart', { headers })).json();
  await ctx.patch(`/local/cart/lines/${cart.lines[0].lineId}`, {
    headers,
    data: { quantityMilli: 2000 },
  });

  const sale = await (
    await ctx.post('/local/cart/checkout', {
      headers,
      data: { payments: [{ methodId: cash.id, amountMinor: 20000, reference: null }] },
    })
  ).json();

  await loginByPin(page, 'Dueño', '1111');
  await page.getByRole('link', { name: 'Administración' }).click();
  await page.getByRole('link', { name: 'Ventas' }).click();

  await page.locator('tbody tr').first().click();
  await expect(page.getByText('Devolución E2E').first()).toBeVisible();
  await page.getByRole('button', { name: 'Devolver', exact: true }).click();

  const modal = page.getByRole('dialog', { name: 'Devolución' });
  await expect(modal).toBeVisible();

  await modal.getByRole('checkbox').first().check();
  await modal.getByLabel('Cantidad a devolver de Devolución E2E').fill('1');

  await expect(modal.locator('.return-total')).toContainText('Bs 100,00');

  await modal.getByPlaceholder('Producto dañado, cambio de talla…').fill('Cambio');
  await modal.getByRole('button', { name: 'Registrar devolución' }).click();

  const note = page.getByRole('dialog', { name: 'Ticket' });
  await expect(note.getByText(/^DEVOLUCIÓN$/)).toBeVisible();
  await expect(note.getByText('Bs 100,00').first()).toBeVisible();

  await note.locator('.foot').getByRole('button', { name: 'Cerrar' }).click();

  await expect(page.getByText('Devolución', { exact: true }).first()).toBeVisible();
  await expect(page.getByText('Motivo: Cambio')).toBeVisible();

  await ctx.dispose();
});

test('el turno se cierra, imprime el arqueo y abre el cajón', async ({ page }) => {
  await loginByPin(page, 'Ana', '1234');
  await page.getByRole('button', { name: 'Turno abierto' }).click();

  const sheet = page.getByRole('dialog', { name: 'Turno de caja' });
  await expect(sheet).toBeVisible();

  await sheet.getByRole('button', { name: 'Cajón' }).click();
  await expect(sheet.getByText('Cajón abierto.')).toBeVisible();

  await sheet.getByRole('button', { name: 'Cerrar turno' }).click();
  await sheet.getByRole('button', { name: 'Confirmar cierre' }).click();

  await expect(sheet.getByText('Turno cerrado')).toBeVisible();
  await sheet.getByRole('button', { name: 'Imprimir cierre' }).click();

  await expect(sheet.getByText(/Cierre enviado/)).toBeVisible();
});

test('el administrador crea un usuario y ese usuario entra con su PIN', async ({ page }) => {
  await loginByPin(page, 'Dueño', '1111');
  await page.getByRole('link', { name: 'Administración' }).click();
  await page.getByRole('link', { name: 'Usuarios' }).click();

  await page.getByRole('button', { name: 'Nuevo usuario' }).click();

  const dialog = page.getByRole('dialog');
  await dialog.getByPlaceholder('Luis Pérez').fill('Pedro E2E');
  await dialog.locator('select').selectOption('Cashier');

  const pins = dialog.getByPlaceholder('4 a 8 dígitos');
  await pins.nth(0).fill('4321');
  await pins.nth(1).fill('4321');

  await dialog.getByRole('button', { name: 'Crear usuario' }).click();

  await expect(page.getByText('Usuario creado.')).toBeVisible();
  await expect(page.locator('tr', { hasText: 'Pedro E2E' })).toContainText('Cajero');

  // El PIN funciona de inmediato: se verifica en este equipo, no en el servidor.
  await page.getByRole('button', { name: 'Salir', exact: true }).click();
  await loginByPin(page, 'Pedro E2E', '4321');

  await expect(page.getByRole('heading', { name: 'Carrito' })).toBeVisible();
});
