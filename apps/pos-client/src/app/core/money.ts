const SYMBOLS: Record<string, string> = {
  VES: 'Bs',
  USD: '$',
  EUR: '€',
};

/**
 * Formatea un importe en unidades mínimas.
 *
 * Se usa `es-VE` porque el negocio opera en Venezuela: separador de miles con punto y
 * decimal con coma. `tabular-nums` en CSS mantiene los dígitos alineados.
 */
export function formatMinor(minor: number, currency: string): string {
  const value = (minor ?? 0) / 100;

  try {
    const number = new Intl.NumberFormat('es-VE', {
      minimumFractionDigits: 2,
      maximumFractionDigits: 2,
    }).format(value);

    return `${SYMBOLS[currency] ?? currency} ${number}`;
  } catch {
    return `${SYMBOLS[currency] ?? currency} ${value.toFixed(2)}`;
  }
}

/**
 * Convierte lo que teclea el cajero a unidades mínimas.
 *
 * El cajero escribe unidades completas (`250` = 250,00) y usa la coma para céntimos
 * (`250,5` = 250,50). Devolver `null` en vez de adivinar evita cobrar un importe equivocado.
 */
export function parseEntry(entry: string): number | null {
  const clean = entry.trim().replace(/\s/g, '');

  if (clean.length === 0 || !/^\d{0,9}(,\d{0,2})?$/.test(clean)) {
    return null;
  }

  const [units = '0', cents = ''] = clean.split(',');
  const minor = Number(units || '0') * 100 + Number((cents + '00').slice(0, 2));

  return Number.isSafeInteger(minor) ? minor : null;
}

/**
 * Convierte el peso tecleado en kilos a milésimas (gramos).
 *
 * El cajero escribe `7,5` para siete kilos y medio, y `0,250` para 250 gramos. Se permiten
 * hasta tres decimales porque es la precisión de una balanza de mostrador.
 */
export function parseWeight(entry: string): number | null {
  const clean = entry.trim().replace(/\s/g, '').replace('.', ',');

  if (clean.length === 0 || !/^\d{0,4}(,\d{0,3})?$/.test(clean)) {
    return null;
  }

  const [units = '0', decimals = ''] = clean.split(',');
  const grams = Number(units || '0') * 1000 + Number((decimals + '000').slice(0, 3));

  return grams > 0 && Number.isSafeInteger(grams) ? grams : null;
}

/**
 * Convierte una tasa BCV tecleada a número.
 *
 * Las tasas llevan hasta seis decimales (`36,5432`), más de los dos que acepta un importe. Se
 * admite punto o coma como separador decimal, porque el usuario copia el valor de la página del
 * BCV y no siempre usa la misma convención.
 */
export function parseRate(entry: string): number | null {
  const clean = entry.trim().replace(/\s/g, '').replace(',', '.');

  if (clean.length === 0 || !/^\d{1,7}(\.\d{1,6})?$/.test(clean)) {
    return null;
  }

  const rate = Number(clean);

  return Number.isFinite(rate) && rate > 0 ? rate : null;
}

/** Tasa con los decimales que importan: 36,5432 → "36,5432". */
export function formatRate(rate: number): string {
  return new Intl.NumberFormat('es-VE', {
    minimumFractionDigits: 2,
    maximumFractionDigits: 6,
  }).format(rate);
}
