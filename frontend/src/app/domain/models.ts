/**
 * Modelos de vista (ESPECIFICACION-TECNICA.md §6.2): derivados de los tipos generados, con tipos
 * afinados e identificadores "branded" para no confundir un StudentId con un OfferingId.
 * Regla dura: ningún componente de features/ importa directamente desde api/schema — siempre pasa
 * por un mapper explícito (core/*.mappers.ts) hacia estos tipos.
 */

export type StudentId = string & { readonly __brand: 'StudentId' };
export type OfferingId = string & { readonly __brand: 'OfferingId' };
export type RegionId = string & { readonly __brand: 'RegionId' };
export type PeriodId = string & { readonly __brand: 'PeriodId' };

export function asStudentId(value: string): StudentId {
  return value as StudentId;
}

export function asOfferingId(value: string): OfferingId {
  return value as OfferingId;
}

export type UserRole = 'Student' | 'Teacher' | 'Administrator' | 'RegionalCoordinator' | 'RegionalSecretary';
export type Modality = 'Onsite' | 'Online' | 'Diploma';
export type ApplicationStatus = 'Pending' | 'Approved' | 'Rejected';
export type StudyPlan = 'Quarterly' | 'Semester';
export type ProgramType = 'Quarterly' | 'Diploma';

export const MODALITY_LABELS: Record<Modality, string> = {
  Onsite: 'Presencial',
  Online: 'Virtual',
  Diploma: 'Diplomado',
};

/**
 * Diplomados offered in the public admission form when modality is 'Diploma' (ADR-018).
 * Hardcoded on purpose for now; must match `DiplomaPrograms.All` in the backend Domain, which
 * rejects any other value.
 */
export const DIPLOMA_PROGRAMS: readonly string[] = ['Consejería y Psicología Pastoral'];

/**
 * Plan de estudios del alumno (distinto de la clasificación de materias del currículo):
 * Cuatrimestral (RN de producto: toda solicitud pública aprobada entra así, cuatrimestre 1) o
 * Semestral (solo asignable al dar de alta manualmente o por Excel). Por ahora es solo
 * clasificación/reporte — no determina qué materias se asignan.
 */
export const STUDY_PLAN_LABELS: Record<StudyPlan, string> = {
  Quarterly: 'Cuatrimestral',
  Semester: 'Semestral',
};

export const PROGRAM_TYPE_LABELS: Record<ProgramType, string> = {
  Quarterly: 'Materia normal',
  Diploma: 'Diplomado',
};

/** ADR-038: the only roles Usuarios assigns for now (no student or teacher accounts yet). */
export const ASSIGNABLE_STAFF_ROLES: readonly UserRole[] = ['Administrator', 'RegionalCoordinator'];

export const ROLE_LABELS: Record<UserRole, string> = {
  Student: 'Alumno',
  Teacher: 'Profesor',
  // ADR-038: "Administrador regional" administers one region (Región 1, Región 2, …, Virtual).
  Administrator: 'Administrador general',
  RegionalCoordinator: 'Administrador regional',
  RegionalSecretary: 'Secretario regional',
};

export const APPLICATION_STATUS_LABELS: Record<ApplicationStatus, string> = {
  Pending: 'Pendiente',
  Approved: 'Aprobada',
  Rejected: 'Rechazada',
};

export interface CurrentUser {
  readonly id: string;
  readonly enrollmentNumber: number;
  readonly role: UserRole;
  /** Roles adicionales al principal (2026-10, "un usuario puede tener múltiples roles") — hoy solo
   * se usa para Teacher: alguien cuyo rol principal es otro pero también puede dar clases. */
  readonly extraRoles: readonly UserRole[];
  readonly fullName: string;
  readonly email: string;
  readonly regionName: string | null;
  /** ADR-038: region a regional administrator is pinned to (the server enforces it; the UI only preselects it). */
  readonly regionId?: string | null;
  readonly modality: Modality | null;
  readonly currentTerm: number | null;
  readonly mustChangePassword: boolean;
}

export interface StudentCourseRow {
  readonly offeringId: OfferingId;
  readonly subjectName: string;
  readonly teacherName: string;
  readonly regionName: string;
  readonly periodCode: string;
  /** null = sin calificar; NUNCA undefined ni 0 como "vacío" (spec técnico §6.2). */
  readonly grade: number | null;
  /** RN-27: 7 automático por no presentar la materia. */
  readonly notPresented: boolean;
}

export interface ApiError {
  readonly title: string;
  readonly detail: string;
  readonly status: number;
}
