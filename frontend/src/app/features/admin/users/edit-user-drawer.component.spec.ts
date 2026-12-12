import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { UserListItemDto } from '../../../api/schema';
import { EditUserDrawerComponent } from './edit-user-drawer.component';

describe('EditUserDrawerComponent (ADR-032)', () => {
  beforeAll(() => {
    // jsdom no implementa matchMedia (lo usa SwipeToCloseDirective).
    window.matchMedia ??= ((query: string) => ({ matches: false, media: query, addEventListener: () => {}, removeEventListener: () => {} }) as unknown as MediaQueryList);
  });

  function render(role: string) {
    TestBed.configureTestingModule({
      imports: [EditUserDrawerComponent],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(EditUserDrawerComponent);
    const user = { id: 'u1', fullName: 'Ana Pérez', email: 'ana@example.com', phone: '5512345678', role, enrollmentNumber: 1001 } as unknown as UserListItemDto;
    fixture.componentRef.setInput('user', user);
    fixture.componentRef.setInput('open', true);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.match((r) => r.url.endsWith('/catalog/regions')).forEach((r) => r.flush([{ id: 'r1', code: 1, name: 'Región 1' }]));
    fixture.detectChanges();
    return { fixture, el: fixture.nativeElement as HTMLElement, http };
  }

  it('does not offer a password for a student and never sends one', () => {
    const { fixture, el, http } = render('Student');
    expect(el.querySelector('[data-testid="password-section"]')).toBeNull();
    expect(el.textContent).not.toContain('contraseña');

    (fixture.componentInstance as unknown as { submit(): void }).submit();
    const request = http.expectOne((r) => r.url.endsWith('/users/u1/profile'));
    expect(request.request.body.newPassword).toBeNull();
    request.flush(null);
    http.verify();
  });

  it('keeps the optional password for staff users', () => {
    const { el } = render('Administrator');
    expect(el.querySelector('[data-testid="password-section"]')).not.toBeNull();
  });

  it('ADR-038: turns a staff user into a regional administrator of one region', () => {
    const { fixture, http } = render('Administrator');
    const drawer = fixture.componentInstance as unknown as {
      role: { set(v: string): void };
      regionId: { set(v: string): void };
      submit(): void;
    };
    drawer.role.set('RegionalCoordinator');
    drawer.regionId.set('r1');
    drawer.submit();

    http.expectOne((r) => r.url.endsWith('/users/u1/profile')).flush(null);
    const scope = http.expectOne((r) => r.url.endsWith('/users/u1') && r.method === 'PUT');
    expect(scope.request.body).toEqual({ role: 'RegionalCoordinator', regionId: 'r1' });
    scope.flush(null);
    http.verify();
  });

  it('ADR-038: a regional administrator needs a region', () => {
    const { fixture, el, http } = render('Administrator');
    const drawer = fixture.componentInstance as unknown as { role: { set(v: string): void }; submit(): void };
    drawer.role.set('RegionalCoordinator');
    drawer.submit();
    fixture.detectChanges();
    expect(el.textContent).toContain('Selecciona la región');
    http.verify();
  });
});
