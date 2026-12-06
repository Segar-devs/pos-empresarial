import { HttpInterceptorFn } from '@angular/common/http';

/**
 * Añade el token de sesión a las llamadas al agente, salvo a las de autenticación.
 *
 * Se lee de `sessionStorage` y no de un servicio para no crear una dependencia circular entre
 * el interceptor y el almacén de sesión.
 */
export const sessionInterceptor: HttpInterceptorFn = (request, next) => {
  const token = sessionStorage.getItem('pos.token');

  if (!token || !request.url.includes('/local/') || request.url.includes('/local/auth/')) {
    return next(request);
  }

  return next(
    request.clone({
      setHeaders: { 'X-Session-Token': token },
    }),
  );
};
