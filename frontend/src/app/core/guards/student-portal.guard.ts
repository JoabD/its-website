import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { map } from 'rxjs/operators';
import { FeatureFlagsService } from '../features/feature-flags.service';

/** ADR-033: las rutas del alumno (Mis materias, Mi Kardex, Mi información) solo existen con el acceso de alumnos encendido. */
export const studentPortalGuard: CanActivateFn = () => {
  const router = inject(Router);
  return inject(FeatureFlagsService)
    .studentPortalEnabled$()
    .pipe(map((enabled) => (enabled ? true : router.createUrlTree(['/admin']))));
};
