# DECISIONS.md — Architecture Decision Records

Formato: contexto → decisión → consecuencias. Las decisiones marcadas **(spec)** ya venían cerradas
en `PROMPT-MAESTRO.md` §11; el resto surgió al construir este entregable.

---

## ADR-001 — Versiones reales instaladas

**Contexto**: el spec pide .NET 10 / C# 14 y Angular 21, pero ambos ecosistemas publican parches
constantemente.

**Decisión**: se fijaron las versiones realmente instaladas y verificadas en el entorno de
construcción:

| Componente | Versión verificada |
|---|---|
| .NET SDK | 10.0.112 |
| Angular CLI / core | 21.2.24 / 21.2.0 |
| Node.js | 22.22.2 |
| MongoDB.Driver | 3.1.0 |
| MongoDB (servidor, desarrollo y Atlas) | 8.0 |

**Consecuencias**: cualquier `dotnet restore` futuro puede traer parches menores; si algo no
compila tras un `restore` limpio, lo primero a revisar es un cambio de comportamiento entre
parches, no un error de este código.

---

## ADR-002 — Esquema legado (spec)

**Contexto**: la base MySQL legada mezcla convenciones (nombres en español, claves foráneas
implícitas por convención de nombre, sin normalización de teléfono/email).

**Decisión**: el `Migrator` lee el esquema legado tal cual (`Legacy/LegacyModels.cs` refleja los
nombres de columna originales) y transforma explícitamente hacia los Value Objects del dominio
(`Email`, `PhoneNumber`, `PersonName`) en la capa de mapeo (`Mapping/AdmissionApplicationMapper.cs`),
nunca dentro del dominio mismo.

**Consecuencias**: el dominio permanece ignorante del esquema legado; el costo de esa ignorancia lo
paga el `Migrator`, que es desechable una vez completada la migración real.

---

## ADR-003 — RN-15 y `AutoEnrollmentPolicy` (spec)

**Contexto**: el sistema legado auto-inscribe alumnos a los grupos de su cuatrimestre/región al
abrir un periodo, pero la regla exacta de elegibilidad (cuatrimestre actual, modalidad, región)
solo existía como comportamiento observado, no como especificación escrita.

**Decisión**: se reconstruyó la regla como una política de dominio pura y con nombre propio,
`Academics/Policies/AutoEnrollmentPolicy.cs`, separada del caso de uso `AutoEnroll` que la invoca.
Esto permite que la regla tenga sus propias pruebas unitarias sin infraestructura
(`RN_15_Elegibilidad_por_cuatrimestre_y_region`, `RN_15_Enroll_es_idempotente`).

**Consecuencias**: si la regla real de negocio difiere de lo reconstruido, el cambio se hace en un
solo archivo con pruebas que documentan el comportamiento esperado.

---

## ADR-004 — Datos de cobranza (spec)

**Contexto**: los pagos legados se importan por lote (Excel/CSV) y no hay pasarela de pago en
línea; la "matriz de pagos" es un tablero de solo lectura por alumno × mes.

**Decisión**: `PaymentImportBatch` registra cada fila importada junto con sus errores
(`PaymentImportRowError`), nunca falla el lote completo por una fila inválida. `DelinquencyPolicy`
calcula meses adeudados de forma pura (sin efectos secundarios) a partir de `AcademicPeriodMonthsCalculator`
(RN-17) y del historial de pagos.

**Consecuencias**: una importación parcialmente inválida es visible y auditable, no un
todo-o-nada silencioso.

---

## ADR-005 — Regiones (spec)

**Contexto**: la modalidad "Presencial" depende de una región geográfica que el solicitante elige;
"Virtual" y "Diplomado" no tienen región real pero el legado guardaba un valor arbitrario.

**Decisión**: `RegionAssignmentPolicy` (RN-03) fuerza una región nula/lógica para Online/Diploma y
exige que la región elegida en Onsite pertenezca al `modalityScope` de esa región. La validación
vive en el dominio, no en el formulario Angular (que solo filtra las opciones visibles para UX).

---

## ADR-006 — Mapeo manual BsonDocument ↔ dominio (nueva)

**Contexto**: el spec técnico §3.3-D exige "cero setters públicos" en los agregados del dominio, y
el dominio no debe tener ninguna referencia a MongoDB (ni siquiera un atributo `[BsonId]`). El
driver oficial de MongoDB normalmente serializa objetos vía `BsonClassMap` + reflexión sobre
constructores/setters públicos.

**Decisión**: en vez de usar `BsonClassMap` (que hubiera forzado constructores públicos sin
argumentos o setters, rompiendo la regla de oro), cada repositorio en `Infrastructure/Persistence/`
escribe mapeo manual explícito `ToBson(...)` / `ToDomain(...)`, y el dominio expone factories
públicas con nombre (`Rehydrate`, `CreateStudentFromApplication`, etc.) para reconstruirse desde
datos ya validados.

**Consecuencias**: más código de mapeo escrito a mano, pero el dominio queda genuinamente aislado
de MongoDB — se podría cambiar de motor de persistencia sin tocar `Shekinah.Domain`. El costo se
paga una vez por agregado, no por cada campo nuevo.

---

## ADR-007 — CQRS propio en vez de MediatR (nueva, pero exigida por el spec)

**Contexto**: el spec prohíbe MediatR por licenciamiento (desde v11 requiere licencia comercial en
uso empresarial).

**Decisión**: `Application/Abstractions/Dispatcher.cs` implementa un dispatcher basado en
reflexión + `IServiceProvider`, con el mismo contrato conceptual (`ICommand`/`IQuery`/handlers) y
un pipeline de `IPipelineBehavior<TRequest,TResponse>` (logging, autorización, validación,
transacción) registrado vía Scrutor.

**Consecuencias**: el dispatcher es más simple que MediatR (sin `INotification`/pub-sub interno);
los eventos de dominio se despachan aparte, vía el Outbox, no a través de este mediator.

---

## ADR-008 — Reactive Forms tipados en vez de Signal Forms (spec técnico §6.5)

**Contexto**: Angular tiene un RFC de "Signal Forms" en desarrollo, pero no es estable en la
versión 21.2 usada aquí.

**Decisión**: se usa `NonNullableFormBuilder` + `FormGroup<T>` tipado explícitamente
(`admission-form.model.ts` es el caso más complejo: 5 grupos, ~30 campos, validaciones
condicionales).

**Consecuencias**: cuando Signal Forms se estabilice, la migración es localizada a los archivos
`*.model.ts` + plantillas; los stores y servicios no dependen de la forma de los formularios.

---

## ADR-009 — Cobertura real de pruebas de reglas de negocio (nueva, alcance honesto)

**Contexto**: el spec numera 24 reglas de negocio (RN-01 a RN-24), cada una exigiendo al menos una
prueba con nombre explícito.

**Estado real** (verificable en `backend/tests/Shekinah.Domain.UnitTests/`):

Cubiertas con prueba nombrada: RN-01, RN-02, RN-03, RN-05, RN-06, RN-07, RN-13, RN-14, RN-15,
RN-16, RN-17, RN-18, RN-19, RN-24.

No cubiertas todavía por una prueba unitaria del dominio (quedan como siguiente paso, no como
`NotImplementedException` oculto): RN-04, RN-08 a RN-12, RN-20 a RN-23. Varias de estas
(por ejemplo RN-08, "la autorización se evalúa siempre en servidor") sí están implementadas en
código — `AuthorizationBehavior` en Application, `[Authorize]` en los endpoints — pero su prueba
natural es de integración (`Shekinah.Api.FunctionalTests`), no del dominio puro, y esa suite no se
pudo ejecutar en este entorno sin acceso a NuGet.

**Consecuencias**: se prioriza declarar el estado real sobre inflar el conteo de "24/24 reglas
probadas" — la siguiente sesión de trabajo con acceso a NuGet debe correr
`dotnet test` en las 5 suites y cerrar los huecos listados arriba.

**Actualización 2026-12 (ADR-021)** — reglas nuevas del rediseño de calificaciones, todas con prueba
nombrada en `Shekinah.Domain.UnitTests/Academics/GradesRedesignTests.cs` (ejecutadas y en verde):

| Regla | Descripción | Prueba(s) |
|---|---|---|
| RN-25 | Calificación decimal 0.0–10.0, un decimal; < 7 se guarda como 7 (original en `CapturedValue`) | `RN_25_*` |
| RN-26 | Sin aprobada/reprobada | `RN_26_No_existe_reprobada_toda_calificacion_valida_cuenta_igual` |
| RN-27 | Al promover, materia sin calificación → 7.0 + "No presentó" | `RN_27_*` |
| RN-28 | Promedios truncados a un decimal | `RN_28_*` |
| RN-29 | Boleta congelada inmutable; solo cambia con corrección registrada | `RN_29_*` |
| RN-30 | Kardex oficial solo con 6 boletas congeladas o egresado | `RN_30_Kardex_oficial_solo_con_las_6_boletas_o_egresado` |
| RN-31 | Inscripción automática a materias activas del plan+término | `RN_31_Inscripcion_automatica_toma_solo_materias_activas_del_plan_y_termino_del_alumno` |
| RN-32 | Promover sube un término / egresa; abrir periodo ya no promueve | `RN_32_Promover_sube_un_termino_6_pasa_a_egresado_y_egresado_no_se_promueve` |
| RN-33 | Captura histórica: solo términos anteriores sin boleta, materias del currículo, etiqueta libre de periodo (ADR-024) | `RN_33_*` (en `HistoricalCaptureAndPlanChangeTests.cs`) |
| RN-34 | Cambio de plan conserva el término; no con boletas ni egresado; solo retira inscripciones sin calificar (ADR-024) | `RN_34_*` (en `HistoricalCaptureAndPlanChangeTests.cs`) |

Los casos de uso correspondientes tienen además pruebas de handler en
`Shekinah.Application.UnitTests/Academics/GradesRedesignHandlerTests.cs`.

---

## ADR-010 — Interceptor de refresh de token simplificado (nueva, alcance honesto)

**Contexto**: el spec pide un access token de 15 minutos + refresh token rotativo de 7 días, con
manejo automático de la renovación ante un 401.

**Decisión temporal**: `refreshInterceptor` (frontend) cierra sesión de forma segura ante cualquier
401 fuera de `/auth/login`, en vez de reintentar con el refresh token y una cola de peticiones en
vuelo.

**Consecuencias**: el usuario tiene que volver a iniciar sesión cada vez que el access token expira
(cada 15 minutos de inactividad de red), en vez de una renovación transparente. El backend ya
expone `POST /auth/refresh`; conectar el interceptor a ese endpoint es la mejora inmediata más
valiosa para la siguiente iteración.

---

## ADR-011 — `Migrator` cubre 2 de las tablas legadas (nueva, alcance honesto)

**Contexto**: la base legada tiene aproximadamente 6 tablas relevantes (preregistros, usuarios,
pagos, materias, grupos, calificaciones).

**Decisión**: se implementaron los lectores de `Preregistros` y `Usuarios` con su mapeo completo a
`AdmissionApplication`/`User`; los lectores restantes están marcados `// TODO` explícitamente en
`Legacy/LegacyMySqlReader.cs`, y el `Program.cs` del Migrator corre en modo dry-run (reporta lo que
migraría sin escribir a Mongo todavía).

**Consecuencias**: el Migrator no está listo para una migración de producción real; es un
esqueleto funcional con el patrón correcto (lector → mapper → reporte de reconciliación) para
completar las tablas restantes siguiendo el mismo molde.

---

## ADR-012 — Sin Docker: despliegue a Vercel + Azure App Service/MonsterASP.NET + MongoDB Atlas (decisión del cliente)

**Contexto**: la primera versión de este proyecto incluía `docker-compose.yml` y Dockerfiles para
backend y frontend como mecanismo de arranque y despliegue. El cliente indicó explícitamente que no
quiere Docker y que el destino real de producción es: **Vercel** (frontend), **Azure App Service o
MonsterASP.NET** (API, ambos con capa gratuita) y **MongoDB Atlas** (base de datos, capa gratuita
M0).

**Decisión**: se eliminó todo el andamiaje de Docker (`docker-compose.yml`, `backend/Dockerfile`,
`frontend/Dockerfile`, `frontend/nginx.conf`, `infra/mongo-init/`). En su lugar: `frontend/vercel.json`
para el build estático en Vercel, `.github/workflows/deploy-api.yml` para publicar la API a Azure
App Service, y `frontend/src/environments/` (`environment.ts` / `environment.production.ts`) para
que la API sepa a qué URL apuntar según el entorno — antes la URL era una ruta relativa fija
(`/api/v1`) que solo funcionaba porque nginx/el proxy de desarrollo colocaban la API en el mismo
origen; en Vercel el frontend y la API viven en dominios distintos, así que esa ruta relativa ya no
alcanza.

**Consecuencias**: el CI (`ci.yml`) sigue usando Testcontainers en el job de integración (que
internamente arranca un contenedor Mongo efímero en el runner de GitHub Actions), pero eso es una
herramienta de testing, no el mecanismo de despliegue del proyecto — no hay contradicción con "sin
Docker" en el sentido de producción. Un desarrollador que de todas formas prefiera un entorno local
en contenedores puede crear su propio `docker-compose.yml` fuera de este repositorio (no versionado
aquí), pero eso no es parte del contrato ni de los criterios de aceptación de ninguna fase.

---

## ADR-013 — Cadena de conexión a MongoDB por entorno

**Contexto**: el cliente pidió explícitamente que la cadena de conexión de desarrollo se vea
exactamente como `mongodb://localhost:27017/`, sin decorar con `?replicaSet=rs0`, a pesar de que el
proyecto exige transacciones multi-documento (RN-05, RN-14) que normalmente requieren un replica
set.

**Decisión**: se usa esa cadena tal cual en `appsettings.json` para desarrollo. Esto es seguro
porque el driver oficial `MongoDB.Driver` 3.x detecta la topología real del servidor al conectar
(comando `hello`), así que si el `mongod` de destino ya es parte de un replica set, las
transacciones funcionan igual sin que la URL lo declare explícitamente. En producción, la cadena
real es la SRV que entrega MongoDB Atlas para el clúster M0 — que además ya es, por diseño, un
replica set de 3 nodos, sin configuración adicional de nuestra parte.

**Consecuencias**: un desarrollador que instale un `mongod` **standalone** local (sin `--replSet`)
verá fallar las transacciones con `MongoCommandException: Transaction numbers are only allowed on a
replica set member` — documentado en `docs/RUNBOOK.md` con las dos alternativas (replica set local
de un nodo, o apuntar directo a un clúster Atlas de desarrollo).

---

## ADR-014 — Gmail SMTP con credenciales explícitas del cliente

**Contexto**: el cliente entregó credenciales SMTP de Gmail reales para usar en el envío de correo
del sistema (RN-04, RN-05, RN-06, RN-19): host, puerto, cuenta remitente, contraseña de aplicación,
nombre para mostrar y una dirección de copia por defecto.

**Decisión**: se reemplazó la sección de configuración genérica `Smtp` (pensada originalmente para
MailHog en desarrollo) por `EmailSettings`, con exactamente los campos y valores que dio el cliente:
`SmtpHost`, `SmtpPort`, `SenderEmail`, `SenderAppPassword`, `SenderDisplayName`, `DefaultCcAddress`.
`OutboxProcessor` ahora autentica siempre contra Gmail (usuario + contraseña de aplicación) y usa
STARTTLS en el puerto 587. Se agregó un puerto nuevo, `INotificationRecipients`, para que
`Application` pueda pedir la dirección de copia administrativa sin depender de Infrastructure
directamente (Clean Architecture, R3); `SubmitApplicationCommandHandler` (RN-04) es el único punto
que la usa, porque es el único correo que es genuinamente "administrativo" — los correos de
credenciales (RN-05), rechazo (RN-06) y morosidad (RN-19) son personales del alumno y **no** llevan
copia, para no filtrar sus datos a otra bandeja.

**Consecuencias**: el valor real de `SenderAppPassword` nunca se escribe en un archivo versionado
(R8): vive en `appsettings.Development.json` (git-ignored) en local, y en la variable de entorno
`EmailSettings__SenderAppPassword` del panel de Azure/MonsterASP en producción. `appsettings.json`
(el que sí se versiona) trae el resto de los valores en claro porque no son secretos — el correo
remitente y el nombre para mostrar son información pública de todas formas — pero deja
`SenderAppPassword` vacío a propósito.

---

## ADR-015 — "Calificar por alumno": rediseño de UI, materias sin profesor y promoción con elegibilidad (2026-10, pedido explícito del cliente)

**Contexto**: el cliente reportó, en este orden, tres problemas sobre la misma pantalla
("Calificaciones" → "Calificar por alumno"):

1. La UI original era un `<select>` de alumno + nada hasta elegir uno — "se ve sucio y poco
   intuitivo". Pidió un mockup con 3 filtros reactivos (región/plan/cuatrimestre-semestre) + tabla +
   panel lateral para calificar, más Bulk Assignment por Excel tanto por grupo como por alumno. Se
   construyó un mockup interactivo (Artifact tipo Design) con datos ficticios, se aprobó, y se
   implementó — ver el commit de esa fecha en `grades.component.ts`.
2. Tras implementar, la UI real no se veía "como el mockup" (botones dorados del `ButtonComponent`
   compartido en vez de la pastilla azul marino `#1a2744` del mockup; tarjetas `rounded-2xl` con
   sombra en vez de las planas `border-radius:12px` del mockup) — se corrigió con overrides CSS
   scoped (`::ng-deep shk-button.shk-btn-navy`, `::ng-deep shk-card > div`) **solo** dentro de
   `grades.component.ts`, dejando el resto de la app con la convención dorada existente.
3. **El problema de fondo**: un alumno con cuatrimestre/semestre ya asignado (`User.Academic`)
   seguía sin mostrar ninguna materia, porque el diseño original exige que exista un
   `CourseOffering` (creado solo cuando un admin asigna un profesor vía `AssignTeacherCommand`) y
   que el alumno esté inscrito en él — el número de término por sí solo nunca generaba materias. El
   cliente, tras la explicación de esa regla preexistente, dio dos instrucciones explícitas:
   - *"no importa por ahora solo un administrador lo hará [calificar]... necesitamos que se pueda
     calificar a los alumnos"* — es decir: la asignación de profesor debe dejar de ser requisito
     para poder calificar.
   - *"debemos habilitar eso de la promoción por alumno, y... debe haber una opción para que con
     una sola acción se promuevan al siguiente semestre o cuatrimestre, y los que tengan... una
     materia reprobada o simplemente no tiene calificación en alguna o todas las materias solo lo
     ignore"* — promoción (individual Y masiva) condicionada a haber aprobado TODO, sin romper por
     los que no cumplen.

**Decisión**:

- `CourseOffering.Teacher` pasó de `TeacherRef` (obligatorio) a `TeacherRef?` (opcional) — una
  "oferta pendiente". Nueva factory `CourseOffering.CreatePending(id, period, subject, region)` (sin
  profesor) junto a la `Create(...)` existente (con profesor, usada por `AssignTeacherCommand`
  cuando el admin sí quiere asignar uno desde el principio). Nuevo método `AssignTeacher(TeacherRef)`
  para completar una oferta pendiente más adelante — falla si ya tenía profesor.
- Nuevo caso de uso `EnsureStudentOfferingsCommand` (`POST /academic/students/{id}/ensure-offerings`,
  solo Administrator): dado un alumno y un periodo, crea (idempotente, vía
  `ICourseOfferingRepository.FindAsync`) una oferta pendiente por cada materia de
  `ISubjectRepository.GetByTermAndPlanAsync(alumno.Academic.CurrentTerm, alumno.Academic.Plan)` que
  todavía no tenga oferta, y lo inscribe. El frontend lo llama al abrir la ficha del alumno, antes
  de pedir `/offerings` — así el campo de calificación ya está habilitado cuando el admin ve la
  materia, sin que tenga que pasar antes por "Académico".
- `RecordGradeCommandHandler`, `RecordGradesBatchCommandHandler`, `RecordStudentGradesBatchCommandHandler`,
  `GetOfferingEnrollmentsQueryHandler` y `GetStudentOfferingsQueryHandler`: la comparación de dueño
  pasó de `offering.Teacher.Id != currentUser.UserId` a `offering.Teacher is null ||
  offering.Teacher.Id != currentUser.UserId` — una oferta sin profesor nunca tiene dueño, así que
  solo pasa un Administrator (por rol principal o `ExtraRoles`). `GetOfferingsQueryHandler` y
  `GetMyCoursesQueryHandler` muestran `"Sin profesor asignado"` en vez de reventar con NRE.
- `AssignTeacherCommandHandler`: si ya existe una oferta pendiente para esa materia/región/periodo,
  la completa con `AssignTeacher(...)` en vez de rechazarla como duplicada (antes RN-22 rechazaba
  cualquier oferta existente, con o sin profesor).
- Nuevo `PromotionEligibilityService` (estático, en `Application/Academics/`, sin estado): dado un
  alumno y un periodo, compara CADA materia del currículo de su plan+término actual contra sus
  inscripciones reales — si falta alguna, o tiene calificación nula, o `< Grade.PassingValue` (nueva
  constante, `= 7`, con `Grade.IsPassing`), no es elegible, y devuelve la razón en texto. Compartido
  por los dos casos de uso de promoción para no duplicar el criterio.
- Nuevo `PromoteStudentCommand` (`POST /academic/students/{id}/promote`, solo Administrator): promueve
  a UN alumno — "Avanzar de cuatrimestre/semestre" en su ficha — solo si
  `PromotionEligibilityService` lo aprueba; si no, `{promoted:false, reason}` sin ser un error.
- `PromoteStudentsCommandHandler` (masivo, ya existía): en vez de promover a ciegas a todos los
  candidatos de un plan+término, cada uno pasa por la misma `PromotionEligibilityService`; el que no
  cumple se cuenta en el nuevo campo `StudentsSkipped` de `PromoteStudentsResponse`, sin tocarlo ni
  fallar el lote.
- `GetGradingRosterQueryHandler`: el "Total" de materias por alumno ahora es el currículo completo
  de su plan+término (no solo lo que ya tiene oferta), para que la tabla deje de mostrar "0/0 — Sin
  materias" a un alumno que sí tiene término asignado pero cuyas materias aún no tenían oferta.

**Consecuencias**: cualquier código futuro que lea `CourseOffering.Teacher` debe tratarlo como
nullable — se hizo un grep completo de `.Teacher.` en `backend/src` en esta sesión y se corrigieron
todos los puntos encontrados (listados arriba), pero **no se corrió `dotnet build` ni `dotnet test`
en este entorno** (ver limitación ya declarada en el README/ADR-009): la primera tarea de quien
continúe es compilar y, si algo más referencia `offering.Teacher` sin null-check (por ejemplo en
`Shekinah.Api.FunctionalTests` o `Shekinah.Infrastructure.IntegrationTests`, no revisados aquí),
corregirlo con el mismo patrón. La regla de negocio "quién puede calificar una oferta sin profesor"
quedó deliberadamente simple (solo Administrator) porque el cliente dijo explícitamente que por
ahora solo administradores calificarán — si más adelante se abre a profesores, hay que decidir
contra qué comparar la propiedad en vez de "es el dueño".
## ADR-016 — Solicitud pública de admisión simplificada

**Contexto**: el cliente pidió reducir la fricción del formulario público, que originalmente requería cinco pasos y datos de expediente antes de que hubiera contacto con el aspirante. Solicitó una sola pantalla con datos de contacto, modalidad y campos de ubicación/iglesia opcionales.

**Decisión**: el formulario Angular ahora pide nombre, correo, teléfono y modalidad (más región para presencial); iglesia, área, comunidad, municipio, estado y propósito son opcionales. `SubmitApplicationCommand` valida los campos requeridos y límites de longitud, y el agregado conserva los campos opcionales usando domicilio/iglesia existentes. Las solicitudes iniciales dejan los datos de expediente no capturados vacíos/default hasta completarse durante admisión. Se actualizó el detalle administrativo y las fichas por correo/PDF.

**Consecuencias**: `ApplicantProfile.BirthDate` ahora es nullable y su mapeo Mongo tolera documentos anteriores y solicitudes nuevas sin fecha. La razón de modalidad virtual también queda opcional para que modalidad no agregue otro campo obligatorio. Compilación y pruebas no ejecutadas en esta sesión; revisar al levantar los servicios.

## ADR-017 — Formatos de admisión adjuntos a la confirmación

**Contexto**: el cliente pidió enviar al aspirante la solicitud de ingreso con su nombre y un formato de recomendación pastoral con su nombre, además de indicar los documentos que debe entregar. También solicitó enlazar la carpeta compartida de formatos desde el formulario público.

**Decisión**: `AdmissionRequestDocumentsPdfGenerator` genera dos PDFs imprimibles con membrete institucional: solicitud de inscripción (nombre y modalidad seleccionada precargados) y recomendación pastoral (nombre del aspirante precargado). `SubmitApplicationCommandHandler` los adjunta solo al correo de confirmación del aspirante, junto con la ficha de recepción existente; el correo enumera la documentación requerida y dirige solicitudes virtuales a `admin@institutoteologicoshekinah.com`. `admission-form.component.ts` enlaza la carpeta pública de Drive proporcionada por el cliente.

**Consecuencias**: pastor, iglesia, área, fecha/lugar y firmas permanecen en blanco para que se completen a mano. Los PDFs son generados en el momento del envío; compilar, verificar el render visual de ambos formatos y probar la entrega de correo queda pendiente en un entorno con SDK .NET 10 y SMTP configurado.

## ADR-018 — Selección de diplomado y correo de confirmación específico para Diplomado

**Contexto**: el cliente pidió (2026-12) que, cuando la modalidad del formulario público sea "Diplomado", aparezca un dropdown extra obligatorio con opciones fijas ("por ahora con opciones hardcodeadas en donde la única opción por el momento será Consejería y Psicología Pastoral"). Para esas solicitudes, el correo al aspirante debe adjuntar solo su cédula de inscripción, sin la lista de documentos a entregar, e indicar que puede entregarla en el stand del Instituto Teológico Shekinah en la Convención (24–27 de diciembre) o el día de inicio del Diplomado (12 de enero) en San Miguel 30, Morelos, con el enlace de ubicación de la iglesia.

**Decisión**: catálogo fijo en el dominio, `Shekinah.Domain/Admissions/DiplomaPrograms.cs` (espejo en el frontend: `DIPLOMA_PROGRAMS` en `domain/models.ts`). `ModalityChoice` gana `DiplomaProgram`; `ModalityChoice.Create(..., diplomaProgram)` lo exige y lo valida contra el catálogo cuando la modalidad es `Diploma` (extensión de RN-02, pruebas `RN_02_Diplomado_*`) y lo descarta en otras modalidades. Se agregó `ModalityChoice.Rehydrate(...)` sin validación, usado por `AdmissionApplicationRepository.ToDomain` (campo Mongo `diplomaProgram`, nullable) y por el migrador para filas Diploma del legado, para que solicitudes Diploma previas sin diplomado sigan cargándose. `SubmitApplicationCommand` recibe `DiplomaProgram` (opcional en el JSON, requerido por el validador si la modalidad es Diploma). En `SubmitApplicationCommandHandler`, el aspirante de Diplomado recibe un correo propio: adjunta únicamente la "solicitud de inscripción" (renombrada `Cedula-de-inscripcion.pdf`, ahora con el diplomado impreso bajo la casilla "Diplomado"), sin recomendación pastoral, sin ficha PDF y sin lista de documentos; fechas, dirección y enlace viven en constantes `DiplomaDelivery`. Se interpretó "cédula de inscripción" como la solicitud de inscripción firmable (la ficha PDF dice "no requiere firma autógrafa" y no tendría sentido entregarla). El correo a administración, la ficha HTML/PDF y el detalle admin muestran el diplomado.

**Consecuencias**: agregar un diplomado requiere tocar `DiplomaPrograms.All` y `DIPLOMA_PROGRAMS` a la vez; si crece, migrar a un catálogo editable como `ChecklistItemDefinition`. Las fechas de `DiplomaDelivery` son de la cohorte actual y hay que actualizarlas para la siguiente. Código escrito y revisado a mano (grep de call sites de `ModalityChoice.Create`, `GenerateEnrollmentRequest` y `ApplicationDetail`; balance de llaves verificado con script), **no compilado ni probado** en esta sesión: falta `dotnet build`/`dotnet test`, `ng build`, y verificar el render del PDF y la entrega del correo.

## ADR-019 — Componentes Angular separados en .ts, .html y .css (2026-12, pedido explícito del cliente)

**Contexto**: todos los componentes tenían `template` y `styles` inline en el `.ts`, lo que volvía archivos como `grades.component.ts` (~47 KB) difíciles de leer. El cliente pidió, por legibilidad, que cada componente tenga su `*.component.ts`, `*.component.html` y `*.component.css`.

**Decisión**: cada componente usa `templateUrl: './x.component.html'` y `styleUrl: './x.component.css'`, siempre los tres archivos, aunque el `.css` quede vacío (componentes que solo usan clases de Tailwind/estilos globales). Se eligió `.css` (no `.scss`) porque ningún estilo de componente usaba sintaxis SCSS (sin variables, anidamiento ni mixins); los estilos globales siguen en `src/styles.scss`. El schematic de `angular.json` pasa a `"style": "css"` para que `ng generate component` siga la misma convención. `App` (`app.ts`/`app.html`/`app.scss`) ya estaba separado y no se tocó. Prohibido volver a meter `template:`/`styles:` inline en componentes nuevos.

**Consecuencias**: el contenido se movió tal cual; solo se quitó la indentación común y se des-escaparon las secuencias de template literal (`\${{ ... }}` → `${{ ... }}` en pagos, `"\\201C"` → `"\201C"` en home). El presupuesto `anyComponentStyle` aplica igual. Hecho con un script y revisado a mano (cada `.ts` tiene `templateUrl` y `styleUrl`, ningún `template:`/`styles:` restante), **no compilado ni probado** en esta sesión: falta `ng build` y revisar visualmente las páginas.

## ADR-020 — Endpoints públicos: `.AllowAnonymous()` explícito (2026-12, calendario público)

**Contexto**: el cliente reportó que en el sitio público la sección Calendario pedía iniciar sesión, aunque desde la fase 7 se había decidido que el calendario es público. La ruta Angular `calendario` no tiene guard; el problema estaba en la API: `GET /api/v1/calendar` solo *omitía* `RequireAuthorization()`, pero `AddShekinahAuth` registra una `FallbackPolicy` que exige usuario autenticado, y en ASP.NET Core esa política aplica precisamente a los endpoints sin metadatos de autorización. Resultado: 401 para anónimos, y `refreshInterceptor` abría el modal de login.

**Decisión**: todo endpoint público lleva `.AllowAnonymous()` explícito en el endpoint (como ya hacían `/catalog/regions`, `/catalog/curriculum`, `/admissions/applications` y `/auth/login`), además de `[AllowAnonymousUseCase]` en su Query/Command. Omitir `RequireAuthorization()` no se considera suficiente. `POST`/`DELETE /calendar` siguen con `RequireAuthorization()` + `[RequireRole]`. Se corrigió el comentario de `AuthExtensions` que describía la regla anterior.

**Consecuencias**: cambio de una línea en `CalendarEndpoints.cs`, sin cambios en el frontend. **No compilado ni probado** en esta sesión: falta `dotnet build` y comprobar en una ventana privada que `/calendario` carga eventos sin sesión (y que crear/borrar eventos sigue pidiendo login).

---

## ADR-021 — Rediseño de calificaciones: decimales, matriz por grupo, boletas congeladas y Kardex oficial (2026-12, plan aprobado por el cliente)

**Contexto**: el cliente aprobó un rediseño completo de calificaciones (plan "Rediseño de calificaciones", artefacto del 2026-12). Sus puntos: las calificaciones son decimales con un decimal; nadie reprueba ("no hay aprobada/reprobada"); una calificación menor a 7 se registra como 7; al promover, una materia sin calificación queda en 7 con la nota "El alumno no presentó esta materia."; la captura debe ser por grupo (Modalidad → Región → Cuatrimestre/Semestre) en una matriz alumno × materia, con importación de Excel en dos pasos; "Promover" debe ser una acción explícita con vista previa; cada término promovido debe quedar congelado en una boleta inmutable con folio y QR; el Kardex oficial solo se emite al completar los 6 términos (o al egresar) y, mientras tanto, una constancia. Además se pidió un módulo "Materias" propio en el menú. Este ADR reemplaza, para la captura y la promoción, lo decidido en ADR-015 ("Calificar por alumno" y promoción por elegibilidad `Grade.IsPassing`).

**Decisión**:

- **Reglas nuevas RN-25 a RN-32** (numeración propia, continúa las RN-01..24 del spec):
  - RN-25: `Grade` es decimal 0.0–10.0 con un decimal como máximo. Un valor < 7 se guarda como 7.0 y el valor original queda en `CapturedValue` (solo auditoría; nunca se imprime en boletas ni Kardex). En pantalla se marca "aj.".
  - RN-26: no existe aprobada/reprobada; se eliminó `Grade.IsPassing` y la elegibilidad de promoción de ADR-015.
  - RN-27: al promover, una materia sin calificación se completa con 7.0 y `NotPresented = true`; la boleta imprime la nota "El alumno no presentó esta materia."
  - RN-28: todos los promedios (término, general) se **truncan** a un decimal, no se redondean (`GradeAveragePolicy`).
  - RN-29: al promover se congela una `TermReportCard` (agregado nuevo, colección `termReportCards`) con alumno, periodo, término, materias en su orden, promedio, folio y `revision`. Es inmutable salvo por `CorrectReportCardGradeCommand`, que exige motivo, deja un `ReportCardCorrection` (antes/después, usuario, fecha) y sube la revisión.
  - RN-30: el Kardex oficial requiere las 6 boletas congeladas o estatus Egresado (`OfficialKardexPolicy`); si no, se emite una Constancia de estudios. En el frontend el botón del Kardex oficial queda deshabilitado con la explicación ("faltan: …").
  - RN-31: `CurriculumEnrollmentService` inscribe a cada alumno activo en las materias **activas** de su plan+término en el periodo activo (idempotente), al abrir periodo, al promover y desde `POST /catalog/subjects/sync-students` (botón "Sincronizar" en Materias).
  - RN-32: abrir un periodo (`OpenPeriodCommand`) ya no promueve a nadie; "Promover" (`PromoteGroupCommand`) es la única vía: sube un término, o marca Egresado al terminar el último, y es reanudable (un alumno ya congelado en ese término se omite).
- **Backend**: `Shekinah.Application/Academics/Grading` (`GetGradeMatrixQuery`, `SaveGradeMatrixCommand`, `GetGradeTemplateQuery`, `PreviewGradeImportQuery`), `Academics/Promotion` (`PreviewPromotionQuery`, `PromoteGroupCommand`), `Documents/AcademicDocuments.cs` (boletas, boletas masivas, Kardex, constancia, corrección, verificación), `Catalog/ManageSubjects` (editar, ordenar, activar, sincronizar). Todos con `[RequireRole(Administrator)]` salvo los documentos del propio alumno. Infraestructura: `TermReportCardRepository`/`IssuedDocumentRepository` (mapeo manual `ToBson`/`ToDomain`, R3), `GradeWorkbook` (ClosedXML; plantilla con hoja `_contexto` VeryHidden y marcador `SHEKINAH-GRADES-V1`; la importación rechaza archivos ajenos o de otro grupo; celda vacía = sin cambio), `AcademicDocumentPdfGenerator` (QuestPDF; ver ADR-023).
- **Migración `M007_GradesToDecimal`** (idempotente): convierte calificaciones existentes a `Decimal128`, aplica el piso de 7 conservando el original en `capturedValue`, añade `notPresented=false` y crea los índices de `termReportCards` (`ux_folio` único, `ix_student_term`, `ix_term_modality_region`) e `issuedDocuments` (`ux_folio` único). **No se ejecutó contra ninguna base real** (solo la prueba unitaria de la conversión de documentos).
- **Frontend**: `features/admin/grades/` reconstruido en componentes pequeños (`grades` contenedor, `grade-filters`, `grade-matrix`, `grade-import-dialog`, `promote-dialog`); `features/admin/subjects/` (módulo Materias); `features/admin/kardex/academic-documents.component` (boleta por término, Kardex oficial o constancia), reutilizado en el Kardex y en la fila "Documentos" de Alumnos; `domain/grades.ts` (parseo/formato de calificaciones, promedio truncado, etiquetas de término). El Kardex ya no captura calificaciones: solo el Administrador corrige boletas congeladas, con motivo. Se eliminaron `features/admin/academic/` y `settings/subjects-settings` (sustituidos por Materias); `/admin/academico` y `/admin/configuracion/materias` redirigen a `/admin/materias`.

**Consecuencias**:

- Se eliminaron los endpoints de captura/promoción de ADR-015 (lista en `docs/API.md`). Cualquier cliente externo que los usara deja de funcionar.
- Promover inscribe las materias del siguiente término **en el periodo activo** (el mismo en que se promueve). Al abrir el siguiente periodo, `SyncAll` crea inscripciones nuevas en ese periodo; `GradeBook` y `AcademicRecordBuilder` resuelven duplicados prefiriendo el periodo activo / la inscripción calificada. Si el cliente prefiere que la inscripción del siguiente término espere al nuevo periodo, es un cambio acotado en `PromoteGroupCommandHandler`.
- `GET /kardex/{id}/pdf` y `/constancia/pdf` registran un `IssuedDocument` con folio nuevo en cada descarga (efecto secundario en un GET, aceptado para que cada impresión sea verificable; puede generar muchos folios si se descarga repetidamente).
- Alumnos Presenciales con plan Cuatrimestral (u otra combinación que no corresponda a la modalidad) no aparecen en la matriz; se informan en `excludedStudentsWithOtherPlan`. **El cliente debe confirmar** si existen y cómo tratarlos.
- Riesgos heredados, no resueltos aquí: las transacciones de Mongo son nominales (`MongoUnitOfWork` no pasa su sesión a los repositorios), así que una promoción interrumpida se recupera por ser reanudable, no por atomicidad; `M006` sigue sin registrarse en DI.
- Diplomados quedan fuera de este alcance (sin matriz ni boletas).
- Verificado en esta sesión: `dotnet build` (0 errores, 0 advertencias), `dotnet test` de Domain (35), Application (12), Architecture (6) e Infrastructure sin Docker (4 de 5; la prueba con Testcontainers no corre sin Docker), `ng build --configuration production` y `ng test --watch=false` (11). Además, contra una Mongo **desechable** (mongod local en otro puerto y carpeta temporal, replica set propio; nunca la base de desarrollo ni Atlas): `Shekinah.Api.FunctionalTests` (2/2, con las migraciones M001–M007 aplicadas sobre base vacía), una prueba de humo de la API (39 comprobaciones: alta de alumnos, sync, matriz con piso de 7 y error por celda, plantilla + vista previa, promoción reanudable, boleta/boletas masivas/constancia en PDF, 409 del Kardex oficial, corrección con revisión, verificación anónima por folio, módulo Materias, abrir periodo sin promover; más egreso en el término 6 con Kardex oficial) y un recorrido en navegador de Calificaciones, Promover, Alumnos → Documentos, Kardex, Materias y `/verificar`. Esa prueba encontró y se corrigió un bug: volver a importar la plantilla sin cambios marcaba como cambio la celda ajustada (la plantilla imprime 7.0 y se comparaba contra el capturado), lo que habría sobrescrito el valor original de auditoría; prueba `Importacion_de_plantilla_sin_tocar_no_cambia_calificaciones_ajustadas_RN_25`. Hallazgo previo, no corregido aquí: en una base **vacía**, M002 inserta "Región Morelia" antes del seed y entonces `DatabaseSeeder` ya no siembra las otras 4 regiones (no afecta bases existentes).

## ADR-022 — Funciones de profesor retiradas temporalmente del panel (2026-12, pedido explícito del cliente)

**Contexto**: con la captura por grupo (ADR-021) a cargo del Administrador, el cliente pidió quitar de Calificaciones/Académico todo lo relacionado con profesores y ocultar sus menús y rutas, pero **sin borrar** el rol ni sus datos, porque podrían volver más adelante.

**Decisión**: se conservan el rol `Teacher`, sus usuarios, `CourseOffering.Teacher` (nullable desde ADR-015) y los endpoints de ofertas (`/academic/offerings*`). Se retiran del frontend: la entrada "Docentes" del menú y del inicio, la vista "Mis materias" de profesor y el acceso de `Teacher` a Calificaciones (ahora solo `Administrator`, también en el backend vía `[RequireRole]`). La ruta `/admin/docentes` redirige al inicio; `features/admin/teachers/` se queda en el repositorio, sin ruta, para reactivarlo.

**Consecuencias**: un usuario con rol `Teacher` puede iniciar sesión pero solo ve Inicio/Avisos. Para reactivar: restaurar la ruta `docentes` en `admin.routes.ts`, su entrada en `NAV_GROUPS` (`admin-shell.component.ts`) y en el dashboard, y decidir cómo encaja la captura del profesor con la matriz por grupo (probablemente filtrando la matriz por las ofertas asignadas). Las ofertas existentes no se tocan ni se borran.

## ADR-023 — Documentos con QR verificable: QRCoder, EB Garamond y verificación pública (2026-12)

**Contexto**: el cliente pidió boletas, Kardex oficial y constancias con aspecto institucional (EB Garamond, dorado #c8a250 sobre azul marino #1a2744, calificación con número y letra, notas, folio, fecha, bloque Vo.Bo./Director General) y un código QR que permita a terceros comprobar que el documento es auténtico.

**Decisión**:

- PDFs con QuestPDF (ya usado; licencia Community). QR con **QRCoder 1.9.0** (`PngByteQRCode`, MIT, sin dependencias nativas) en `Shekinah.Infrastructure` — Domain sigue sin paquetes (R3).
- Tipografía **EB Garamond** (SIL Open Font License; `Documents/Fonts/*.ttf` + `OFL.txt`) como recurso incrustado, registrada una vez con `FontManager.RegisterFont`, para no depender de fuentes instaladas en el servidor.
- Folio `ITS-{B|K|C}-{AAMM}-{6 caracteres}` (`DocumentFolio`, alfabeto sin 0/O/1/I), único por índice de Mongo. Boletas: folio en `termReportCards`; Kardex y constancias: colección `issuedDocuments`.
- El QR apunta a `{Documents:VerificationBaseUrl}/{folio}` (configuración; por defecto `http://localhost:4200/verificar`). **En producción debe configurarse** con la URL pública del sitio (variable `Documents__VerificationBaseUrl`). La página Angular pública `/verificar/:folio` consulta `GET /api/v1/public/documents/verify/{folio}`, que es `.AllowAnonymous()` + `[AllowAnonymousUseCase]` (ADR-020) y devuelve solo tipo, alumno, término/descripción, fecha y revisión — nunca calificaciones ni datos de contacto.

**Consecuencias**: los folios son aleatorios (no secuenciales), por lo que no se pueden enumerar con facilidad, pero el endpoint no tiene límite de peticiones: si se vuelve un problema, añadir rate limiting. Una boleta corregida conserva su folio y la verificación avisa que la versión válida es la de mayor revisión. PDFs de muestra generados localmente con datos ficticios (fuera del repositorio).

## ADR-024 — Captura histórica de boletas y cambio de plan del alumno (2026-12, pedido explícito del cliente)

**Contexto**: dos pedidos del cliente al probar el rediseño de calificaciones (ADR-021) con sus datos de desarrollo. (1) Tres alumnos Presenciales estaban dados de alta con plan Cuatrimestral — la combinación que ADR-021 deja fuera de la matriz (Presencial = Semestral) — y no había forma de corregirlo sin tocar la base a mano. (2) "Captura histórica": los alumnos que ya venían cursando antes del sistema no tienen boleta congelada de sus términos anteriores, así que el Kardex oficial (RN-30) nunca se desbloquearía. El cliente pidió poder capturar, solo el Administrador y desde el Kardex, la boleta de un término pasado — con el periodo escrito como texto libre (p. ej. "Enero–Abril 2025"), las mismas reglas de calificación de la matriz, folio y QR — sin cambiar el término en curso del alumno, y marcada discretamente en la boleta como "Captura histórica".

**Decisión**:

- **RN-33 — Captura histórica** (`HistoricalCapturePolicy`, `TermReportCard.CaptureHistorical`, `CaptureHistoricalTermCommand` y `GetHistoricalCaptureOptionsQuery` en `Shekinah.Application/Documents/HistoricalCapture.cs`). Procede solo para un término **anterior** al que cursa el alumno (o cualquiera de 1..6 si ya es Egresado), que **no tenga boleta** (si ya la tiene, se rechaza con 409: lo que procede es la corrección de RN-29), con materias activas de ese término en el plan del alumno, y solo con materias de ese currículo. Calificaciones como en la matriz: decimales, < 7 ⇒ 7.0 conservando lo capturado (RN-25), vacía ⇒ 7.0 + "no presentó" (RN-27), promedio truncado (RN-28). La boleta es un `TermReportCard` normal (folio `ITS-B-…`, QR, corrección con bitácora, cuenta para RN-30) con `IsHistorical = true`, `PeriodId` vacío (en Mongo `period.id = null`, `historical = true`) y `PeriodName` = la etiqueta libre. No toca `User.Academic` ni ninguna inscripción.
- `ReportCardLine` guarda ahora `CapturedValue` (opcional; `null` en boletas anteriores a este ADR) para que la boleta conserve el valor original < 7 aunque no exista inscripción detrás (el caso histórico). "Promover" también lo llena desde la inscripción; el Kardex lo usa para la marca "aj.".
- Se nota de forma discreta: en el PDF de la boleta, una línea en Notas ("Captura histórica: periodo cursado antes de la operación de este sistema…"); en el Kardex oficial, "· captura histórica" junto al periodo del término; en la verificación pública por folio, en `note`; en pantalla, junto al folio del término y en el selector de boletas.
- Frontend: `HistoricalCaptureDialogComponent` (`features/admin/kardex/historical-capture-dialog.component.{ts,html,css}`, signals) abierto desde el enlace "Captura histórica" del Kardex admin (solo `Administrator` en la vista editable). Muestra en vivo qué se registrará (ajuste a 7.0, "no presentó"), el promedio truncado, y exige confirmar que la boleta queda congelada.
- **RN-34 — Cambio de plan** (`User.ChangeStudentPlan`, `AcademicState.ChangePlan`, `ChangeStudentPlanCommand`, `PUT /api/v1/students/{id}/plan`). Conserva el término en curso y la fecha de ingreso. No procede para un Egresado, si el plan es el mismo, ni si el alumno **ya tiene boletas congeladas** (mezclaría dos planes en su Kardex). Además retira al alumno de las materias del plan anterior **que no tienen calificación** (`CourseOffering.RemoveUngradedEnrollment`; las calificadas se conservan como historial), borra la oferta "pendiente" (sin profesor) que quede vacía y lo inscribe en el currículo del plan nuevo (RN-31). La respuesta detalla cuántas inscripciones retiró, conservó y creó, y cuántas ofertas borró.
- `M006_SeedSemesterPlanSubjects` queda registrada en DI (ADR-021 la dejó sin registrar): sin ella, una base existente no tiene materias semestrales y el plan Semestral no tendría currículo. `DatabaseSeeder` ya no siembra materias semestrales duplicadas cuando M006 ya las creó.

**Consecuencias**:

- Cambio aplicado a la base **local de desarrollo** del cliente (nunca Atlas), con respaldo previo en JSON fuera del repositorio: los 3 alumnos Presenciales Cuatrimestrales pasaron a Semestral conservando su 3er término, mediante `ChangeStudentPlanCommand` (los mismos handlers y repositorios de la API, ejecutados desde un arnés local sin los `BackgroundService` de correo y purga), y luego "Sincronizar materias". Detalle exacto en el reporte de la sesión.
- No hay pantalla para el cambio de plan: es un endpoint de Administrador. Si se vuelve frecuente, se puede agregar una acción en Alumnos.
- El cambio de plan no valida que el plan nuevo corresponda a la modalidad (Presencial = Semestral, Virtual = Cuatrimestral); con una combinación "cruzada" el alumno queda fuera de la matriz, como antes (se informa en `excludedStudentsWithOtherPlan`).
- La captura histórica confía en el Administrador: el sistema no puede comprobar el periodo tecleado ni las calificaciones (vienen del expediente en papel). Queda registrado quién la creó (`createdBy`) y cuándo; para cambiarla después, la corrección de RN-29 deja bitácora y sube la revisión.
- Un alumno que ya tiene boletas (históricas o por "Promover") no puede cambiar de plan; si ocurre, requiere una corrección manual fuera del sistema y un ADR nuevo.
- Verificado en esta sesión: `dotnet build` de la solución (0 errores), `dotnet test` de Domain (42), Application (20), Architecture e Infrastructure sin Docker (la prueba con Testcontainers no corre sin Docker), `ng build --configuration production` y `ng test --watch=false` (13). E2E contra una **copia desechable** de la base de desarrollo (mongod temporal; la copia se borró al terminar): 31 comprobaciones — opciones de captura, captura con decimal/ajuste/vacía, rechazos (término repetido 409, término actual 400, sin periodo, materia ajena, dos decimales), el término actual y sus inscripciones no cambian, PDF de la boleta con la nota, verificación anónima del folio, corrección de una boleta histórica (revisión 2), constancia, 409 del Kardex oficial con boletas faltantes, boletas masivas, y luego Promover 3→6 hasta egreso con 6 boletas (2 históricas) ⇒ Kardex oficial en PDF.

## ADR-025 — Correos de desarrollo local capturados en MongoDB (`devMailbox`) en lugar de enviarse (2026-12, pedido explícito del cliente)

**Contexto**: al probar en local, cada acción que genera correo (solicitudes, credenciales, avisos de pago, Kardex) lo enviaba de verdad por Gmail al administrador, a la copia (`DefaultCcAddress`) y a los alumnos. El cliente: "puedes agregarme algo para desactivar esos correos en Local Environment? mejor que vayan a una coleccion de MongoDB simples sin archivo adjunto, porque cuando pruebo es molesto". (En su base local, los 47 mensajes de `outboxMessages` ya estaban procesados o "Dead"; ninguno pendiente.)

**Decisión**:

- El outbox no cambia (RN-04: `OutboxEmailSender` → `outboxMessages` → `OutboxProcessor` con reintentos). Solo cambia el **último paso**, ahora detrás de `IEmailTransport` (`Shekinah.Infrastructure/Outbox/EmailTransports.cs`): `SmtpEmailTransport` (el código MailKit/Gmail de siempre, movido sin cambios) o `MongoCaptureEmailTransport`, que inserta en la colección `devMailbox` para, copia, cco, remitente, asunto, HTML, origen, id del mensaje del outbox y fechas, y de los adjuntos **solo** nombre, tipo y tamaño (nunca los bytes). El mensaje del outbox queda `Processed` igual que con SMTP.
- `EmailSettings:DeliveryMode` = `Smtp` | `MongoCapture`. `EmailDeliveryModeResolver`: un valor explícito válido manda; si falta o no se reconoce, **Development ⇒ MongoCapture** y cualquier otro entorno ⇒ Smtp. Por eso `appsettings.json` **no** fija el modo (fijar `Smtp` ahí anularía la protección de Development, porque ese archivo también se carga en local); producción sigue enviando sin configurar nada. `appsettings.Development.json.example` lo deja explícito en `MongoCapture`.
- La API registra al arrancar una línea "Correo: modo {Mode} …".

**Consecuencias**:

- Para enviar de verdad desde local hay que pedirlo explícitamente (`DeliveryMode = Smtp` o `EmailSettings__DeliveryMode=Smtp`); al hacerlo saldrán también los `Pending` acumulados.
- `devMailbox` crece sin límite en local (sin TTL a propósito, para poder revisar correos viejos); se vacía con `db.devMailbox.deleteMany({})`. En producción la colección no se crea.
- `outboxMessages` sigue guardando los adjuntos completos (comportamiento previo, necesario para reintentar el envío real); solo `devMailbox` los omite.
- Riesgo residual: un servidor de producción configurado por error con `ASPNETCORE_ENVIRONMENT=Development` capturaría en vez de enviar (la línea de arranque lo hace visible). No es un riesgo de fuga, solo de correos no enviados.
- Verificado en esta sesión: `dotnet build` (0 advertencias), pruebas nuevas `EmailDeliveryModeTests` (selección de modo, registro en DI y que el documento capturado no contiene los bytes del adjunto) y E2E con la API en Development contra una **copia desechable** de la base local (borrada al terminar): la API registró "Correo: modo MongoCapture"; dos correos nuevos (Kardex/constancia con PDF de ~129 KB y credenciales de un alumno dado de alta) terminaron en `devMailbox` (documento de 612 bytes: el adjunto solo como nombre/tipo/tamaño) y sus mensajes del outbox en `Processed`, sin ningún intento SMTP (el host SMTP apuntaba además a un puerto cerrado como red de seguridad). Los 15 mensajes "Dead" no se tocaron.

## ADR-026 — En Calificaciones el plan es un filtro propio, no se deriva de la modalidad (corrige ADR-021) (2026-12, aclaración del cliente)

**Contexto.** ADR-021 armó cada grupo de Calificaciones como "modalidad (⇒ plan)": Virtual = Cuatrimestral, Presencial = Semestral (`CurriculumEnrollmentPolicy.PlanFor`). Eso contradice RN-05, que sigue vigente: **toda solicitud aprobada entra Cuatrimestral, cuatrimestre 1, sea cual sea su modalidad y región**. El cliente lo aclaró así (2026-12): todos los de nuevo ingreso "sea cual sea la modalidad y la región entren en plan cuatrimestral"; el plan Semestral solo existe para el alta manual de alumnos que "ya van en 4 Semestre". Con el diseño de ADR-021, un alumno Presencial de nuevo ingreso (Cuatrimestral) **no aparecía en la matriz** (solo se contaba en `excludedStudentsWithOtherPlan`), y tampoco en Promover ni en Boletas masivas. Así quedaron fuera 3 alumnos de la base local; se movieron a Semestral con RN-34 (ADR-024) bajo esa suposición equivocada — pendiente de que el cliente decida si se regresan.

**Decisión.**
- El grupo es **modalidad + región + plan + término**. `GradeGroupResolver.ResolveAsync(modality, regionId, plan, term, …)` recibe el plan explícito y solo valida que la modalidad sea Virtual o Presencial; ya no llama a `PlanFor`.
- `GetGradeMatrixQuery`, `SaveGradeMatrixCommand`, `GetGradeTemplateQuery`, `PreviewGradeImportQuery`, `PreviewPromotionQuery`, `PromoteGroupCommand` y `GetBulkReportCardsPdfQuery` llevan `StudyPlan Plan = Quarterly` (último parámetro, con default para no romper clientes que no lo mandan). Los endpoints aceptan `plan` opcional en query/cuerpo; si se omite, **Cuatrimestral** (el plan de todo nuevo ingreso).
- `ITermReportCardRepository.GetByTermAsync` filtra también por `student.plan`, para que las boletas masivas no mezclen planes.
- La plantilla Excel guarda el plan en la hoja oculta `_contexto` (fila 7) y la importación rechaza una plantilla de otro plan. Una plantilla generada antes de este cambio (sin fila 7) se interpreta con la regla vieja (Presencial = Semestral, Virtual = Cuatrimestral), que era la que la generó.
- `excludedStudentsWithOtherPlan` se reemplaza por **`studentsInOtherPlan`**: ya no es una exclusión sino un aviso ("N alumnos de esta región y término están en plan Semestral: cambia el filtro «Plan»"). Cuando no hay región (Promover "todas las regiones"), se consultan ambos planes para poder contarlo.
- Frontend: filtros en cascada **Modalidad → Región → Plan (Cuatrimestral/Semestral) → Cuatrimestre/Semestre**; la etiqueta del término sigue al plan. Plan por defecto: Cuatrimestral. El diálogo de importación y el de Promover reciben el plan. Se eliminó `planForModality` de `domain/grades.ts`.
- **RN-05 no cambia** (`AcademicState.Start` sigue dando Cuatrimestral). `CurriculumEnrollmentPolicy.PlanFor` queda sin uso en Calificaciones; la inscripción automática (RN-31) ya usaba el plan del alumno, no el de la modalidad.

**Pruebas.** `ADR_026_Plan_es_filtro_propio_Presencial_cuatrimestral_aparece_y_el_otro_plan_solo_se_avisa` (Application: matriz Presencial Cuatrimestral/Semestral y vista previa de Promover sin región) y la prueba de ida y vuelta de la plantilla Excel, que ahora verifica el plan en `_contexto`. Verificado en esta sesión: `dotnet build` sin errores, pruebas de Domain/Application/Architecture e Infrastructure (salvo la que necesita Docker), `ng build --configuration production` y `ng test`. Además, en la base local de desarrollo, 24 alumnos de prueba de nuevo ingreso (Cuatrimestral, cuatrimestre 1) aparecen en sus matrices Presencial/San Miguel, Presencial/Cuautla y Virtual.

**Consecuencias.** Los textos de ADR-021 que dicen "modalidad (⇒ plan)" y "Presenciales con plan Cuatrimestral no aparecen en la matriz" quedan reemplazados por este ADR. Si algún alumno Presencial se pasó a Semestral solo para que apareciera en la matriz, ahora puede regresarse a Cuatrimestral con `PUT /api/v1/students/{id}/plan` (RN-34), siempre que no tenga boletas congeladas. `CurriculumEnrollmentPolicy.PlanFor` sigue existiendo pero ya no decide nada en Calificaciones; quien continúe puede retirarlo si no aparece otro uso.
