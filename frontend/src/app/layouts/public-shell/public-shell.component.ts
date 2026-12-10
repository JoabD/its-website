import { AfterViewInit, Component, ElementRef, HostListener, OnDestroy, computed, inject, signal, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs/operators';
import { LoginModalService } from '../../core/auth/login-modal.service';
import { AuthStore } from '../../core/auth/auth.store';

interface NavItem {
  readonly path: string;
  readonly label: string;
}

interface TabItem extends NavItem {
  readonly icon: string;
}

/**
 * Public site shell (ADR-036). Desktop: white header with a segmented nav, "Acceder"/"Ir al panel"
 * and a gold "Inscríbete" pill. Phones (≤ 860px): compact header and a fixed bottom tab bar like the
 * admin one (ADR-035). The tab bar is not rendered on /inscripcion, where the form has its own sticky
 * action bar.
 */
@Component({
  selector: 'shk-public-shell',
  imports: [RouterLink, RouterLinkActive, RouterOutlet],
  templateUrl: './public-shell.component.html',
  styleUrl: './public-shell.component.css',
})
export class PublicShellComponent implements AfterViewInit, OnDestroy {
  private readonly loginModal = inject(LoginModalService);
  private readonly router = inject(Router);
  protected readonly auth = inject(AuthStore);

  protected readonly currentYear = new Date().getFullYear();
  protected readonly scrolled = signal(false);

  protected readonly navItems: readonly NavItem[] = [
    { path: '/', label: 'Inicio' },
    { path: '/planes', label: 'Planes' },
    { path: '/programas', label: 'Materias' },
    { path: '/calendario', label: 'Calendario' },
  ];

  protected readonly mobileTabs: readonly TabItem[] = [
    { path: '/', label: 'Inicio', icon: 'bi-house' },
    { path: '/planes', label: 'Planes', icon: 'bi-diagram-3' },
    { path: '/programas', label: 'Materias', icon: 'bi-journal-text' },
    { path: '/calendario', label: 'Fechas', icon: 'bi-calendar3' },
    { path: '/inscripcion', label: 'Inscríbete', icon: 'bi-pencil-square' },
  ];

  private readonly url = toSignal(
    this.router.events.pipe(
      filter((event): event is NavigationEnd => event instanceof NavigationEnd),
      map((event) => event.urlAfterRedirects),
    ),
    { initialValue: this.router.url },
  );

  /** The admission form has its own sticky action bar on phones, so the tab bar steps aside there. */
  protected readonly showTabbar = computed(() => !this.url().startsWith('/inscripcion'));

  private readonly headerEl = viewChild<ElementRef<HTMLElement>>('headerEl');
  private resizeObserver?: ResizeObserver;

  protected openLogin(): void {
    this.loginModal.open();
  }

  protected initials(): string {
    const name = this.auth.user()?.fullName?.trim();
    if (!name) return '?';
    const parts = name.split(/\s+/).filter(Boolean);
    return ((parts[0]?.[0] ?? '') + (parts[1]?.[0] ?? '')).toUpperCase() || name[0]!.toUpperCase();
  }

  @HostListener('window:scroll')
  protected onScroll(): void {
    this.scrolled.set(window.scrollY > 10);
  }

  /**
   * Exposes the real header height as `--shk-header-h` so sticky page bars (catalog search,
   * calendar region pills, plans term selector) and `.pub-anchor` targets sit right below it.
   */
  ngAfterViewInit(): void {
    const el = this.headerEl()?.nativeElement;
    if (!el || typeof ResizeObserver === 'undefined') return;

    const setHeaderHeightVar = () => {
      document.documentElement.style.setProperty('--shk-header-h', `${el.getBoundingClientRect().height}px`);
    };

    setHeaderHeightVar();
    this.resizeObserver = new ResizeObserver(setHeaderHeightVar);
    this.resizeObserver.observe(el);
  }

  ngOnDestroy(): void {
    this.resizeObserver?.disconnect();
  }
}
