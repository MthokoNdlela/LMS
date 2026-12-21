import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { AuthService } from './auth.service';
import { API_URL } from './config';
import { Role } from './models';

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  if (!req.url.startsWith(API_URL)) return next(req);

  const auth = inject(AuthService);
  const token = auth.token();
  const request = token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;

  return next(request).pipe(
    catchError((error: unknown) => {
      const isAuthCall = req.url.includes('/api/auth/');
      if (error instanceof HttpErrorResponse && error.status === 401 && !isAuthCall) auth.logout(true);
      return throwError(() => error);
    }),
  );
};

export const authGuard: CanActivateFn = (_route, state) => {
  const auth = inject(AuthService);
  if (auth.isAuthenticated()) return true;
  return inject(Router).createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
};

// Staff-only pages (any back-office role). The API refuses these calls anyway; this just sends an Applicant
// somewhere useful.
export const adminGuard: CanActivateFn = () => {
  if (inject(AuthService).isAdmin()) return true;
  return inject(Router).createUrlTree(['/account']);
};

// Pages limited to specific roles.
export const roleGuard =
  (...roles: Role[]): CanActivateFn =>
  () => {
    const auth = inject(AuthService);
    if (auth.hasRole(...roles)) return true;
    return inject(Router).createUrlTree([auth.isAdmin() ? '/dashboard' : '/account']);
  };

// The online application journey is for applicants. Staff use the staff application form.
export const applicantGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  if (!auth.isAdmin()) return true;
  return inject(Router).createUrlTree(['/dashboard']);
};

// The old application form stays for staff. An applicant who follows an old link is sent to the online application.
export const staffFormGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  if (auth.isAdmin()) return true;
  return inject(Router).createUrlTree(['/apply']);
};
