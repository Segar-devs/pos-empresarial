/**
 * Precio en bolívares de un producto referenciado en divisa.
 *
 * Refleja la misma regla que aplica el agente (`PriceResolver`): se convierte a Bs con la tasa
 * vigente y se redondea el precio unitario al múltiplo configurado. Vive aquí para poder mostrar
 * una vista previa sin preguntar al servidor, y está probado contra los mismos casos.
 */
export function convertToBolivars(
  referenceMinor: number,
  rate: number,
  roundingMinor: number,
): number {
  if (!Number.isFinite(rate) || rate <= 0 || referenceMinor <= 0) {
    return 0;
  }

  const minor = Math.round((referenceMinor / 100) * rate * 100);

  return roundTo(minor, roundingMinor);
}

/** Redondea al múltiplo indicado (1 = 0,01 Bs; 10 = 0,10 Bs; 100 = 1,00 Bs). */
export function roundTo(minor: number, step: number): number {
  if (!Number.isFinite(step) || step <= 1) {
    return minor;
  }

  return Math.round(minor / step) * step;
}

/**
 * Equivalente en centavos de dólar de un importe en bolívares.
 *
 * Es la operación inversa de `convertToBolivars`: se usa solo para mostrar, nunca para cobrar.
 * Ambos importes están en unidades mínimas, así que dividir da directamente centavos.
 */
export function bolivarsToUsdMinor(totalMinor: number, rate: number): number {
  if (!Number.isFinite(rate) || rate <= 0 || !Number.isFinite(totalMinor) || totalMinor <= 0) {
    return 0;
  }

  return Math.round(totalMinor / rate);
}

export const RATE_SOURCE: Record<string, string> = {
  FromUsd: 'BcvUsd',
  FromEur: 'BcvEur',
};

export const PRICE_MODE_LABEL: Record<string, string> = {
  FixedVes: 'Precio fijo en Bs',
  FromUsd: 'Precio en dólares',
  FromEur: 'Precio en euros',
};

export const CURRENCY_SYMBOL: Record<string, string> = {
  BcvUsd: '$',
  BcvEur: '€',
};
