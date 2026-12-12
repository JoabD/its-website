import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { CurriculumSubjectDto } from '../../../api/schema';

/** Term filter: every stage, one term (1..6) or the diploma. */
export type StageFilter = 'all' | number | 'diploma';

export interface SubjectGroup {
  readonly key: string;
  readonly title: string;
  readonly stage: string;
  readonly isDiploma: boolean;
  readonly subjects: readonly CurriculumSubjectDto[];
}

const TERM_TITLES = ['Primer', 'Segundo', 'Tercer', 'Cuarto', 'Quinto', 'Sexto'];

/** Lower-case text without accents, so "teologia" finds "Teología". */
export function normalizeText(value: string): string {
  return value.normalize('NFD').replace(/\p{Diacritic}/gu, '').toLowerCase().trim();
}

/**
 * Groups the curriculum by term (1..6) plus the diploma and applies the page filters. Term groups
 * keep only the Quarterly (Cuatrimestral) plan (ADR-041): the API already drops Semester subjects,
 * this is a second line of defense against duplicated names. Pure so it
 * can be unit-tested without the component.
 */
export function groupSubjects(
  subjects: readonly CurriculumSubjectDto[],
  stage: StageFilter,
  query: string,
  onlyWithPdf: boolean,
): SubjectGroup[] {
  const needle = normalizeText(query);
  const matches = (subject: CurriculumSubjectDto) =>
    (!needle || normalizeText(subject.name).includes(needle)) && (!onlyWithPdf || subject.hasSyllabus);
  const byOrder = (a: CurriculumSubjectDto, b: CurriculumSubjectDto) => a.displayOrder - b.displayOrder;

  const groups: SubjectGroup[] = [];
  for (let term = 1; term <= 6; term++) {
    if (stage !== 'all' && stage !== term) continue;
    const list = subjects
      .filter((s) => s.programType === 'Quarterly' && s.plan === 'Quarterly' && s.termNumber === term && matches(s))
      .sort(byOrder);
    if (list.length) {
      groups.push({
        key: `cuatrimestre-${term}`,
        title: `${TERM_TITLES[term - 1]} Cuatrimestre`,
        stage: `${term}.º cuatrimestre`,
        isDiploma: false,
        subjects: list,
      });
    }
  }
  if (stage === 'all' || stage === 'diploma') {
    const list = subjects.filter((s) => s.programType === 'Diploma' && matches(s)).sort(byOrder);
    if (list.length) {
      groups.push({
        key: 'diplomado',
        title: 'Diplomado en Formación Ministerial',
        stage: 'Diplomado',
        isDiploma: true,
        subjects: list,
      });
    }
  }
  return groups;
}

/**
 * Subject catalog (ADR-036): real curriculum from `/catalog/curriculum`, filterable by name, stage
 * and "only with PDF". Desktop shows an admin-style table with a header row per term; phones show
 * card lists per group. Filtering replaced the old jump chips + scroll-spy.
 */
@Component({
  selector: 'shk-catalog',
  imports: [RouterLink],
  templateUrl: './catalog.component.html',
  styleUrl: './catalog.component.css',
})
export class CatalogComponent {
  private readonly api = inject(ApiClient);

  /** `null` while the request is in flight. */
  protected readonly subjects = toSignal(
    this.api.get<CurriculumSubjectDto[]>('/catalog/curriculum').pipe(catchError(() => of<CurriculumSubjectDto[]>([]))),
    { initialValue: null },
  );

  protected readonly stageOptions: readonly { value: StageFilter; label: string }[] = [
    { value: 'all', label: 'Todos' },
    { value: 1, label: '1' },
    { value: 2, label: '2' },
    { value: 3, label: '3' },
    { value: 4, label: '4' },
    { value: 5, label: '5' },
    { value: 6, label: '6' },
    { value: 'diploma', label: 'Diplomado' },
  ];

  protected readonly query = signal('');
  protected readonly stage = signal<StageFilter>('all');
  protected readonly onlyWithPdf = signal(false);

  protected readonly groups = computed(() =>
    groupSubjects(this.subjects() ?? [], this.stage(), this.query(), this.onlyWithPdf()),
  );

  protected readonly visibleCount = computed(() => this.groups().reduce((total, g) => total + g.subjects.length, 0));

  protected readonly hasFilters = computed(() => !!this.query().trim() || this.stage() !== 'all' || this.onlyWithPdf());

  protected stageLabel(option: StageFilter): string {
    return typeof option === 'number' ? `${option}.º cuatrimestre` : option === 'diploma' ? 'Diplomado' : 'Todos';
  }

  protected onSearch(event: Event): void {
    this.query.set((event.target as HTMLInputElement).value);
  }

  protected onOnlyPdf(event: Event): void {
    this.onlyWithPdf.set((event.target as HTMLInputElement).checked);
  }

  protected clearFilters(): void {
    this.query.set('');
    this.stage.set('all');
    this.onlyWithPdf.set(false);
  }
}
