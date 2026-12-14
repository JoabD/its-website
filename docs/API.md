# API.md — Contrato de la API

Base URL: `/api/v1`. Todas las respuestas de error siguen RFC 9457 (`ProblemDetailsDto` en
`frontend/src/app/api/schema.ts`). Los endpoints marcados 🔒 requieren `Authorization: Bearer
<accessToken>`; los marcados 🔒👑 además requieren un rol específico (validado siempre en servidor
vía `AuthorizationBehavior`, nunca solo en el frontend — RN-08).

Documentación interactiva real: una vez la API está corriendo, Scalar sirve el OpenAPI generado en
`/scalar/v1` (paquete `Scalar.AspNetCore`, ver `Program.cs`). Este documento es un mapa de alto
nivel, no reemplaza esa fuente generada desde el código.

## Auth (`/auth`)

| Método | Ruta | Descripción |
|---|---|---|
| POST | `/auth/login` | Límite 10/min por IP (429). `{ enrollmentNumber, password }` → `LoginResponseDto` (access + refresh token). RN-07. ADR-033: un alumno con el acceso apagado recibe 403 `Auth.StudentPortalDisabled` ("El acceso de alumnos no está habilitado por ahora."), solo después de validar la contraseña. Con el acceso apagado, cualquier token de alumno aún vigente también recibe 403 en el resto de los endpoints. |
| POST | `/auth/refresh` | Rota el refresh token. ADR-033: con el acceso de alumnos apagado, el de un alumno se revoca y responde 401 `Auth.StudentPortalDisabled`. |
| GET | `/auth/features` | Anónimo. ADR-033: `{ studentPortalEnabled }` (de `Features:StudentPortalEnabled`); el panel oculta menú/rutas del alumno si es false. |
| POST | `/auth/logout` | Anónimo, `{ refreshToken? }`: revoca ese refresh token (el access token expira solo). Límite 10/min por IP. Cambiar o restablecer la contraseña revoca todas las sesiones del usuario. |
| POST 🔒 | `/auth/change-password` | `{ currentPassword, newPassword }`. RN-24: obligatorio si `mustChangePassword=true`. ADR-040: devuelve `{ accessToken, accessTokenExpiresAtUtc, refreshToken }` (revoca todas las sesiones, incluida la actual). Mientras el token traiga la marca de contraseña temporal, cualquier otro caso de uso salvo `GET /auth/me` responde 403 `Auth.PasswordChangeRequired`. |
| GET 🔒 | `/auth/me` | `CurrentUserDto` del usuario autenticado. |

## Admisiones (`/admissions`)

| Método | Ruta | Descripción |
|---|---|---|
| POST | `/admissions/applications` | Público. Envía una solicitud de un paso: `{ fullName, email, phone, modality, requestedRegionId, diplomaProgram?, churchName?, area?, community?, municipality?, state?, studyPurpose?, recaptchaToken }`. Nombre, correo, teléfono, modalidad y reCAPTCHA son obligatorios; `requestedRegionId` es obligatorio para modalidad presencial; `diplomaProgram` es obligatorio para modalidad `Diploma` y debe ser uno de `DiplomaPrograms.All` (hoy solo `"Consejería y Psicología Pastoral"`; si no, 400 `ModalityChoice.DiplomaProgramRequired`/`UnknownDiplomaProgram`), se ignora en otras modalidades (ADR-018). RN-35 (ADR-043): `fullName` debe traer nombre(s) y apellido(s) sin abreviaturas, solo letras, espacios, guiones y apóstrofos; si no, 400 `PersonName.Incomplete` o `PersonName.InvalidCharacters`. Devuelve `{ applicationId, folio }`. ADR-040: 409 `Admission.AlreadySubmitted` si ese correo ya tiene una solicitud pendiente (también garantizado por índice único parcial, M008) y 409 `Admission.AlreadyRegistered` si el correo ya es de un usuario. |
| GET 🔒👑 Admin/RegionalCoordinator | `/admissions/applications?status&search&page&pageSize` | Bandeja paginada. ADR-038: el administrador regional solo ve las solicitudes de su región. |
| GET 🔒👑 Admin/RegionalCoordinator | `/admissions/applications/{id}` | Detalle completo. Incluye `diplomaProgram` (null salvo modalidad Diplomado, ADR-018). |
| POST 🔒👑 Admin/RegionalCoordinator | `/admissions/applications/{id}/approve` | RN-01: una solicitud decidida es inmutable. ADR-033: con el acceso de alumnos apagado, `temporaryPassword` es null y no se envía "Tus credenciales de acceso". ADR-040: 409 `AdmissionApplication.AlreadyDecided` (ya aprobada o rechazada, sin consumir matrícula) y 409 `AdmissionApplication.EmailInUse`. |
| POST 🔒👑 Admin/RegionalCoordinator | `/admissions/applications/{id}/reject` | `{ reason }`. |

## Catálogo (`/catalog`)

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/catalog/regions?modality` | Público. Filtra por modalidad si se envía. |
| GET | `/catalog/curriculum` | Público. Materias por cuatrimestre/diplomado, con `hasSyllabus`. RN-20. Solo devuelve el plan Cuatrimestral (`plan = Quarterly`) y el Diplomado; las materias del plan Semestral no se publican (ADR-041). |
| GET 🔒👑 Admin | `/catalog/subjects` | Listado administrable (formato anterior, se conserva). Incluye los dos planes, Cuatrimestral y Semestral (ADR-041). |
| GET 🔒👑 Admin | `/catalog/subjects/admin` | Módulo "Materias" (ADR-021): `SubjectAdminItemDto[]` con `plan`, `termNumber`, `displayOrder`, `isActive`, `hasSyllabus`, `syllabusPdfUrl`. |
| POST 🔒👑 Admin | `/catalog/subjects` | Alta de materia. |
| PUT 🔒👑 Admin | `/catalog/subjects/{id}` | `{ code, name, termNumber, displayOrder }`. Edición de la materia. |
| PUT 🔒👑 Admin | `/catalog/subjects/{id}/active` | `{ isActive }`. Una materia inactiva deja de inscribirse automáticamente (RN-31) pero conserva su historial. |
| PUT 🔒👑 Admin | `/catalog/subjects/order` | `{ items: [{ subjectId, displayOrder }] }`. Orden de las materias dentro de su cuatrimestre/semestre (es el orden de la matriz, boletas y Kardex). |
| POST 🔒👑 Admin | `/catalog/subjects/sync-students` | RN-31: `CurriculumEnrollmentService.SyncAll` — inscribe a cada alumno activo en las materias activas de su plan+término en el periodo activo (idempotente). Devuelve `CurriculumSyncResultDto`. |
| PUT 🔒👑 Admin | `/catalog/subjects/{id}/syllabus` | Publica/actualiza el PDF del temario. |
| DELETE 🔒👑 Admin | `/catalog/subjects/{id}` | Elimina la materia. 409 si ya tiene calificaciones (usar "desactivar" en ese caso). |

## Calendario (`/calendar`)

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/calendar?from&to` | Público (`.AllowAnonymous()`, ADR-020). Eventos desde `from` (por defecto, hoy en hora de México) hasta `to` (opcional). Devuelve `[{ id, title, description, startAtUtc, endAtUtc, regionId, regionName }]`. |
| POST 🔒👑 Admin/RegionalCoordinator/RegionalSecretary | `/calendar` | Crea un evento. 201 con `{ calendarEventId }`. |
| DELETE 🔒👑 Admin/RegionalCoordinator/RegionalSecretary | `/calendar/{id}` | Elimina un evento. |

## Académico (`/academic`) 🔒

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/academic/periods?page&pageSize` | |
| GET | `/academic/periods/current` | El periodo con estatus `Active` (RN-13: solo puede haber uno). |
| POST 🔒👑 Admin | `/academic/periods` | Abre un nuevo periodo. |
| GET | `/academic/offerings?periodId` | (Sin pantalla mientras las funciones de profesor estén retiradas, ADR-022.) Grupos ofertados. Una oferta sin profesor todavía ("pendiente", ver ADR-015) aparece con `teacherName: "Sin profesor asignado"`. |
| POST 🔒👑 Admin | `/academic/offerings` | Asigna profesor a una materia/región. Si ya existe una oferta pendiente para esa materia/región/periodo, la completa con el profesor en vez de rechazarla como duplicada (RN-22). Dispara RN-15 auto-inscripción. |
| DELETE 🔒👑 Admin | `/academic/offerings/{id}` | |
| POST 🔒👑 Admin | `/academic/offerings/auto-enroll` | Re-ejecuta la auto-inscripción manualmente. |
| GET 🔒👑 Admin/RegionalCoordinator | `/academic/grades/matrix?modality&regionId?&plan?&term` | ADR-021/ADR-026/ADR-027: matriz grupo × materias del periodo activo (`GradeMatrixResponseDto`): materias del plan+término en su orden, una fila por alumno activo **de ese plan** con celdas `{ grade, capturedValue, isAdjusted, notPresented }` y promedio truncado (RN-28). `plan` = `Quarterly` (por defecto) o `Semester`; `studentsInOtherPlan` avisa cuántos alumnos de la misma modalidad/región/término están en el otro plan. `regionId` es obligatorio en Presencial y opcional en Virtual: sin él, el grupo son todos los alumnos virtuales (`regionId: null`, `regionName: "Virtual"`). ADR-028: cada fila trae `reportCardId` (boleta congelada de ese término, o `null`); ADR-029: con él y las celdas la UI decide si la boleta ya se puede descargar. |
| PUT 🔒👑 Admin/RegionalCoordinator | `/academic/grades/matrix` | `{ modality, regionId (null en Virtual), plan?, term, entries: [{ studentId, subjectId, grade }] }` — lo usan el modal «Capturar calificaciones» de cada alumno y la confirmación de la importación (la matriz es de solo lectura, ADR-027). Guardado en lote; solo se envían celdas cambiadas. RN-25: decimal 0.0–10.0 con un decimal; < 7 se guarda como 7 y el valor original queda en `capturedValue` (auditoría, nunca se imprime). Devuelve `{ saved, adjusted, errors[] }`; los errores son por celda, el resto se guarda. |
| GET 🔒👑 Admin/RegionalCoordinator | `/academic/grades/template?modality&regionId?&plan?&term` | Plantilla Excel del grupo (base64 + nombre de archivo). Incluye una hoja oculta `_contexto` (periodo, grupo, plan, materias) para validar la importación. |
| POST 🔒👑 Admin/RegionalCoordinator | `/academic/grades/import/preview?modality&regionId?&plan?&term` | `multipart/form-data` (`file`). Paso 1 de 2: NO guarda nada; devuelve por fila/celda el valor actual, el nuevo, si se ajustará a 7 y los avisos. Celda vacía = sin cambio. Rechaza archivos que no sean la plantilla del sistema o de otro grupo/plan/periodo (una plantilla anterior a ADR-026, sin plan, se toma como Presencial = Semestral / Virtual = Cuatrimestral). El paso 2 es el mismo `PUT /academic/grades/matrix` con las entradas confirmadas. |
| GET 🔒👑 Admin/RegionalCoordinator | `/academic/promotion/preview?modality&regionId?&plan?&term` | Vista previa de "Promover" (`regionId` vacío = todas las regiones de la modalidad; solo alumnos del `plan` indicado, Cuatrimestral por defecto): alumnos, materias sin calificar que quedarán como "No presentó" (RN-27) y quién egresa. |
| POST 🔒👑 Admin/RegionalCoordinator | `/academic/promotion` | `{ modality, regionId?, plan?, term }`. RN-27/RN-29/RN-32: por alumno, completa las materias sin calificación con 7.0 + `notPresented`, congela la `TermReportCard` (folio único), sube un término o marca egresado si era el último, e inscribe las materias del siguiente término. Reanudable: un alumno ya congelado en ese término se omite. |
| GET 🔒👑 Admin/RegionalCoordinator | `/academic/report-cards/bulk/pdf?modality&regionId?&plan?&term` | ADR-029 — Un solo PDF con las boletas del grupo/plan/término (una por página): las congeladas del término + las **emitidas** (folio `ITS-B-…` + QR, registradas como `IssuedDocument`) de los alumnos con **todas** sus calificaciones. Los incompletos se omiten. 409 `ReportCard.NoneComplete` si no queda ninguna (el mensaje dice cuántos tienen pendientes). |
| GET 🔒👑 Admin/RegionalCoordinator | `/academic/students/{studentId}/report-card/pdf?term&plan?` | ADR-029 — «Descargar boleta» de Calificaciones: la congelada si ese término ya se promovió; si no, se **emite** con folio + QR (`IssuedDocument`, verificable; no crea `TermReportCard`) solo si todas las materias tienen calificación. 409 `ReportCard.Incomplete` ("Faltan N calificaciones: …"), `ReportCard.NotInTerm` o `ReportCard.StudentWithoutRegion`. |
| POST 🔒👑 Admin | `/academic/report-cards/{id}/corrections` | `{ subjectId, grade, reason }`. RN-29: única forma de cambiar una boleta congelada; registra la corrección (antes/después, motivo, usuario, fecha) y sube `revision`. |

Eliminados en el rediseño (ADR-021/ADR-022): `GET /academic/offerings/{id}/enrollments`, `PUT /academic/offerings/{id}/enrollments/{studentId}/grade`, `PUT /academic/offerings/{id}/enrollments/grades`, `GET|POST /academic/grades/import[/template]` (formato anterior), `GET /academic/grading-roster`, `GET /academic/students/{studentId}/offerings`, `POST /academic/students/{studentId}/ensure-offerings`, `PUT /academic/offerings/students/{studentId}/grades`, `GET|POST /academic/students/{studentId}/grades/import[/template]`, `POST /academic/students/{studentId}/promote` y `POST /academic/students/promote`. `POST /academic/periods` ya no promueve (RN-32): solo abre el periodo y sincroniza inscripciones (RN-31).

## Kardex y documentos (`/kardex`) 🔒👑 Student (solo el propio, `me`)/Admin/RegionalCoordinator/RegionalSecretary

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/kardex/{studentId}` | `KardexResponseDto`: términos con sus materias (`Calificada`, `Pendiente`, `No presentó`, `Baja`; sin aprobada/reprobada, RN-26), boleta congelada por término (`reportCardId`, `folio`, `revision`, `isHistorical`), promedio general truncado, `officialKardexAvailable` y `missingTerms` (RN-30). |
| GET | `/kardex/{studentId}/report-cards` | Boletas congeladas del alumno (`isHistorical` = captura histórica, RN-33). |
| GET | `/kardex/report-cards/{reportCardId}/pdf` | PDF de la boleta (folio + QR). |
| GET | `/kardex/{studentId}/pdf` | Kardex oficial en PDF con el formato de **certificado de estudios**, réplica del original (ADR-037/039): materias agrupadas por cuatrimestre o semestre según el plan, promedio general, "ampara N materias de un total de M" y firmas; sin QR impreso (folio en metadatos, verificable en /verificar). RN-30: 409 si no tiene las 6 boletas congeladas ni es egresado. Registra un `IssuedDocument` con folio nuevo en cada emisión (efecto secundario en un GET, ver ADR-021). |
| GET | `/kardex/{studentId}/diploma/pdf` | ADR-037/039: Diploma (carta horizontal, réplica del original; folio `ITS-D-…` en metadatos y verificable en /verificar, sin QR impreso; registra `IssuedDocument`). Mismo requisito que el Kardex oficial: 409 `Diploma.ProgramNotCompleted` con los términos que faltan. |
| GET | `/kardex/{studentId}/constancia/pdf` | Constancia de estudios (alumno no egresado). También registra `IssuedDocument`. |
| POST | `/kardex/{studentId}/email` | `{ email? }`. Envía el Kardex oficial si aplica; si no, la constancia. |
| GET | `/kardex/{studentId}/historical-capture` | 👑 Admin. "Captura histórica" (RN-33, ADR-024): `{ studentId, fullName, plan, currentTermLabel, terms: [{ term, termLabel, subjects: [{ id, name, displayOrder }] }] }` — términos anteriores al actual (o 1..6 si es egresado) sin boleta, con el currículo de su plan. |
| POST | `/kardex/{studentId}/historical-capture` | 👑 Admin. `{ term, periodLabel, grades: [{ subjectId, grade | null }] }` ⇒ 201 `{ reportCardId, folio, term, termLabel, periodName, average, notPresentedCount, adjustedCount }`. Congela una boleta marcada como histórica (folio + QR); `periodLabel` es texto libre (máx. 80). Calificación vacía ⇒ 7.0 "no presentó"; < 7 ⇒ 7.0 conservando lo capturado. 400 si el término no es anterior al actual, falta el periodo, hay materias ajenas al currículo o calificaciones inválidas; 409 si el término ya tiene boleta (usar corrección). No cambia el término en curso ni las inscripciones. |

## Verificación pública de documentos

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/public/documents/verify/{folio}` | Público (`.AllowAnonymous()`, ADR-020/ADR-023). Destino del QR (vía la página Angular `/verificar/{folio}`). Devuelve `{ folio, documentType, studentName, matricula, description, issuedAtUtc, isValid, revision, note }` — sin calificaciones ni datos de contacto; `note` avisa si la boleta es una captura histórica (RN-33) o fue corregida. ADR-030: `{folio}` es el código que solo viaja en el QR (ya no se imprime); la página muestra `matricula` y no rotula el código. 404 si el código no existe. |

## Alumno (`/students/me`) 🔒👑 Student

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/students/me/courses` | Materias del periodo activo con su calificación decimal (`null` = sin calificar, nunca `0`) y `notPresented` (RN-27). Ya no hay aprobada/reprobada (RN-26). |
| GET | `/students/me/profile` | |
| PUT | `/students/me/profile` | RN-23: solo datos de contacto propios. |

## Alumnos — administración (`/students`) 🔒👑 Admin

ADR-038: el administrador regional (`RegionalCoordinator`) también puede dar de alta (`POST /students`, solo en su región), dar de baja/reactivar (`POST /students/{id}/status`) y editar datos (`PUT /users/{id}/profile`) de alumnos **de su región**; 403 `Region.OutOfScope` fuera de ella. Importación, cambio de plan y borrado siguen siendo solo del administrador general.

| Método | Ruta | Descripción |
|---|---|---|
| POST | `/students` | Alta manual: `{ fullName, email, phone, birthDate, regionId, modality, plan, currentTerm }` ⇒ 201. ADR-033: `temporaryPassword` null y sin correo de credenciales mientras el acceso de alumnos esté apagado (igual en la importación por Excel). |
| POST | `/students/import` | Alta masiva por Excel (multipart `file`). |
| GET | `/students/import/template` | Plantilla Excel de alta masiva. |
| GET | `/students/import/{batchId}` | Resultado de un lote de importación. |
| POST | `/students/{id}/status` | `{ active }`: dar de baja / reactivar. |
| PUT | `/students/{id}/plan` | RN-34 (ADR-024): `{ plan: "Quarterly" | "Semester" }` ⇒ `{ studentId, previousPlan, newPlan, currentTerm, enrollmentsRemoved, gradedEnrollmentsKept, emptyOfferingsDeleted, enrollmentsCreated }`. Conserva el término en curso; retira las inscripciones del plan anterior sin calificación (las calificadas se conservan), borra ofertas pendientes que queden vacías e inscribe el currículo del plan nuevo. 409 si el alumno ya tiene boletas congeladas, ya es egresado o ya tiene ese plan. |
| DELETE | `/students/{id}` | Eliminar (solo dado de baja). |

## Usuarios (`/users`) 🔒👑 Admin

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/users?role&regionId&search&page&pageSize` | |
| POST | `/users` | Alta de personal. ADR-038: solo `Administrator` ("Administrador general") o `RegionalCoordinator` ("Administrador regional", `regionId` obligatorio); otro rol ⇒ 400. ADR-040: `email` obligatorio (se inicia sesión con él); la contraseña temporal se genera, se muestra una vez y se envía por correo. |
| PUT | `/users/{id}` | `{ role, regionId?, modality?, status? }`. ADR-038: el rol solo puede cambiarse a `Administrator` o `RegionalCoordinator` (400 `UpdateUser.RoleNotAssignable`); regional sin región ⇒ 400 `UpdateUser.RegionRequired`. |
| PUT | `/users/{id}/profile` | 👑 Admin. `{ fullName, email, phone, newPassword? }`: datos personales y, para el personal, contraseña opcional + correo de aviso. ADR-032: también edita **alumnos** (desde Calificaciones), sin contraseña (400 `AdminUpdateUser.StudentPasswordNotAllowed`) y sin correo. 403 sobre uno mismo, 409 si el correo ya existe. |
| POST | `/users/{id}/reset-password` | Genera contraseña temporal + `mustChangePassword=true`. ADR-033: 403 `Auth.StudentPortalDisabled` para alumnos mientras el acceso esté apagado. |

## Pagos (`/payments`) 🔒

| Método | Ruta | Descripción |
|---|---|---|
| GET | `/payments/matrix?periodId&regionId&page&pageSize` | Matriz alumno × mes. 🔒👑 Admin/RegionalCoordinator. |
| POST 🔒👑 Admin | `/payments/import` | `multipart/form-data`, Excel/CSV. Nunca falla el lote completo por una fila inválida (ver `PaymentImportBatch`). |
| GET 🔒👑 Admin | `/payments/import/{batchId}` | Estado + errores del lote. |
| POST 🔒👑 Admin | `/payments/notices` | Emite avisos de adeudo (RN-19: bloquea al cuarto aviso). |
| GET 🔒👑 Admin | `/payments/notices?studentId&page&pageSize` | Historial de avisos. |

## Errores

Todo error de negocio (`Result.Failure`) se traduce a un `ProblemDetailsDto` con el `status` HTTP
correspondiente al `ErrorType` del dominio (`Validation`→400, `NotFound`→404, `Conflict`→409,
`Forbidden`→403, `Unauthorized`→401, `Failure`→500). Ver `Api/Extensions/ResultExtensions.cs` y el
middleware `GlobalExceptionHandler` para excepciones no controladas.
