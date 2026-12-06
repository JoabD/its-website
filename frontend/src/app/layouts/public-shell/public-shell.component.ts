import { AfterViewInit, Component, ElementRef, HostListener, OnDestroy, inject, signal, viewChild } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { LoginModalService } from '../../core/auth/login-modal.service';
import { AuthStore } from '../../core/auth/auth.store';

/**
 * Header + footer portados 1:1 desde resources/views/partials/header.blade.php y
 * footer.blade.php del proyecto Laravel original (C:\laragon\www\shekinah). Mismas
 * clases/ids (#header, #menu, #menu-links, #btn-acceder, #menu-toggle, #foot, .foot-grid...)
 * para reusar tal cual el CSS portado en styles.scss. El toggle móvil y la sombra al hacer
 * scroll replican el comportamiento de site.js.
 */
@Component({
  selector: 'shk-public-shell',
  imports: [RouterLink, RouterLinkActive, RouterOutlet],
  templateUrl: './public-shell.component.html',
  styleUrl: './public-shell.component.css',
})
export class PublicShellComponent implements AfterViewInit, OnDestroy {
  private readonly loginModal = inject(LoginModalService);
  protected readonly auth = inject(AuthStore);

  protected readonly currentYear = new Date().getFullYear();
  protected readonly menuOpen = signal(false);
  protected readonly scrolled = signal(false);

  private readonly headerEl = viewChild<ElementRef<HTMLElement>>('headerEl');
  private resizeObserver?: ResizeObserver;

  protected toggleMenu(): void {
    this.menuOpen.update((open) => !open);
  }

  protected closeMenu(): void {
    this.menuOpen.set(false);
  }

  protected openLogin(): void {
    this.closeMenu();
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
   * El navbar real (header.blade.php) mide distinto según breakpoint/estado (logo más chico en
   * móvil, etc.). En vez de asumir un alto fijo (como hacía el `top: 75px` portado 1:1 de
   * programas.css), medimos el alto real del header y lo exponemos como variable CSS para que
   * cualquier elemento sticky de página (p. ej. #salto-rapido en el catálogo) se pegue justo debajo,
   * sin dejar huecos ni desajustarse al redimensionar la ventana.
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
