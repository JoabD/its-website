import { DOCUMENT, isPlatformBrowser } from '@angular/common';
import { DestroyRef, PLATFORM_ID, Signal, inject, signal } from '@angular/core';

/** Width at which the public site switches to its phone layout (bottom tab bar, steps, accordions). */
export const PUBLIC_MOBILE_QUERY = '(max-width: 860px)';

/**
 * Signal that tracks a CSS media query (ADR-036). Must be called in an injection context.
 * On the server/prerender it is always `false` (desktop markup is what crawlers see); the browser
 * corrects it on the first read and keeps it in sync while the window is resized.
 */
export function mediaQuery(query: string): Signal<boolean> {
  const state = signal(false);
  if (!isPlatformBrowser(inject(PLATFORM_ID))) return state.asReadonly();

  const view = inject(DOCUMENT).defaultView;
  if (!view?.matchMedia) return state.asReadonly();

  const list = view.matchMedia(query);
  state.set(list.matches);
  const onChange = (event: MediaQueryListEvent) => state.set(event.matches);
  list.addEventListener('change', onChange);
  inject(DestroyRef).onDestroy(() => list.removeEventListener('change', onChange));
  return state.asReadonly();
}
