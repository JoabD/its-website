import { Component, ElementRef, HostListener, inject, signal, viewChild } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { IonTabBar, IonTabButton } from '@ionic/angular';
import { AuthStore } from '../../core/auth/auth.store';
import { ROLE_LABELS } from '../../domain/models';

interface NavItem {
  readonly label: string;
  readonly path: string;
  readonly icon: string;
  readonly roles?: readonly string[];
  /** Prioriza este acceso en la barra de pestañas inferior (móvil) — ver mobileTabs(). Sin esta
   * marca, la barra tomaba ciegamente los primeros 4 accesos visibles del rol, dejando Kardex y
   * Calificaciones enterrados detrás de "Más" (pedido del cliente, 2026-10: "debe tener amplia
   * usabilidad en móviles" — Kardex/Calificaciones es justo lo que un profesor o admin necesita a
   * la mano en el celular, no una vez al mes como "Regiones"). */
  readonly mobileTab?: boolean;
}

interface NavGroup {
  readonly label: string | null;
  readonly items: readonly NavItem[];
}

/**
 * Menú agrupado en 3 categorías (pedido del cliente, 2026-09: "dale orden al menu, agrupa en 3
 * grandes categorias"). "Inicio" queda suelto arriba, sin encabezado, como es estándar en un
 * dashboard (patrón "Home" separado de las secciones). Criterio de agrupación:
 * - Administración: gestión institucional — avisos, inscripciones, staff, académico, calificaciones,
 *   pagos y el calendario institucional.
 * - Alumnos: todo lo referente al alumnado, tanto la vista administrativa (listado, Kardex de
 *   cualquier alumno) como la vista propia del alumno (Mis materias/Mi Kardex/Mi información).
 * - Configuración: catálogos de bajo cambio que alimentan al resto del sistema (regiones, checklist
 *   de documentos de inscripción).
 */
const NAV_GROUPS: readonly NavGroup[] = [
  {
    label: null,
    items: [{ label: 'Inicio', path: '/admin', icon: 'bi-house-door', mobileTab: true }],
  },
  {
    label: 'Administración',
    items: [
      { label: 'Avisos', path: '/admin/avisos', icon: 'bi-megaphone' },
      { label: 'Inscripciones', path: '/admin/inscripciones', icon: 'bi-journal-check', roles: ['Administrator'] },
      { label: 'Docentes', path: '/admin/docentes', icon: 'bi-person-workspace', roles: ['Administrator'] },
      { label: 'Usuarios', path: '/admin/usuarios', icon: 'bi-people', roles: ['Administrator'] },
      // Renombrado de "Académico" a "Materias" (2026-10, segundo rediseño: "esto es demasiado
      // confuso para un usuario") — el nombre de la pantalla ahora coincide con lo que hace: decidir
      // qué materia da cada profesor, nada de vocabulario de "periodos" u "ofertas" en el menú.
      { label: 'Materias', path: '/admin/academico', icon: 'bi-diagram-3', roles: ['Administrator', 'Teacher'] },
      { label: 'Calificaciones', path: '/admin/calificaciones', icon: 'bi-clipboard-check', roles: ['Teacher', 'Administrator'], mobileTab: true },
      { label: 'Pagos', path: '/admin/pagos', icon: 'bi-cash-coin', roles: ['Administrator', 'RegionalCoordinator', 'RegionalSecretary'] },
      { label: 'Calendario', path: '/admin/calendario', icon: 'bi-calendar-event', roles: ['Administrator', 'RegionalCoordinator', 'RegionalSecretary'] },
    ],
  },
  {
    label: 'Alumnos',
    items: [
      { label: 'Alumnos', path: '/admin/alumnos', icon: 'bi-mortarboard', roles: ['Administrator', 'RegionalCoordinator', 'RegionalSecretary'], mobileTab: true },
      { label: 'Kardex', path: '/admin/kardex', icon: 'bi-file-earmark-text', roles: ['Administrator', 'RegionalCoordinator', 'RegionalSecretary'], mobileTab: true },
      { label: 'Mis materias', path: '/admin/mis-materias', icon: 'bi-book', roles: ['Student'], mobileTab: true },
      { label: 'Mi Kardex', path: '/admin/mi-kardex', icon: 'bi-file-earmark-text', roles: ['Student'], mobileTab: true },
      { label: 'Mi información', path: '/admin/mi-perfil', icon: 'bi-person-circle', roles: ['Student'] },
    ],
  },
  {
    label: 'Configuración',
    items: [
      { label: 'Regiones', path: '/admin/configuracion/regiones', icon: 'bi-geo-alt', roles: ['Administrator'] },
      { label: 'Documentos de inscripción', path: '/admin/configuracion/checklist', icon: 'bi-ui-checks', roles: ['Administrator'] },
      { label: 'Catálogo de materias', path: '/admin/configuracion/materias', icon: 'bi-journal-bookmark', roles: ['Administrator'] },
    ],
  },
];

/**
 * Rediseño del panel admin (feedback del usuario: "se ve muy simple y fea, debe ser algo más
 * elegante, digno de un dashboard"). Cambios de fondo, no solo estéticos:
 * - "Volver al sitio" explícito: antes no había ninguna forma de regresar al sitio público desde
 *   el panel salvo editando la URL a mano.
 * - Menú de usuario (avatar + nombre + rol) con "Cambiar contraseña" / "Ver sitio público" /
 *   "Cerrar sesión" — el patrón estándar de cualquier dashboard, en vez de un botón suelto.
 * - Sidebar oscura con iconos Bootstrap Icons (ya cargados globalmente en index.html) en vez de
 *   una lista de texto plano; colapsable en móvil.
 *
 * Usabilidad móvil (pedido del cliente, 2026-09: "agregar Ionic para darle más versatilidad móvil"
 * — alcance acordado: piezas puntuales, sin tocar el sistema de diseño propio): además del sidebar
 * de arriba (que se sigue usando tal cual en escritorio y como menú "Más" completo en móvil), se
 * agrega una barra de pestañas inferior (ion-tab-bar) SOLO visible por debajo de "lg" — el patrón
 * de navegación estándar en apps móviles, con los primeros accesos visibles del rol actual a un
 * toque del pulgar, en vez de tener que abrir el menú hamburguesa para todo. "Más" reabre el mismo
 * sidebar de siempre (sidebarOpen) para el resto de las opciones — no se duplica lógica de menú.
 */
@Component({
  selector: 'shk-admin-shell',
  imports: [RouterLink, RouterLinkActive, RouterOutlet, IonTabBar, IonTabButton],
  templateUrl: './admin-shell.component.html',
  styleUrl: './admin-shell.component.css',
})
export class AdminShellComponent {
  protected readonly auth = inject(AuthStore);
  private readonly userMenuEl = viewChild<ElementRef<HTMLElement>>('userMenuEl');

  protected readonly sidebarOpen = signal(false);
  protected readonly userMenuOpen = signal(false);

  protected visibleGroups(): readonly NavGroup[] {
    const role = this.auth.role();
    // 2026-10 ("un usuario puede tener múltiples roles"): un Administrador (u otro rol principal)
    // que también da clases debe ver además las entradas de Teacher (p. ej. "Materias"), sin perder
    // las de su rol principal — ver AuthStore.extraRoles.
    const extraRoles = this.auth.extraRoles();
    return NAV_GROUPS.map((group) => ({
      label: group.label,
      items: group.items.filter(
        (item) => !item.roles || (role !== null && item.roles.includes(role)) || extraRoles.some((extraRole) => item.roles!.includes(extraRole)),
      ),
    })).filter((group) => group.items.length > 0);
  }

  /** Accesos marcados `mobileTab: true` del rol actual (máx. 4, por espacio en la barra) — el resto
   * vive detrás de "Más". Antes tomaba ciegamente los primeros 4 de NAV_GROUPS en orden de
   * declaración, lo que dejaba Kardex/Calificaciones fuera del alcance del pulgar en móvil (NAV_GROUPS
   * las lista después de Avisos/Inscripciones/Docentes). Si por algún motivo el rol no tiene ningún
   * ítem marcado, cae de vuelta a los primeros 4 visibles para no dejar la barra vacía. Misma fuente
   * que el sidebar (visibleGroups()), así que un rol nuevo o un cambio de menú no requiere tocar esto
   * aparte — solo agregar `mobileTab: true` al ítem que deba aparecer abajo. */
  protected mobileTabs(): readonly NavItem[] {
    const visible = this.visibleGroups().flatMap((group) => group.items);
    const prioritized = visible.filter((item) => item.mobileTab);
    return (prioritized.length > 0 ? prioritized : visible).slice(0, 4);
  }

  protected pageTitle(): string {
    const role = this.auth.role();
    if (role === 'Student') return 'Mi espacio';
    return 'Panel administrativo';
  }

  protected roleLabel(role: string): string {
    return ROLE_LABELS[role as keyof typeof ROLE_LABELS] ?? role;
  }

  protected initials(): string {
    const name = this.auth.user()?.fullName?.trim();
    if (!name) return '?';
    const parts = name.split(/\s+/).filter(Boolean);
    return ((parts[0]?.[0] ?? '') + (parts[1]?.[0] ?? '')).toUpperCase() || name[0]!.toUpperCase();
  }

  protected logout(): void {
    this.userMenuOpen.set(false);
    this.auth.logout();
  }

  /** Cierra el menú de usuario al hacer clic fuera de él (patrón estándar de dropdown). */
  @HostListener('document:click', ['$event'])
  protected onDocumentClick(event: MouseEvent): void {
    if (!this.userMenuOpen()) return;
    const container = this.userMenuEl()?.nativeElement;
    if (container && !container.contains(event.target as Node)) {
      this.userMenuOpen.set(false);
    }
  }
}
