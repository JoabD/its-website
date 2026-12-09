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
    return { fixture, el: fixture.nativeElement as HTMLElement, http: TestBed.inject(HttpTestingController) };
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
});
