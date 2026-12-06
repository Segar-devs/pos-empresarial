const { chromium } = require('playwright');

const AGENT = 'http://127.0.0.1:5199';
const HEADERS = { 'X-Agent-Token': 'dev-token', 'Content-Type': 'application/json' };

async function main() {
  const users = await (await fetch(`${AGENT}/local/auth/users`, { headers: HEADERS })).json();
  const ana = users.find((user) => user.name === 'Ana');

  const login = await (await fetch(`${AGENT}/local/auth/login`, {
    method: 'POST',
    headers: HEADERS,
    body: JSON.stringify({ userId: ana.id, pin: '1234' }),
  })).json();

  const auth = { ...HEADERS, 'X-Session-Token': login.token };

  await fetch(`${AGENT}/local/cash/open`, {
    method: 'POST',
    headers: auth,
    body: JSON.stringify({ openingFloatMinor: 10000 }),
  });

  await fetch(`${AGENT}/local/cart`, { method: 'DELETE', headers: auth });

  const browser = await chromium.launch({ channel: 'msedge' });
  const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });

  await page.goto('http://localhost:4200');
  await page.waitForTimeout(700);
  await page.screenshot({ path: 'capturas/lock.png' });

  await page.locator('button.user', { hasText: 'Ana' }).click();

  for (const digito of '1234') {
    await page.keyboard.press(digito);
  }

  await page.keyboard.press('Enter');
  await page.waitForTimeout(700);
  await page.screenshot({ path: 'capturas/venta.png' });

  await page.locator('button.card', { hasText: 'Café molido' }).click();
  await page.locator('button.card', { hasText: 'Pan campesino' }).click();
  await page.waitForTimeout(400);
  await page.screenshot({ path: 'capturas/carrito.png' });

  await page.getByRole('button', { name: 'Cobrar' }).click();
  await page.waitForTimeout(400);
  await page.screenshot({ path: 'capturas/cobro.png' });

  await browser.close();
  console.log('capturas listas');
}

main().catch((error) => {
  console.error(error);
  process.exit(1);
});
