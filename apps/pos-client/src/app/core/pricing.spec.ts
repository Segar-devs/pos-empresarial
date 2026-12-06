import { describe, expect, it } from 'vitest';
import { bolivarsToUsdMinor, convertToBolivars, roundTo } from './pricing';

describe('convertToBolivars', () => {
  it('convierte dólares a bolívares con la tasa vigente', () => {
    // 10,00 USD × 36,5432 = 365,432 Bs → 365,40 con redondeo de 0,10
    expect(convertToBolivars(1000, 36.5432, 10)).toBe(36540);
  });

  it('usa la tasa de euros cuando el producto está en euros', () => {
    // 2,50 EUR × 42,1234 = 105,3085 Bs → 105,30
    expect(convertToBolivars(250, 42.1234, 10)).toBe(10530);
  });

  it('redondea a bolívar entero cuando se configura así', () => {
    // 10,37 USD × 36,5432 = 378,95 Bs → 379,00
    expect(convertToBolivars(1037, 36.5432, 100)).toBe(37900);
  });

  it('sin tasa no inventa un precio', () => {
    expect(convertToBolivars(1000, 0, 10)).toBe(0);
  });

  it('sin precio de referencia devuelve cero', () => {
    expect(convertToBolivars(0, 36.5, 10)).toBe(0);
  });
});

describe('bolivarsToUsdMinor', () => {
  it('convierte un total en Bs a centavos de dólar', () => {
    // 12,00 Bs ÷ 36,50 = 0,3288 USD → 0,33
    expect(bolivarsToUsdMinor(1200, 36.5)).toBe(33);
  });

  it('redondea al centavo más cercano', () => {
    // 251,00 Bs ÷ 914,0218 = 0,2746 USD → 0,27
    expect(bolivarsToUsdMinor(25100, 914.0218)).toBe(27);
  });

  it('sin tasa no inventa un equivalente', () => {
    expect(bolivarsToUsdMinor(1200, 0)).toBe(0);
  });

  it('un total en cero no tiene equivalente', () => {
    expect(bolivarsToUsdMinor(0, 914)).toBe(0);
  });
});

describe('roundTo', () => {  it('deja igual el céntimo', () => {
    expect(roundTo(36543, 1)).toBe(36543);
  });

  it('redondea al décimo de bolívar', () => {
    expect(roundTo(36543, 10)).toBe(36540);
    expect(roundTo(36555, 10)).toBe(36560);
  });

  it('redondea al bolívar entero', () => {
    expect(roundTo(36543, 100)).toBe(36500);
    expect(roundTo(36555, 100)).toBe(36600);
  });
});
