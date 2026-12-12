/**
 * Tipos generados desde el OpenAPI del backend (ESPECIFICACION-TECNICA.md §6.2).
 *
 * En un entorno con la API corriendo, este archivo se regenera con:
 *   npm run api:types   →  openapi-typescript http://localhost:5080/openapi/v1.json -o src/app/api/schema.ts
 *
 * Este archivo NO se edita a mano en un proyecto en marcha. Como este entregable se construyó sin
 * un backend en ejecución contra el cual generar el contrato, se transcribió a mano el contrato
 * documentado en PROMPT-MAESTRO.md §7 — la primera tarea real al integrar backend+frontend es
 * regenerarlo de verdad y dejar que cualquier divergencia rompa la compilación (ese es el objetivo).
 */

export type UserRole = 'Student' | 'Teacher' | 'Administrator' | 'RegionalCoordinator' | 'RegionalSecretary';
export type ModalityDto = 'Onsite' | 'Online' | 'Diploma';
export type ApplicationStatusDto = 'Pending' | 'Approved' | 'Rejected';
export type SchoolingLevelDto = 'Primary' | 'Secondary' | 'HighSchool' | 'Other';
export type StudyPlanDto = 'Quarterly' | 'Semester';
export type ProgramTypeDto = 'Quarterly' | 'Diploma';

export interface PagedResultDto<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalItems: number;
  totalPages: number;
  months?: string[];
}

export interface ProblemDetailsDto {
  type?: string;
  title: string;
  status: number;
  detail: string;
  traceId?: string;
  errors?: Record<string, string[]>;
}

export interface LoginResponseDto {
  accessToken: string;
  accessTokenExpiresAtUtc: string;
  refreshToken: string;
  userId: string;
  role: UserRole;
  mustChangePassword: boolean;
}

export interface RefreshTokenResponseDto {
  accessToken: string;
  accessTokenExpiresAtUtc: string;
  refreshToken: string;
}

/** ADR-040: POST /auth/change-password returns a fresh token pair (all sessions are revoked). */
export type ChangePasswordResponseDto = RefreshTokenResponseDto;

export interface CurrentUserDto {
  id: string;
  enrollmentNumber: number;
  role: UserRole;
  /** Roles adicionales al principal (2026-10, "un usuario puede tener múltiples roles") — hoy solo
   * se usa para Teacher (ver User.ExtraRoles en el backend). */
  extraRoles: UserRole[];
  fullName: string;
  email: string;
  regionName: string | null;
  /** ADR-038: set for regional administrators. */
  regionId?: string | null;
  modality: ModalityDto | null;
  currentTerm: number | null;
  mustChangePassword: boolean;
}

export interface RegionListItemDto {
  id: string;
  code: number;
  name: string;
  modalityScope: ModalityDto[];
}

export interface CurriculumSubjectDto {
  id: string;
  code: string;
  name: string;
  programType: 'Quarterly' | 'Diploma';
  termNumber: number | null;
  displayOrder: number;
  hasSyllabus: boolean;
  syllabusPdfUrl: string | null;
  /** Cuatrimestral (Virtual) o Semestral (Presencial) — a qué currículo pertenece esta materia
   * (plan de control escolar, fase "flujo de asignación", 2026-10). Determina en qué grupos de
   * Académico puede ofertarse. */
  plan: StudyPlanDto;
}

/** Configuración → Catálogo de materias (2026-10, pedido explícito del cliente: "el admin debe
 * también poder agregar una materia nueva al plan que sea y del número de cuatrimestre o semestre
 * que sea"). Distinto de CreateOfferingRequestDto: esto da de alta la materia en el catálogo (qué
 * existe), no asigna profesor/región (eso sigue siendo la pantalla Materias). `plan` es obligatorio
 * salvo para Diplomado, que siempre es Cuatrimestral. */
export interface CreateSubjectRequestDto {
  code: string;
  name: string;
  programType: ProgramTypeDto;
  termNumber: number | null;
  displayOrder: number;
  plan: StudyPlanDto;
}

export interface SubmitApplicationRequestDto {
  fullName: string;
  email: string;
  phone: string;
  churchName?: string | null;
  area?: string | null;
  community?: string | null;
  municipality?: string | null;
  state?: string | null;
  studyPurpose?: string | null;
  modality: ModalityDto;
  requestedRegionId: string | null;
  onlineReason: string | null;
  recaptchaToken: string;
  /** Required when modality is 'Diploma' (ADR-018); null otherwise. */
  diplomaProgram: string | null;
}

export interface SubmitApplicationResponseDto {
  applicationId: string;
  folio: string;
}

export interface ApplicationListItemDto {
  id: string;
  folio: string;
  applicantName: string;
  modality: ModalityDto;
  regionName: string;
  status: ApplicationStatusDto;
  submittedAtUtc: string;
  /** Fecha en la que la purga automática (30 días tras decidir) la elimina; null mientras Pending. */
  purgeScheduledAtUtc: string | null;
}

/** Catálogo vivo (Configuración → Documentos de inscripción): un ítem por documento activo. */
export interface ChecklistItemStateDto {
  id: string;
  label: string;
  checked: boolean;
}

export interface ApplicationChecklistDto {
  items: ChecklistItemStateDto[];
  isComplete: boolean;
}

export interface ApplicationDetailDto {
  id: string;
  folio: string;
  fullName: string;
  email: string;
  phone: string;
  area: string;
  community: string;
  municipality: string;
  state: string | null;
  churchName: string;
  studyPurpose: string;
  modality: ModalityDto;
  regionName: string;
  onlineReason: string | null;
  /** Diplomado chosen; null for non-Diploma modalities and for Diploma applications before ADR-018. */
  diplomaProgram: string | null;
  status: ApplicationStatusDto;
  submittedAtUtc: string;
  decisionReason: string | null;
  decidedAtUtc: string | null;
  isDeletable: boolean;
  approvedViaQuickAction: boolean;
  purgeScheduledAtUtc: string | null;
  checklist: ApplicationChecklistDto;
}

export interface UpdateChecklistRequestDto {
  checkedItemIds: string[];
}

export interface ApproveApplicationRequestDto {
  viaQuickAction: boolean;
}

export interface ApproveApplicationResponseDto {
  userId: string;
  enrollmentNumber: number;
  matricula: string;
  /** ADR-033: null mientras el acceso de alumnos esté apagado (no se generan credenciales). */
  temporaryPassword: string | null;
}

/** GET /auth/features (anónimo, ADR-033). */
export interface FeaturesDto {
  studentPortalEnabled: boolean;
}

/** Configuración → Documentos de inscripción (catálogo editable del checklist). */
export interface ChecklistItemListItemDto {
  id: string;
  label: string;
  displayOrder: number;
  isActive: boolean;
}

export interface CreateChecklistItemRequestDto {
  label: string;
}

export interface UpdateChecklistItemRequestDto {
  label: string;
  displayOrder: number;
}

export interface SetChecklistItemActiveRequestDto {
  isActive: boolean;
}

/** Configuración → Regiones (vista/edición administrativa completa). */
export interface RegionAdminListItemDto {
  id: string;
  code: number;
  name: string;
  abbreviation: string;
  modalityScope: ModalityDto[];
  isActive: boolean;
}

export interface UpdateRegionRequestDto {
  modalityScope: ModalityDto[];
  abbreviation: string;
}

export interface UserListItemDto {
  id: string;
  enrollmentNumber: number;
  matricula: string | null;
  fullName: string;
  email: string | null;
  phone: string | null;
  role: UserRole;
  /** Ver CurrentUserDto.extraRoles — permite mostrar en "Docentes" a alguien cuyo rol principal
   * no es Teacher (p. ej. un Administrador que también da clases). */
  extraRoles: UserRole[];
  status: string;
  regionName: string | null;
  modality: ModalityDto | null;
  currentTerm: number | null;
  plan: StudyPlanDto | null;
  /** Regiones donde esta persona da clases (2026-10, "un profesor puede ser asignado a varias
   * regiones") — solo relevante cuando role es Teacher o extraRoles incluye Teacher. */
  teachingRegionNames: string[];
  /** ADR-038: lets the edit panel preselect a regional administrator's region. */
  regionId?: string | null;
}

/** Panel de Usuarios → "Agregar usuario": alta de cualquier rol de staff (no alumnos — esos van
 * por Alumnos → "Agregar alumno", que usa su propio flujo con matrícula/plan/cuatrimestre). Correo
 * y teléfono opcionales (mismo ajuste que CreateStudentRequestDto): un Profesor recién agregado
 * puede no tener correo todavía — queda de alta pero sin acceso al sistema hasta que se capture.
 * birthDate ya NO es obligatoria (2026-10, pedido explícito del cliente) — se reemplazó por
 * regionIds, obligatorio solo cuando role es Teacher ("un profesor puede ser asignado a varias
 * regiones"). */
export interface CreateUserRequestDto {
  role: UserRole;
  fullName: string;
  email?: string | null;
  phone?: string | null;
  birthDate?: string | null;
  regionId?: string | null;
  modality?: ModalityDto | null;
  regionIds?: string[] | null;
}

export interface CreateUserResponseDto {
  userId: string;
  enrollmentNumber: number;
  temporaryPassword: string;
}

/** Cambia rol/región/estatus de un usuario YA existente (UpdateUserCommand) — a diferencia de
 * AdminUpdateUserRequestDto (que edita nombre/correo/teléfono/contraseña), este endpoint es el que
 * usa "Docentes" → "Asignar como profesor" para convertir en Profesor a alguien que ya tiene cuenta
 * en el sistema, sin crear un usuario duplicado. El modelo de dominio tiene un solo rol por usuario
 * (no listas de roles): asignar "Teacher" aquí REEMPLAZA el rol anterior, no lo añade. */
export interface UpdateUserRequestDto {
  role: UserRole;
  regionId?: string | null;
  modality?: ModalityDto | null;
  status?: string | null;
}

/** "Docentes" → "Ya tiene cuenta" (2026-10, pedido explícito del cliente: "no necesitamos revocar
 * ni un rol... un usuario puede tener múltiples roles"). A diferencia de UpdateUserRequestDto (que
 * SÍ reemplaza el rol principal), este agrega Teacher como rol ADICIONAL sin tocar nada más del
 * usuario — ver POST /api/v1/users/{id}/teacher-role. */
export interface AssignTeacherRoleRequestDto {
  regionIds: string[];
}

/** Panel de Usuarios → editar (side panel): nombre/correo/teléfono + contraseña nueva opcional
 * (elegida por el admin, no temporal — dejar vacía conserva la contraseña vigente). */
export interface AdminUpdateUserRequestDto {
  fullName: string;
  email: string;
  phone: string;
  newPassword?: string | null;
}

/** Panel de Usuarios → restablecer contraseña (admin, no el propio usuario — ver ResetPasswordCommandHandler). */
export interface ResetPasswordResponseDto {
  temporaryPassword: string;
}

/** Alumnos → "Agregar alumno" → formulario manual. Correo y teléfono opcionales (ajuste de flujo
 * real: no siempre se tienen al capturar al alumno) — sin correo, el alumno queda registrado pero
 * sin acceso al sistema por ahora; sin teléfono, se queda sin la opción de "enviar por WhatsApp". */
export interface CreateStudentRequestDto {
  fullName: string;
  email?: string | null;
  phone?: string | null;
  birthDate: string;
  regionId: string;
  modality: ModalityDto;
  plan: StudyPlanDto;
  currentTerm: number;
}

export interface CreateStudentResponseDto {
  userId: string;
  enrollmentNumber: number;
  matricula: string;
  /** ADR-033: null mientras el acceso de alumnos esté apagado. */
  temporaryPassword: string | null;
}

/** Alumnos → "Agregar alumno" → importar Excel. */
export interface StudentImportRowErrorDto {
  rowNumber: number;
  code: string;
  message: string;
  rawValues: string[];
}

export interface StudentImportBatchDto {
  id: string;
  fileName: string;
  status: 'Processing' | 'Completed' | 'Failed';
  totalRows: number;
  importedRows: number;
  errors: StudentImportRowErrorDto[];
}

export interface ImportStudentsResponseDto {
  batchId: string;
  totalRows: number;
  importedRows: number;
  errors: StudentImportRowErrorDto[];
}

/** Alumnos → "Agregar alumno" → pestaña Excel → "Descargar plantilla". Mismo patrón que
 * SendPaymentReceiptResponseDto: el .xlsx viaja en base64 dentro del JSON (no un <a href> plano)
 * porque el endpoint requiere el header Authorization, así que la descarga se dispara desde JS. */
export interface StudentImportTemplateResponseDto {
  fileName: string;
  contentBase64: string;
}

export interface PeriodListItemDto {
  id: string;
  code: string;
  name: string;
  startsOnUtc: string;
  endsOnUtc: string;
  status: 'Active' | 'Closed';
}

export interface OfferingListItemDto {
  id: string;
  subjectName: string;
  regionName: string;
  regionId: string;
  teacherName: string;
  enrollmentCount: number;
  termNumber: number | null;
  plan: StudyPlanDto;
}

/** Académico → "Nueva asignación": crea el grupo (profesor + materia + región + periodo) que
 * antes no existía ningún formulario para crear — ver AssignTeacherCommand (backend, ya existía
 * sin UI). Es el paso que faltaba antes de poder "asignar materias automáticamente": sin un grupo
 * creado para una materia/región, no hay nada en qué auto-inscribir alumnos (plan de control
 * escolar, fase "flujo de asignación", 2026-10). */
export interface CreateOfferingRequestDto {
  periodId: string;
  subjectId: string;
  regionId: string;
  teacherId: string;
}

export interface StudentPaymentRowDto {
  studentId: string;
  enrollmentNumber: number;
  studentName: string;
  regionName: string;
  email: string;
  phone: string;
  paidByMonth: Record<string, boolean>;
  monthsDue: string[];
}

/** Panel de verificación de pagos: periodo activo (docs/Plan-Panel-Pagos.md). */
export interface CurrentPeriodResponseDto {
  id: string;
  code: string;
  name: string;
  startsOnUtc: string;
  endsOnUtc: string;
  monthCodes: string[];
  /** Todos los meses del cuatrimestre (sin tope de "hasta hoy") — usado por el panel de pagos para dejar marcar meses futuros. */
  allMonthCodes: string[];
}

/** Panel de verificación de pagos, fase 1: respuesta al enviar un recibo (email automático + datos para WhatsApp + PDF para descarga). */
export interface SendPaymentReceiptResponseDto {
  sentTo: string | null;
  whatsAppPhone: string | null;
  whatsAppMessage: string | null;
  pdfBase64: string;
  fileName: string;
}

/** Panel de verificación de pagos, sección 8: resumen financiero de un mes, por región. */
export interface BillingSummaryRegionRowDto {
  regionId: string;
  regionName: string;
  activeStudents: number;
  paidCount: number;
  dueCount: number;
  expectedTotal: number;
  collectedTotal: number;
}

export interface BillingSummaryResponseDto {
  monthCode: string;
  activeStudents: number;
  paidCount: number;
  dueCount: number;
  expectedTotal: number;
  collectedTotal: number;
  collectionRatePercent: number;
  byRegion: BillingSummaryRegionRowDto[];
}

/** Fase 6 del plan de control escolar: avisos institucionales. */
export interface AnnouncementListItemDto {
  id: string;
  title: string;
  body: string;
  publishedAtUtc: string;
}

/** Fase 7 del plan de control escolar: eventos del calendario institucional, público. */
export interface CalendarEventDto {
  id: string;
  title: string;
  description: string | null;
  startAtUtc: string;
  endAtUtc: string | null;
  regionId: string | null;
  regionName: string | null;
}

export interface StudentCourseRowDto {
  offeringId: string;
  subjectName: string;
  teacherName: string;
  regionName: string;
  periodCode: string;
  /** Decimal con un dígito (RN-25); null = sin calificar. */
  grade: number | null;
  /** RN-27: se registró 7 automático al promover porque no presentó la materia. */
  notPresented: boolean;
}

// ---------------------------------------------------------------------------------------------
// Rediseño de calificaciones (ADR-021): materias, matriz, importación, promoción y documentos.
// ---------------------------------------------------------------------------------------------

/** Materias → listado administrativo (incluye inactivas). */
export interface SubjectAdminItemDto {
  id: string;
  code: string;
  name: string;
  programType: ProgramTypeDto;
  plan: StudyPlanDto;
  termNumber: number | null;
  displayOrder: number;
  isActive: boolean;
  hasSyllabus: boolean;
  syllabusPdfUrl: string | null;
}

export interface UpdateSubjectRequestDto {
  code: string;
  name: string;
  termNumber: number | null;
  displayOrder: number;
}

export interface SubjectOrderItemDto {
  subjectId: string;
  displayOrder: number;
}

/** RN-31: resultado de "Sincronizar materias de alumnos". */
export interface CurriculumSyncResultDto {
  studentsProcessed: number;
  enrollmentsCreated: number;
  offeringsCreated: number;
}

export interface GradeMatrixSubjectDto {
  id: string;
  code: string;
  name: string;
  displayOrder: number;
}

export interface GradeMatrixCellDto {
  subjectId: string;
  grade: number | null;
  /** Valor capturado originalmente (solo auditoría; distinto de grade cuando se ajustó a 7). */
  capturedValue: number | null;
  isAdjusted: boolean;
  notPresented: boolean;
}

export interface GradeMatrixRowDto {
  studentId: string;
  enrollmentNumber: number;
  matricula: string | null;
  fullName: string;
  regionName: string | null;
  cells: GradeMatrixCellDto[];
  average: number | null;
  gradedCount: number;
  /** ADR-028: boleta congelada de este término, si existe ("Descargar boleta" baja la oficial; si no, la provisional). */
  reportCardId?: string | null;
}

export interface GradeMatrixResponseDto {
  periodId: string;
  periodName: string;
  modality: ModalityDto;
  plan: StudyPlanDto;
  /** ADR-027: null en Virtual = todas las regiones virtuales (la pantalla no pide región). */
  regionId: string | null;
  regionName: string;
  term: number;
  termLabel: string;
  subjects: GradeMatrixSubjectDto[];
  rows: GradeMatrixRowDto[];
  /** Aviso (ADR-026): alumnos de la misma modalidad, región y término que están en el OTRO plan
   * — no se mezclan; aparecen al cambiar el filtro Plan. */
  studentsInOtherPlan: number;
}

export interface GradeMatrixEntryDto {
  studentId: string;
  subjectId: string;
  grade: number;
}

export interface SaveGradeMatrixRequestDto {
  modality: ModalityDto;
  /** ADR-027: null en Virtual = todas las regiones virtuales (la pantalla no pide región). */
  regionId: string | null;
  term: number;
  /** ADR-026: el plan es filtro propio; si se omite, el backend asume Cuatrimestral. */
  plan: StudyPlanDto;
  entries: GradeMatrixEntryDto[];
}

export interface GradeMatrixEntryErrorDto {
  studentId: string;
  subjectId: string;
  code: string;
  message: string;
}

export interface SaveGradeMatrixResponseDto {
  saved: number;
  adjusted: number;
  unchanged: number;
  errors: GradeMatrixEntryErrorDto[];
}

export interface GradeTemplateResponseDto {
  fileName: string;
  contentBase64: string;
}

export interface GradeImportCellDto {
  subjectId: string;
  subjectName: string;
  rawValue: string;
  grade: number | null;
  isAdjusted: boolean;
  isChange: boolean;
}

export interface GradeImportRowErrorDto {
  subjectName: string | null;
  code: string;
  message: string;
}

export interface GradeImportRowDto {
  rowNumber: number;
  matricula: string;
  fullName: string;
  studentId: string | null;
  cells: GradeImportCellDto[];
  errors: GradeImportRowErrorDto[];
}

/** Importación por Excel, paso 1 (vista previa). El paso 2 manda `entries` a PUT /academic/grades/matrix. */
export interface GradeImportPreviewResponseDto {
  totalRows: number;
  toSave: number;
  adjusted: number;
  unchanged: number;
  rowsWithErrors: number;
  rows: GradeImportRowDto[];
  entries: GradeMatrixEntryDto[];
}

export interface PromotionPreviewStudentDto {
  studentId: string;
  fullName: string;
  matricula: string | null;
  enrollmentNumber: number;
  regionName: string | null;
  average: number | null;
  notPresentedSubjects: string[];
  willGraduate: boolean;
}

export interface PromotionPreviewResponseDto {
  periodName: string;
  termLabel: string;
  nextTermLabel: string;
  subjectsCount: number;
  students: PromotionPreviewStudentDto[];
  totalNotPresented: number;
  studentsInOtherPlan: number;
}

export interface PromoteGroupRequestDto {
  modality: ModalityDto;
  regionId: string | null;
  term: number;
  plan: StudyPlanDto;
}

export interface PromoteGroupResponseDto {
  promoted: number;
  graduated: number;
  reportCardsCreated: number;
  notPresentedMarked: number;
  enrollmentsCreated: number;
}

/** Boleta congelada de un alumno (RN-29) — el selector de "Boleta" solo ofrece estas. */
export interface StudentReportCardItemDto {
  id: string;
  folio: string;
  term: number;
  termLabel: string;
  periodName: string;
  average: number;
  revision: number;
  hasNotPresentedSubjects: boolean;
  createdAtUtc: string;
  /** RN-33 (ADR-024): boleta capturada a mano para un término cursado antes del sistema. */
  isHistorical: boolean;
}

export interface ReportCardCorrectionRequestDto {
  subjectId: string;
  grade: number;
  reason: string;
}

/** Estatus de materia en el Kardex: "Calificada" | "Pendiente" | "No presentó" | "Baja". */
export interface KardexSubjectRowDto {
  subjectId: string;
  subjectName: string;
  grade: number | null;
  isAdjusted: boolean;
  notPresented: boolean;
  status: string;
  periodCode: string;
}

export interface KardexTermGroupDto {
  termNumber: number;
  termLabel: string;
  /** true = boleta congelada (fuente oficial, solo se corrige con motivo). */
  isFrozen: boolean;
  reportCardId: string | null;
  folio: string | null;
  periodName: string | null;
  revision: number;
  averageGrade: number | null;
  subjects: KardexSubjectRowDto[];
  /** RN-33 (ADR-024): la boleta de este término es una captura histórica (periodName = etiqueta libre). */
  isHistorical: boolean;
}

/** Captura histórica (RN-33, ADR-024) — solo Administrator. */
export interface HistoricalCaptureSubjectDto {
  id: string;
  name: string;
  displayOrder: number;
}

export interface HistoricalCaptureTermDto {
  term: number;
  termLabel: string;
  subjects: HistoricalCaptureSubjectDto[];
}

export interface HistoricalCaptureOptionsDto {
  studentId: string;
  fullName: string;
  plan: StudyPlanDto;
  currentTermLabel: string;
  /** Términos anteriores al actual (o 1..6 si es egresado) que aún no tienen boleta. */
  terms: HistoricalCaptureTermDto[];
}

export interface HistoricalGradeInputDto {
  subjectId: string;
  /** null = vacía ⇒ 7.0 + "no presentó". */
  grade: number | null;
}

export interface CaptureHistoricalTermRequestDto {
  term: number;
  periodLabel: string;
  grades: HistoricalGradeInputDto[];
}

export interface CaptureHistoricalTermResponseDto {
  reportCardId: string;
  folio: string;
  term: number;
  termLabel: string;
  periodName: string;
  average: number;
  notPresentedCount: number;
  adjustedCount: number;
}

/** RN-34 (ADR-024): PUT /students/{id}/plan. */
export interface ChangeStudentPlanRequestDto {
  plan: StudyPlanDto;
}

export interface ChangeStudentPlanResponseDto {
  studentId: string;
  previousPlan: StudyPlanDto;
  newPlan: StudyPlanDto;
  currentTerm: number;
  enrollmentsRemoved: number;
  gradedEnrollmentsKept: number;
  emptyOfferingsDeleted: number;
  enrollmentsCreated: number;
}

export interface KardexResponseDto {
  studentId: string;
  enrollmentNumber: number;
  matricula: string | null;
  fullName: string;
  email: string | null;
  regionName: string | null;
  modality: ModalityDto | null;
  plan: StudyPlanDto | null;
  currentTerm: number | null;
  enrolledAtUtc: string;
  isGraduated: boolean;
  /** Promedio general (RN-28) — solo de términos congelados. */
  averageGrade: number | null;
  terms: KardexTermGroupDto[];
  /** RN-30: 6 boletas congeladas o egresado. Si es false, se emite constancia de estudios. */
  officialKardexAvailable: boolean;
  missingTerms: number[];
}

/** Verificación pública de un folio (ADR-023) — nunca trae calificaciones. */
export interface VerifyDocumentResponseDto {
  folio: string;
  documentType: string;
  studentName: string;
  description: string;
  issuedAtUtc: string;
  isValid: boolean;
  revision: number | null;
  note: string | null;
  /** ADR-030: matrícula del alumno (lo que se muestra en lugar del código/folio). */
  matricula?: string | null;
}
