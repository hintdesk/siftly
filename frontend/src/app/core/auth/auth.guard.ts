import { HttpErrorResponse } from '@angular/common/http';
import { CanActivateFn, Router } from '@angular/router';
import { inject } from '@angular/core';
import { catchError, map, of, throwError } from 'rxjs';
import { AuthService } from './auth.service';

export const authGuard: CanActivateFn = (route) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const requiredRoles = route.data['roles'] as string[] | undefined;
  const authorize = (roles: string[]) =>
    !requiredRoles || requiredRoles.some((role) => roles.includes(role))
      ? true
      : router.createUrlTree(['/']);

  const currentUser = auth.currentUser();
  if (currentUser) {
    return authorize(currentUser.roles);
  }

  return auth.loadCurrentUser().pipe(
    map((user) => authorize(user.roles)),
    catchError((error: unknown) =>
      error instanceof HttpErrorResponse && error.status === 401
        ? of(router.createUrlTree(['/login']))
        : throwError(() => error),
    ),
  );
};
