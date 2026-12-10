import { DOCUMENT } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PUBLIC_MOBILE_QUERY, mediaQuery } from '../../../shared/layout/media-query';

interface Term {
  readonly number: string;
  readonly title: string;
  readonly subjects: readonly string[];
}

/** Value of the term selector for the diploma box. */
const DIPLOMA = 'dipl';

/**
 * Study plans (ADR-036). Static curriculum (same content as the original Blade page, not from the
 * API), so it stays prerendered. Desktop: progress strip + grid of term cards. Phones: sticky term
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

  protected readonly diplomaSubjects: readonly string[] = ['Eclesiología', 'Apocalipsis', 'Neumatología', 'Administración pastoral'];

  /** Term open in the phone accordion (`null` = all closed). Desktop always shows every card. */
  protected readonly openTerm = signal<string | null>('01');

  /** Selected item of the phone term selector. */
  protected readonly selected = signal<string>('01');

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
