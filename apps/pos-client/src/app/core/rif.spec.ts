import { describe, expect, it } from 'vitest';
import { formatRif, formatRifBody, isValidRif, rifDigits, rifTypes, rifValue, splitRif } from './rif';

describe('rifDigits', () => {
  it('deja solo dígitos', () => {
    expect(rifDigits('J-12.345.678-9')).toBe('123456789');
  });

  it('corta en nueve dígitos', () => {
    expect(rifDigits('123456789012')).toBe('123456789');
  });

  it('tolera vacío', () => {
    expect(rifDigits('')).toBe('');
    expect(rifDigits(null)).toBe('');
  });
});

describe('formatRifBody', () => {
  it('no pone guion antes del noveno dígito', () => {
    expect(formatRifBody('12345678')).toBe('12345678');
    expect(formatRifBody('123')).toBe('123');
  });

  it('pone el guion al llegar al verificador', () => {
    expect(formatRifBody('123456789')).toBe('12345678-9');
  });

  it('reformatea lo pegado con puntos o guiones', () => {
    expect(formatRifBody('J-12.345.678-9')).toBe('12345678-9');
  });
});

describe('formatRif', () => {
  it('compone el RIF completo', () => {
    expect(formatRif('J', '123456789')).toBe('J-12345678-9');
  });

  it('usa la letra del documento', () => {
    expect(formatRif('G', '409876543')).toBe('G-40987654-3');
  });
});

describe('rifValue', () => {
  it('devuelve null si el código está incompleto', () => {
    expect(rifValue('J', '12345678')).toBeNull();
    expect(rifValue('J', '')).toBeNull();
  });

  it('devuelve el RIF cuando están los nueve dígitos', () => {
    expect(rifValue('G', '409876543')).toBe('G-40987654-3');
  });
});

describe('isValidRif', () => {
  it('acepta nueve dígitos', () => {
    expect(isValidRif('123456789')).toBe(true);
  });

  it('rechaza menos dígitos o letras', () => {
    expect(isValidRif('12345678')).toBe(false);
    expect(isValidRif('12345678a')).toBe(false);
  });
});

describe('splitRif', () => {
  it('separa un RIF guardado', () => {
    expect(splitRif('J-12345678-9')).toEqual({ type: 'J', digits: '123456789' });
  });

  it('usa J por defecto si no hay RIF', () => {
    expect(splitRif(null)).toEqual({ type: 'J', digits: '' });
  });

  it('conserva letras de documentos viejos', () => {
    expect(splitRif('V-12345678-9').type).toBe('V');
  });
});

describe('rifTypes', () => {
  it('ofrece empresa privada y gubernamental', () => {
    const labels = rifTypes(null).map((x) => x.value);

    expect(labels).toEqual(['J', 'G']);
  });

  it('mantiene la letra de un RIF viejo como opción', () => {
    const tipos = rifTypes('V-12345678-9');

    expect(tipos[0].value).toBe('V');
    expect(tipos.some((x) => x.value === 'J')).toBe(true);
    expect(tipos.some((x) => x.value === 'G')).toBe(true);
  });
});
