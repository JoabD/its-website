import { Injectable, inject, signal } from '@angular/core';
import { Observable, of } from 'rxjs';
import { catchError, map, shareReplay, tap } from 'rxjs/operators';
import { FeaturesDto } from '../../api/schema';
import { ApiClient } from '../http/api-client';

/**
 * ADR-033: banderas del backend (`Features:*` en appsettings) que cambian lo que ve el panel. Hoy solo
 * `studentPortalEnabled`: apagada, se ocultan el menú y las rutas del alumno. Si la API no responde se
 * asume apagada (lo conservador). La fuente de verdad sigue siendo el backend, que además rechaza el
 * login y las peticiones de alumnos; esto es solo UX (RN-08).
 */
@Injectable({ providedIn: 'root' })
export class FeatureFlagsService {
  private readonly api = inject(ApiClient);

  private readonly studentPortal = signal(false);
  readonly studentPortalEnabled = this.studentPortal.asReadonly();

  private request$?: Observable<FeaturesDto>;

  /** Carga una sola vez (memoizada) y emite las banderas. */
  load(): Observable<FeaturesDto> {
    this.request$ ??= this.api.get<FeaturesDto>('/auth/features').pipe(
      catchError(() => of<FeaturesDto>({ studentPortalEnabled: false })),
      tap((features) => this.studentPortal.set(features.studentPortalEnabled)),
      shareReplay(1),
    );
    return this.request$;
  }

  /** Para el guard de rutas del alumno. */
  studentPortalEnabled$(): Observable<boolean> {
    return this.load().pipe(map((features) => features.studentPortalEnabled));
  }
}
