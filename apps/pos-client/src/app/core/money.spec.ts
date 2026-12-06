import { describe, expect, it } from 'vitest';
import { formatMinor, parseEntry, parseRate, parseWeight } from './money';

describe('formatMinor', () => {
  it('formatea bolívares con dos decimales y separador de miles', () => {
    expect(formatMinor(125050, 'VES')).toBe('Bs 1.250,50');
  });

  it('formatea dólares con su símbolo', () => {
    expect(formatMinor(4000, 'USD')).toBe('$ 40,00');
  });

  it('formatea cero', () => {
    expect(formatMinor(0, 'VES')).toBe('Bs 0,00');
  });

  it('usa la moneda como texto si no la conoce', () => {
    expect(formatMinor(100, 'XYZ')).toBe('XYZ 1,00');
  });

  it('no pierde el céntimo en importes con miles', () => {
    expect(formatMinor(1234567, 'VES')).toBe('Bs 12.345,67');
  });
});

describe('parseEntry', () => {
  it('interpreta unidades completas', () => {
    expect(parseEntry('250')).toBe(25000);
  });

  it('interpreta la coma como decimal', () => {
    expect(parseEntry('250,50')).toBe(25050);
    expect(parseEntry('250,5')).toBe(25050);
  });

  it('acepta el cero a la izquierda', () => {
    expect(parseEntry('00050')).toBe(5000);
    expect(parseEntry('0,01')).toBe(1);
  });

  it('rechaza más de dos decimales', () => {
    expect(parseEntry('1,234')).toBeNull();
  });

  it('rechaza texto no numérico', () => {
    expect(parseEntry('abc')).toBeNull();
    expect(parseEntry('12a')).toBeNull();
    expect(parseEntry('1.5')).toBeNull();
  });

  it('rechaza vacío', () => {
    expect(parseEntry('')).toBeNull();
    expect(parseEntry('   ')).toBeNull();
  });

  it('acepta coma sin decimales como cero céntimos', () => {
    expect(parseEntry('0,')).toBe(0);
  });

  it('no se desborda con importes grandes', () => {
    expect(parseEntry('999999999')).toBe(99999999900);
  });
});

describe('parseWeight', () => {
  it('interpreta kilos con decimales', () => {
    expect(parseWeight('7,5')).toBe(7500);
  });

  it('interpreta gramos', () => {
    expect(parseWeight('0,250')).toBe(250);
  });

  it('interpreta kilos enteros', () => {
    expect(parseWeight('12')).toBe(12000);
  });

  it('acepta el punto al pegar un valor', () => {
    expect(parseWeight('7.5')).toBe(7500);
  });

  it('rechaza más de tres decimales', () => {
    expect(parseWeight('1,2345')).toBeNull();
  });

  it('rechaza cero y vacío', () => {
    expect(parseWeight('0')).toBeNull();
    expect(parseWeight('')).toBeNull();
  });

  it('rechaza texto', () => {
    expect(parseWeight('abc')).toBeNull();
    expect(parseWeight('7,5 kg')).toBeNull();
  });
});

describe('parseRate', () => {  it('acepta los decimales del BCV', () => {
    expect(parseRate('36,5432')).toBe(36.5432);
  });

  it('acepta el punto decimal', () => {
    expect(parseRate('36.5432')).toBe(36.5432);
  });

  it('acepta una tasa entera', () => {
    expect(parseRate('40')).toBe(40);
  });

  it('rechaza cero y negativos', () => {
    expect(parseRate('0')).toBeNull();
    expect(parseRate('-5')).toBeNull();
  });

  it('rechaza más de seis decimales', () => {
    expect(parseRate('36,5432109')).toBeNull();
  });

  it('rechaza texto', () => {
    expect(parseRate('abc')).toBeNull();
    expect(parseRate('')).toBeNull();
  });
});
