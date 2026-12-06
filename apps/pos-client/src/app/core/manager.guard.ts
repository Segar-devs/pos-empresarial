import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthStore } from './auth.store';

/** Solo Administrador y Supervisor entran al panel. */
export const managerGuard: CanActivateFn = () => {
  const auth = inject(AuthStore);
  const router = inject(Router);

  return auth.isManager() ? true : router.createUrlTree(['/']);
};
