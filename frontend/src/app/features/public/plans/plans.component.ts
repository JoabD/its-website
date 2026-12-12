import { DOCUMENT, isPlatformBrowser } from '@angular/common';
import { Component, PLATFORM_ID, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { EMPTY, Observable, of } from 'rxjs';
import { catchError, map } from 'rxjs/operators';
import { CurriculumSubjectDto } from '../../../api/schema';
import { ApiClient } from '../../../core/http/api-client';
import { PUBLIC_MOBILE_QUERY, mediaQuery } from '../../../shared/layout/media-query';

interface Term {
  readonly number: string;
  readonly title: string;
  readonly subjects: readonly string[];
}

/** Value of the term selector for the diploma box. */
const DIPLOMA = 'dipl';

/** Names of the diploma subjects in the curriculum, in catalog order (ADR-042). */
export function diplomaSubjectNames(subjects: readonly CurriculumSubjectDto[]): string[] {
  return subjects
    .filter((s) => s.programType === 'Diploma')
    .sort((a, b) => a.displayOrder - b.displayOrder)
    .map((s) => s.name);
}

/**
 * Study plans (ADR-036). The term cards are static (same content as the original Blade page), so the
 * page stays prerendered. The diploma subjects come from the subject catalog (`/catalog/curriculum`,
 * ADR-042) and are fetched only in the browser, so the prerender never depends on the API. Desktop: progress strip + grid of term cards. Phones: sticky term
 * selector and accordion cards (one open at a time, `openTerm` signal).
 */
@Component({
  selector: 'shk-plans',
  imports: [RouterLink],
  templateUrl: './plans.component.html',
  styleUrl: './plans.component.css',
})
export class PlansComponent {
  private readonly document = inject(DOCUMENT);
  private readonly api = inject(ApiClient);
  private readonly isBrowser = isPlatformBrowser(inject(PLATFORM_ID));

  protected readonly isMobile = mediaQuery(PUBLIC_MOBILE_QUERY);
  protected readonly diploma = DIPLOMA;

  /** Informational tri-fold brochure (PDF on Google Drive). */
  protected readonly trifoldUrl = 'https://drive.google.com/file/d/1ENMpDrcOdfMuMr5R8Avjh6PazLOramt4/view?usp=sharing';

  protected readonly terms: readonly Term[] = [
    { number: '01', title: 'Primer Cuatrimestre', subjects: ['Bibliología', 'Introducción a la Teología', 'Pentateuco', 'Historia Eclesiástica'] },
    { number: '02', title: 'Segundo Cuatrimestre', subjects: ['Homilética', 'Teología Sistemática II', 'Hermenéutica', 'Evangelios Sinópticos'] },
    { number: '03', title: 'Tercer Cuatrimestre', subjects: ['Teología Sistemática', 'Sermón Expositivo', 'Hechos de los Apóstoles', 'Liderazgo'] },
    { number: '04', title: 'Cuarto Cuatrimestre', subjects: ['Teología Sistemática IV', 'Escatología', 'Epístolas Paulinas', 'Libros Sapienciales'] },
    { number: '05', title: 'Quinto Cuatrimestre', subjects: ['Ejercicios ministeriales', 'Teología Sistemática V', 'Evangelismo', 'Libros Históricos'] },
    { number: '06', title: 'Sexto Cuatrimestre', subjects: ['Evangelio de Juan', 'Apologética', 'Consejería pastoral', 'Ética ministerial'] },
  ];

  /**
   * Diploma subjects from the catalog: `null` while loading (and in the prerendered HTML), `[]` when
   * the request fails or the catalog has none.
   */
  protected readonly diplomaSubjects = toSignal(this.loadDiplomaSubjects(), { initialValue: null });

  /** Term open in the phone accordion (`null` = all closed). Desktop always shows every card. */
  protected readonly openTerm = signal<string | null>('01');

  /** Selected item of the phone term selector. */
  protected readonly selected = signal<string>('01');

  private loadDiplomaSubjects(): Observable<string[]> {
    if (!this.isBrowser) return EMPTY;
    return this.api.get<CurriculumSubjectDto[]>('/catalog/curriculum').pipe(
      map(diplomaSubjectNames),
      catchError(() => of<string[]>([])),
    );
  }

  protected toggleTerm(number: string): void {
    this.openTerm.update((open) => (open === number ? null : number));
    this.selected.set(number);
  }

  protected selectTerm(value: string): void {
    this.selected.set(value);
    if (value !== DIPLOMA) this.openTerm.set(value);
    const id = value === DIPLOMA ? 'diplomado' : `cuatrimestre-${value}`;
    // Wait one frame so the accordion has opened before scrolling to it.
    requestAnimationFrame(() => this.document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  protected scrollTo(id: string): void {
    this.document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }
}
