/**
 * RIF venezolano: letra del tipo de documento, 8 dígitos y un dígito verificador.
 *
 * El formato es fijo (`J-12345678-9`), así que el usuario solo teclea números: los guiones los
 * pone la interfaz. La letra va en un selector aparte porque cambia según quién es el negocio y
 * no forma parte del código que se teclea.
 */
export interface RifType {
  value: string;
  label: string;
}

/** Los dos tipos de documento que maneja un negocio: privado o gubernamental. */
export const RIF_TYPES: readonly RifType[] = [
  { value: 'J', label: 'J — Empresa privada' },
  { value: 'G', label: 'G — Ente gubernamental' },
];

const DIGITS = 9;
const BODY = 8;

/** Deja solo los dígitos, con tope de 9 (8 del cuerpo + verificador). */
export function rifDigits(value: string | null | undefined): string {
  return (value ?? '').replace(/\D/g, '').slice(0, DIGITS);
}

/**
 * Lo que se ve dentro del campo: `12345678-9`.
 *
 * El guion aparece al teclear el noveno dígito. Si se mostrara antes, borrar el guion invisible
 * dejaría al usuario atrapado sin poder borrar.
 */
export function formatRifBody(digits: string): string {
  const clean = rifDigits(digits);

  return clean.length <= BODY ? clean : `${clean.slice(0, BODY)}-${clean.slice(BODY)}`;
}

/** RIF completo para guardar e imprimir: `J-12345678-9`. */
export function formatRif(type: string, digits: string): string {
  const letter = (type || 'J').toUpperCase();

  return `${letter}-${formatRifBody(digits)}`;
}

/** RIF listo para guardar, o `null` si el código no está completo. */
export function rifValue(type: string, digits: string): string | null {
  return isValidRif(digits) ? formatRif(type, digits) : null;
}

export function isValidRif(digits: string): boolean {
  return /^\d{9}$/.test(rifDigits(digits));
}

/** Separa un RIF ya guardado para poder editarlo en el selector y el campo. */
export function splitRif(value: string | null | undefined): { type: string; digits: string } {
  const raw = (value ?? '').trim().toUpperCase();
  const type = /^[A-Z]/.test(raw) ? raw.charAt(0) : 'J';

  return { type, digits: rifDigits(raw) };
}

/**
 * Opciones del selector. Si un RIF viejo trae otra letra (V, E, P…), se conserva como opción
 * para no perder el dato al abrir los ajustes.
 */
export function rifTypes(current: string | null | undefined): RifType[] {
  const type = (current ?? '').trim().toUpperCase().charAt(0);

  if (!type || RIF_TYPES.some((x) => x.value === type)) {
    return [...RIF_TYPES];
  }

  return [{ value: type, label: `${type} — Otro documento` }, ...RIF_TYPES];
}
