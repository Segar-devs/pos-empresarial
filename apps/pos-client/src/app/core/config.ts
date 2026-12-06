/**
 * Configuración del cliente.
 *
 * En escritorio (Electron) el token lo inyecta el proceso principal, que es el único que
 * puede leerlo del disco. Aquí se deja un token de desarrollo para `ng serve`, que llega por
 * el proxy de Angular al agente local.
 */
export const AGENT = {
  baseUrl: '/local',
  token: 'dev-token',
  pollMs: 2000,
} as const;
