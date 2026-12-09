import { ModalityDto, StudyPlanDto, UserListItemDto } from '../../../api/schema';
import { MODALITY_LABELS, STUDY_PLAN_LABELS } from '../../../domain/models';

/** ADR-034: el cuatrimestre/semestre 10 marca a un egresado (mismo convenio que el backend). */
export const GRADUATED_TERM = 10;

export type StudentStatusFilter = 'Active' | 'Inactive' | 'Graduated' | 'Blocked';

export interface StudentFilters {
  readonly modality: ModalityDto | null;
  readonly regionName: string | null;
  readonly plan: StudyPlanDto | null;
  readonly term: number | null;
  readonly status: StudentStatusFilter | null;
  readonly search: string;
}

export const EMPTY_STUDENT_FILTERS: StudentFilters = {
  modality: null,
  regionName: null,
  plan: null,
  term: null,
  status: null,
  search: '',
};

export type ChipTone = 'is-success' | 'is-muted' | 'is-warning' | 'is-danger' | 'is-gold' | 'is-navy';

export interface StudentRowView {
  readonly student: UserListItemDto;
  readonly code: string;
  readonly contact: string;
  readonly modalityLabel: string;
  readonly placeLabel: string;
  readonly planLabel: string;
  readonly statusLabel: string;
  readonly statusTone: ChipTone;
  readonly isInactive: boolean;
}

export function isGraduated(student: UserListItemDto): boolean {
  return student.currentTerm === GRADUATED_TERM;
}

function matchesStatus(student: UserListItemDto, status: StudentStatusFilter | null): boolean {
  switch (status) {
    case null:
      return true;
    case 'Graduated':
      return isGraduated(student);
    case 'Active':
      return student.status === 'Active' && !isGraduated(student);
    default:
      return student.status === status;
  }
}

/** Filtros en cascada (misma lógica que Calificaciones) + búsqueda por nombre, matrícula, No. de control o correo. */
export function filterStudents(students: readonly UserListItemDto[], filters: StudentFilters): UserListItemDto[] {
  const search = filters.search.trim().toLowerCase();
  return students
    .filter((s) => !filters.modality || s.modality === filters.modality)
    .filter((s) => filters.modality !== 'Onsite' || !filters.regionName || s.regionName === filters.regionName)
    .filter((s) => !filters.plan || s.plan === filters.plan)
    .filter((s) => filters.term === null || s.currentTerm === filters.term)
    .filter((s) => matchesStatus(s, filters.status))
    .filter(
      (s) =>
        !search ||
        s.fullName.toLowerCase().includes(search) ||
        (s.matricula ?? '').toLowerCase().includes(search) ||
        String(s.enrollmentNumber).includes(search) ||
        (s.email ?? '').toLowerCase().includes(search),
    )
    .sort((a, b) => a.fullName.localeCompare(b.fullName, 'es'));
}

export function toStudentRowView(student: UserListItemDto): StudentRowView {
  const graduated = isGraduated(student);
  const unit = student.plan === 'Semester' ? 'semestre' : 'cuatrimestre';
  const plan = student.plan ? STUDY_PLAN_LABELS[student.plan] : null;
  const planLabel = graduated
    ? 'Egresado'
    : [plan, student.currentTerm ? `${student.currentTerm}º ${unit}` : null].filter(Boolean).join(' · ') || '—';

  const [statusLabel, statusTone]: [string, ChipTone] =
    student.status === 'Inactive'
      ? ['Baja', 'is-muted']
      : student.status === 'Blocked'
        ? ['Bloqueado', 'is-danger']
        : graduated
          ? ['Egresado', 'is-gold']
          : ['Activo', 'is-success'];

  return {
    student,
    code: student.matricula ?? `No. ${student.enrollmentNumber}`,
    contact: student.email ?? 'Sin correo',
    modalityLabel: student.modality ? MODALITY_LABELS[student.modality] : '—',
    placeLabel: student.regionName ?? '—',
    planLabel,
    statusLabel,
    statusTone,
    isInactive: student.status === 'Inactive',
  };
}
