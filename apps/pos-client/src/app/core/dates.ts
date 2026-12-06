const LOCALE = 'es-VE';

function toDate(value: Date | string | number): Date {
  return value instanceof Date ? value : new Date(value);
}

/**
 * Fecha y hora para mostrar en pantalla.
 *
 * Siempre en formato de 12 horas: en el mostrador se lee "3:45 p. m.", no "15:45".
 * `Intl` resuelve el texto del meridiano según el idioma y el equipo.
 */
export function formatDateTime(
  value: Date | string | number,
  options: Intl.DateTimeFormatOptions = {},
): string {
  return new Intl.DateTimeFormat(LOCALE, { ...options, hour12: true }).format(toDate(value));
}

/** Solo la hora: 3:45 p. m. */
export function formatTime(value: Date | string | number = new Date()): string {
  return formatDateTime(value, { hour: '2-digit', minute: '2-digit' });
}
