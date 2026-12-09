import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, UrlTree, provideRouter } from '@angular/router';
import { Observable, firstValueFrom } from 'rxjs';
import { studentPortalGuard } from '../guards/student-portal.guard';
import { FeatureFlagsService } from './feature-flags.service';

describe('FeatureFlagsService + studentPortalGuard (ADR-033)', () => {
  function setup() {
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    return { http: TestBed.inject(HttpTestingController), flags: TestBed.inject(FeatureFlagsService) };
  }

  function runGuard(): Promise<boolean | UrlTree> {
    const result = TestBed.runInInjectionContext(() => studentPortalGuard({} as never, {} as never)) as Observable<boolean | UrlTree>;
    return firstValueFrom(result);
  }

  it('redirects student-only routes to /admin while the student portal is off', async () => {
    const { http, flags } = setup();
    const pending = runGuard();
    http.expectOne((r) => r.url.endsWith('/auth/features')).flush({ studentPortalEnabled: false });

    const result = await pending;
    expect(result instanceof UrlTree).toBe(true);
    expect(TestBed.inject(Router).serializeUrl(result as UrlTree)).toBe('/admin');
    expect(flags.studentPortalEnabled()).toBe(false);
  });

  it('lets them through when it is turned back on, and only asks the API once', async () => {
    const { http, flags } = setup();
    const pending = runGuard();
    http.expectOne((r) => r.url.endsWith('/auth/features')).flush({ studentPortalEnabled: true });

    expect(await pending).toBe(true);
    expect(await runGuard()).toBe(true);
    http.expectNone((r) => r.url.endsWith('/auth/features'));
    expect(flags.studentPortalEnabled()).toBe(true);
  });

  it('assumes off if the API fails', async () => {
    const { http, flags } = setup();
    const pending = runGuard();
    http.expectOne((r) => r.url.endsWith('/auth/features')).flush(null, { status: 500, statusText: 'Error' });

    expect((await pending) instanceof UrlTree).toBe(true);
    expect(flags.studentPortalEnabled()).toBe(false);
  });
});
