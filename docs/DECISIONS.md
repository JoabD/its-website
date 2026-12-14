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
| RN-35 | Solicitud de admisión: nombre completo con nombre(s) y apellido(s), sin abreviaturas; solo letras, espacios, guiones y apóstrofos (ADR-043) | `RN_35_*` (en `Admissions/FullNameTests.cs` y `Application.UnitTests/Admissions/SubmitApplicationFullNameTests.cs`) |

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

## ADR-027 — Calificaciones: Virtual sin selector de región, matriz de solo lectura y acciones por alumno (2026-12, pedido del cliente)

**Contexto.** Pedido del cliente tras la prueba manual: "no tiene sentido que cuando el tab de Virtual esté activo tengamos un dropdown para seleccionar Región Virtual… para el presencial pues sí tiene sentido", y en cada alumno de la matriz "algunos botones muy elegantes… al estilo de Gmail que al hacer hover aparezcan las opciones: agregar calificaciones, editar alumno e incluso eliminar alumno". Después aclaró que la captura sea en un modal y que la matriz muestre "en lugar de los inputs solo los labels… si aún no tiene registrada la calificación ponle una abreviatura de que está pendiente".

**Decisión.**
- **Virtual sin región.** `GradeGroupResolver` solo exige región cuando la modalidad es Presencial; en Virtual sin región el grupo son todos los alumnos virtuales del plan y término (`GradeGroup.RegionKey` = vacío, `RegionLabel` = "Virtual"). `GetGradeMatrixQuery`, `SaveGradeMatrixCommand` (su validador exige región solo en Presencial), `GetGradeTemplateQuery` y `PreviewGradeImportQuery` aceptan `RegionId` nulo; los endpoints toman `regionId` opcional. La plantilla de Excel de Virtual guarda región vacía en `_contexto` y se nombra `Calificaciones_Cuatrimestre1_Virtual.xlsx`. Promover y Boletas masivas ya aceptaban "todas las regiones". `GradeMatrixResponse.RegionId` ahora es nullable. En el frontend, el selector de región solo aparece en Presencial.
- **Matriz de solo lectura.** `GradeMatrixComponent` ya no tiene inputs: muestra la calificación registrada, «Pend.» (atenuado, con tooltip "calificación pendiente") si no hay, los marcadores «aj.» y «NP» y el promedio del servidor. Se eliminaron los borradores por celda, el contador de cambios y la barra "Guardar cambios".
- **Acciones por renglón** (aparecen al pasar el mouse o con el foco del teclado; siempre visibles en pantallas táctiles, `@media (hover: none)`; con `title` y `aria-label`):
  - «Capturar calificaciones» → `StudentGradesDialogComponent`: un campo por materia del término filtrado, prellenado, con las mismas reglas de RN-25 (aviso "se registrará como 7.0"), promedio en vivo y "vacío = sin cambio". Guarda solo lo que cambió, por el mismo `PUT /academic/grades/matrix` que la importación.
  - «Editar alumno» → reutiliza `EditUserDrawerComponent` (Usuarios); el renglón completo se obtiene de `GET /users?role=Student&search=…` filtrando por id. Igual que en Usuarios, al guardar se le notifica por correo (en local queda en `devMailbox`, ADR-025).
  - «Eliminar alumno» → `DeleteStudentDialogComponent` (modal propio, no `window.confirm`). Como `DeleteStudentCommandHandler` exige que el alumno ya esté dado de baja y la matriz solo muestra alumnos activos, el diálogo hace explícitos los dos pasos: por defecto solo **da de baja** (reversible desde Alumnos → Reactivar); para borrar hay que marcar "Eliminarlo definitivamente… no se puede deshacer", y entonces se ejecutan en orden los comandos existentes `POST /students/{id}/status` y `DELETE /students/{id}`.
- Sin endpoints nuevos.

**Pruebas.** Backend: `ADR_027_Virtual_sin_region_lista_todos_los_virtuales_y_Presencial_sigue_exigiendo_region` (matriz, guardado y validador). Frontend: matriz de solo lectura («Pend.», marcadores, promedio), las tres acciones emiten el renglón, `canLoadGroup` (Virtual sin región), y el modal de captura (prellenado, aviso de ajuste, solo envía lo cambiado y sin región en Virtual, no guarda con valores inválidos). Verificado con `dotnet build`, las pruebas de Domain/Application/Architecture/Infrastructure (salvo la que necesita Docker), `ng build --configuration production` y `ng test`.

**Consecuencias.** La captura celda por celda tipo hoja de cálculo de ADR-021 queda reemplazada por el modal por alumno + la importación de Excel. "Eliminar" desde Calificaciones combina baja + borrado tras una confirmación explícita; si el cliente prefiere que eliminar sea solo desde Alumnos, basta con quitar la casilla del diálogo. Si alguna vez hay más de una región Virtual, la matriz las muestra juntas (la columna de región no se muestra en la matriz).

## ADR-028 — Calificaciones: «Descargar boleta» por alumno, boleta provisional y tooltips propios (2026-12, pedido del cliente)

**Contexto.** Tras probar ADR-027, el cliente pidió: "agrega una opción en los iconos que salen en el hover para descargar la boleta específica de ese alumno del cuatrimestre en cuestión", "dale más elegancia a esos botones… se ven un poco genéricos" y "agregar un tooltip en lugar de la leyenda genérica que sale". Problema de fondo: el término filtrado en Calificaciones es el que el alumno **cursa**, y su boleta oficial (`TermReportCard`, con folio y QR) solo se congela al **Promover** — momento en el que el alumno pasa al siguiente término. Así que, en el caso normal, el alumno que se ve en la matriz no tiene boleta oficial de ese término. Lo mismo le pasaba al botón «Boletas» (masivo): solo juntaba boletas congeladas, y para un grupo que aún no se promueve respondía "no hay boletas".

**Decisión.**
- **Regla por alumno:** si existe boleta congelada de ese alumno + plan + término (p. ej. captura histórica o un alumno ya promovido), se descarga la **oficial** tal cual. Si no, una **boleta provisional**: el mismo diseño (EB Garamond, membrete, bloque del alumno, tabla número/letra), con franja «PROVISIONAL — NO VÁLIDA COMO DOCUMENTO OFICIAL», marca de agua diagonal "PROVISIONAL", «Pend.» en las materias sin calificación, "promedio parcial (n de m)" truncado de las materias calificadas (RN-28), **sin folio, sin QR, sin firma**, y **no se guarda nada** (no crea `TermReportCard` ni `IssuedDocument`, así que no es verificable en /verificar — a propósito).
- Backend: `GetStudentTermReportCardPdfQuery` (Admin) → `GET /academic/students/{studentId}/report-card/pdf?term&plan`. `ProvisionalReportCardBuilder` arma los modelos con el mismo `GradeBook` que la matriz. `IAcademicDocumentPdfGenerator` gana `GenerateProvisionalReportCard` y `GenerateReportCardPages` (páginas oficiales y provisionales mezcladas); `GenerateReportCards` delega en éste.
- **«Boletas» masivas** aplica la misma regla por alumno: oficiales de las boletas congeladas del término + provisionales de quienes lo cursan hoy, ordenadas por región y nombre. Si todas son provisionales el archivo se llama `Boletas-provisionales-…`. Solo responde 404 si no hay ni alumnos ni boletas. El botón explica esto en su tooltip.
- `GradeMatrixRow.ReportCardId` (boleta congelada de ese término, o null) para que la UI diga de antemano cuál bajará: tooltip "Descargar boleta oficial…" o "…provisional… (sin folio; la oficial se emite al promover)" y un punto dorado en el icono cuando será provisional.
- **Botones del hover rediseñados:** iconos de trazo propios (SVG en línea, mismo grosor), en una "píldora" blanca flotante con borde sutil y sombra suave que aparece con un fundido + deslizamiento corto; azul marino #1a2744 con acento dorado #c8a250 al pasar el mouse; Eliminar separado por un divisor y en rojo apagado solo al pasar el mouse; anillo de foco dorado. Siguen apareciendo con el foco del teclado y siempre visibles en táctil.
- **Tooltip propio:** `shared/ui/tooltip/TooltipDirective` (`[shkTooltip]`, `tooltipPlacement`, `tooltipDelay`) en lugar de `title`: fondo azul marino, texto blanco, flecha, retraso corto, se monta en `<body>` con posición fija (no lo recorta el scroll de la matriz), se voltea si no cabe y se cierra con Escape/clic/scroll; mientras está visible enlaza `aria-describedby`. Estilos globales `.shk-tooltip` en `styles.scss`. Se usa en las acciones, en las celdas «Pend.»/«aj.»/«NP» (las celdas normales ya no muestran tooltip), en los encabezados de materia y en el botón «Boletas».

**Pruebas.** Backend: `ADR_028_Boleta_del_alumno_sin_congelar_es_provisional…`, `…con_termino_congelado_es_la_oficial_y_la_matriz_la_senala`, `…de_un_termino_que_el_alumno_no_cursa…_falla`, `ADR_028_Boletas_masivas_oficial_si_esta_congelada_y_provisional…` y, en Infrastructure, `ADR_028_PDF_boleta_provisional_y_masiva_mixta_se_generan_sin_QR`. Frontend: specs del tooltip (hover, foco, Escape, aria-describedby) y de la matriz (4 acciones, oficial vs provisional, indicador de descarga, «Pend.» con tooltip propio).

**Consecuencias.** Una boleta provisional impresa podría confundirse con la oficial si alguien recorta la franja; por eso lleva además la marca de agua de página completa y no tiene folio/QR. Si el cliente quisiera que «Boletas» masivo vuelva a ser solo oficial, basta con quitar el bloque provisional de `GetBulkReportCardsPdfQueryHandler`. `title` nativo sigue usándose en otras pantallas; migrar al tooltip propio es opcional y gradual.

## ADR-029 — Boleta descargable solo con todas las calificaciones; sin boleta provisional; rediseño de los PDF (reemplaza la parte «provisional» de ADR-028) (2026-12, pedido del cliente)

**Contexto.** Tras ver ADR-028, el cliente pidió: "quita eso de boleta provisional, si ya tiene todas las calificaciones el alumno, pues ya, se puede descargar y listo, pero si necesito que la estilices más, el PDF se ve demasiado genérico en diseño y todo." Este ADR **reemplaza** la boleta provisional de ADR-028 (franja, marca de agua, «Pend.», promedio parcial, punto dorado, nombre `Boletas-provisionales-…`). Lo demás de ADR-028 (acción por alumno, botones del hover, `TooltipDirective`) sigue vigente.

**Decisión.**
- **Regla por alumno** (`IssueStudentTermReportCardCommand`, Admin → `GET /academic/students/{studentId}/report-card/pdf?term&plan`):
  1. Si el término ya está congelado (`TermReportCard`), se devuelve esa boleta tal cual (mismo folio).
  2. Si no, y **todas** las materias del término tienen calificación, se **emite** con folio `ITS-B-…` y QR, registrada como `IssuedDocument` (verificable en /verificar, que ahora la muestra como «Boleta de calificaciones»). **No** se crea `TermReportCard`: congelar sigue siendo exclusivo de Promover (ADR-021); por eso cada descarga antes de promover genera un folio nuevo, igual que la constancia.
  3. Si faltan calificaciones → 409 `ReportCard.Incomplete` "Todavía no se puede emitir la boleta. Faltan 2 calificaciones: Pentateuco, Homilética." (o "Falta 1 calificación: …").
  4. 409 `ReportCard.NotInTerm` si no cursa ese término ni lo tiene congelado; 409 `ReportCard.StudentWithoutRegion` si le falta región/modalidad.
- **«Boletas» masivas** (`IssueBulkReportCardsCommand` → `GET /academic/report-cards/bulk/pdf`): boletas congeladas del término + emitidas para los alumnos completos; los incompletos se **omiten**. Si no queda ninguna → 409 `ReportCard.NoneComplete` con un mensaje claro (cuántos tienen pendientes), nunca un PDF vacío. `CurrentTermReportCards` (Application/Documents) arma el snapshot con el mismo `GradeGroupResolver`/ofertas que la matriz y `GradeAveragePolicy` (promedio truncado).
- Se eliminan del puerto `IAcademicDocumentPdfGenerator` los métodos provisionales; vuelve a ser `GenerateReportCard(s)`, `GenerateKardex`, `GenerateEnrollmentCertificate`.
- **Frontend:** `domain/grades.ts#reportCardStatus` aplica la misma regla con los datos de la matriz. El botón del hover queda atenuado con `aria-disabled` (no `disabled`, para que el tooltip siga funcionando) y el tooltip dice qué falta; el clic no hace nada. «Boletas» calcula de antemano quién queda fuera: si nadie está completo muestra un aviso en lugar de llamar al API; si se omitió a alguien, después de descargar avisa "Se omitieron N alumnos con calificaciones pendientes: …".
- **Rediseño de los PDF** (`AcademicDocumentPdfGenerator`, mismo lenguaje en boleta, Kardex y constancia): marco dorado doble con ornamentos en las esquinas (SVG de fondo); membrete centrado (logo, nombre en versalitas, lema en cursiva, filete dorado con rombo, título en versalitas azul marino); datos del alumno en una cuadrícula de dos columnas con filetes finos (sin cajas grises); tabla de calificaciones con filetes, calificación alineada a la derecha en cifras tabulares, calificación con letra en versalitas y marca † para NP; promedio destacado («Promedio del cuatrimestre/semestre»; en una línea si hay más de 5 materias para que la boleta quepa en una hoja); firma Vo.Bo./Director General con lugar para el sello; pie con folio, fecha de emisión, texto de verificación con URL, número de página (salvo en boletas, que son de una hoja) y QR. Kardex: términos a dos columnas y encabezado reducido en las páginas siguientes. La matrícula ya no se parte en las diagonales. RN-25 se respeta: no se imprime la marca «aj.».

**Pruebas.** Application: `ADR_029_Boleta_sin_congelar_con_todas_las_calificaciones_se_emite_con_folio_verificable`, `…pendientes_no_se_emite_y_dice_cuales_faltan`, `…con_termino_congelado_es_la_congelada…`, `…de_un_termino_que_el_alumno_no_cursa…`, `ADR_029_Boletas_masivas_incluyen_congeladas_y_completas_y_omiten_incompletas`, `…sin_ningun_alumno_completo_dan_error_claro`. Se eliminaron las pruebas provisionales de ADR-028. Frontend: `reportCardStatus`, `skippedMessage` y la matriz (disponible/no disponible, tooltip con lo que falta, clic ignorado).

**Consecuencias.** Emitir antes de promover genera un `IssuedDocument` por descarga (folios distintos para la misma boleta); si la calificación cambia después, la boleta ya impresa sigue verificando con los datos de su emisión (la verificación muestra la descripción, no recalcula). Si el cliente prefiere un folio único por alumno/término antes de promover, habría que reutilizar el último `IssuedDocument` del mismo alumno+término. Las muestras con datos ficticios están en `C:\NG\Angular\shekina-samples\` (fuera del repo).

## ADR-030 — Documentos académicos: matrícula en lugar de folio y estilo «Material» (reemplaza el diseño de ADR-029 y la tipografía de ADR-023) (2026-12, pedido del cliente)

**Contexto.** Al revisar los PDF de ADR-029 el cliente pidió: "En lugar de folio pon solo la matrícula del alumno, y por cierto la boleta tiene un estilo muy clásico, no me agrada, porque no nos movemos a un estilo Material Design, moderno y estructurado, pero elegante." También confirmó dejar "Director General" en la firma.

**Decisión.**
- **Sin folio visible.** Boleta, boletas masivas, Kardex y constancia ya no imprimen el folio: donde estaba va la **matrícula** del alumno (tarjeta del alumno y pie). El código (`ITS-B-…`, `ITS-K-…`, `ITS-C-…`) se sigue generando y guardando igual (`TermReportCard`/`IssuedDocument`), pero solo viaja **dentro del QR** (URL de /verificar); junto al QR se lee "Escanee para verificar autenticidad". Así la verificación sigue funcionando y el código no se puede teclear ni adivinar desde el papel.
- **/verificar** ya no rotula nada como "Folio" ni muestra el código: muestra documento, alumno, **matrícula**, detalle (término y periodo), fecha y validez. `VerifyDocumentResponse` gana `Matricula` (de la instantánea de la boleta congelada, o del usuario para `IssuedDocument`); `Folio` se conserva en el contrato por compatibilidad. Los mensajes dicen "código de verificación" en lugar de "folio".
- **Estilo Material** (`AcademicDocumentPdfGenerator`, mismo sistema en los cuatro documentos): barra superior azul marino a sangre con el escudo en un mosaico blanco, "Instituto Teológico Shekinah" como etiqueta dorada y el título en 21 pt; una franja dorada de 3 pt como único acento. Contenido en tarjetas (superficie #f5f6f8 o contorno #e2e5ea, radio 8, rejilla de 8 pt, sin sombras). Tarjeta del alumno con nombre y una "chip" con la matrícula destacada, y rejilla de pares etiqueta/valor (etiquetas 7.5 pt en mayúsculas espaciadas, gris). Tabla de materias tipo "data table": encabezado gris en mayúsculas, divisores finos, calificación a la derecha en cifras tabulares, "con letra" en peso ligero y "NP" como chip contorneado con su leyenda. Promedio como tarjeta de indicador azul marino (cifra grande + con letra) junto a mosaicos de "Materias" y "Escala". Firma "Vo.Bo. / Director General / Instituto Teológico Shekinah" con un círculo para el sello. Pie con matrícula, fecha de emisión, página y una tarjeta con el QR. Kardex: indicadores (promedio general, periodos, materias) y cada término como tarjeta (dos columnas) con su chip de promedio. Constancia: el texto en una tarjeta con la tabla de periodos acreditados.
- **Tipografía:** Lato (SIL OFL 1.1) en lugar de EB Garamond. Se eligió Lato porque ya viene dentro del paquete QuestPDF que usa el proyecto (no hubo que descargar nada); se embebe desde `Documents/Fonts/Lato-*.ttf` con su licencia en `Documents/Fonts/OFL-Lato.txt`. Se eliminaron los archivos de EB Garamond.
- Se omite la marca "aj." en los PDF por RN-25 (el ajuste a 7 es solo de auditoría); solo "NP" lleva chip.

**Pruebas.** `ADR_030_Verificacion_de_boleta_emitida_muestra_la_matricula_del_alumno` (Application) y la de captura histórica ahora comprueba la matrícula; spec de `VerifyDocumentComponent` (muestra la matrícula, no muestra el código ni la palabra "Folio"). Revisión visual con PNG de cada página, incluida una boleta de 8 materias que cabe en una hoja.

**Consecuencias.** Si alguien necesita citar un documento por teléfono ya no tiene el código impreso: se identifica por matrícula + tipo + fecha, o escaneando el QR. Las pantallas internas de administración (Kardex/boletas) siguen mostrando el folio como referencia interna. Si el cliente quiere Roboto/Inter en lugar de Lato, basta con poner los TTF (con licencia) en `Documents/Fonts` y cambiar `FontFamily`.

**Ajuste (mismo día, tras revisar las muestras).** El cliente aprobó el estilo y pidió quitar elementos: se eliminan los mosaicos "Materias" y "Escala" (boleta) y "Periodos"/"Materias" (Kardex); el promedio queda en una sola tarjeta alineada a la derecha con la etiqueta **"Promedio Final"** (boleta y Kardex; los chips de promedio por término del Kardex se conservan); se quita el círculo de "Sello" de la firma; y junto al QR ya no va ninguna leyenda ("Escanee para verificar…", "Validación en línea…"): el pie muestra matrícula, fecha de emisión, página y solo el QR. Las pantallas internas de administración siguen mostrando el folio.

## ADR-031 — Calificaciones: paginación de 10 alumnos por página en la matriz (2026-12, pedido del cliente)

**Contexto.** El cliente preguntó si se usaban tablas de Angular (Material) y si había paginación: "es importante mantener 10 items por página para mejor visibilidad". El proyecto no usa Angular Material ni CDK: todas las listas son tablas HTML propias con Tailwind/CSS. Solo Inscripciones paginaba (20 por página, en el servidor); Alumnos, Usuarios, Pagos, Kardex y la matriz de Calificaciones cargaban hasta 500 registros y los mostraban todos.

**Decisión.** La matriz de Calificaciones (`GradeMatrixComponent`) pagina **en el cliente** de 10 en 10 (`PAGE_SIZE = 10`): el endpoint ya devuelve un solo grupo (modalidad/región/plan/término), así que no hace falta paginar en el servidor. La página es un `linkedSignal` que vuelve a 1 cuando cambian el grupo o la búsqueda; abajo de la tabla se muestra "1–10 de 24" y los botones Anterior/Siguiente (mismo estilo píldora que Inscripciones), que se ocultan si todo cabe en una página. La descarga masiva de boletas y la promoción siguen trabajando sobre el grupo completo, no sobre la página visible.

**Pruebas.** Spec de la matriz: 10 por página con el rango, navegación, regreso a la página 1 al buscar y botones ocultos con una sola página.

**Consecuencias.** Las demás listas (Alumnos, Usuarios, Pagos, Kardex) siguen sin paginar; si el cliente quiere 10 por página en todas, conviene extraer el paginador a `shared/ui` y reutilizarlo.

## ADR-032 — Edición de alumnos sin contraseña ni correo de aviso (2026-12, pedido del cliente)

**Contexto.** El cliente vio el campo "Nueva contraseña" al editar un alumno desde Calificaciones (ADR-027) y pidió: "todo eso lo vamos a quitar, porque no ocupamos darle usuario (al menos no ahora) a los alumnos". Al revisarlo apareció además un bug: `AdminUpdateUserCommandHandler` rechazaba a los alumnos (`AdminUpdateUser.NotAStaffUser`), así que «Editar alumno» de Calificaciones nunca podía guardar.

**Decisión.** `AdminUpdateUserCommand` ahora edita también alumnos (nombre, correo, teléfono). Para un alumno: rechaza cualquier contraseña (400 `AdminUpdateUser.StudentPasswordNotAllowed`) y no envía el correo "Tu cuenta fue actualizada". Para el personal no cambia nada (contraseña opcional + correo). En `EditUserDrawerComponent` la sección de contraseña se oculta cuando el usuario es `Student` y el aviso dice "Alumno actualizado.".

**Pruebas.** `ADR_032_Editar_alumno_actualiza_sus_datos_sin_enviar_correo`, `ADR_032_A_un_alumno_no_se_le_puede_asignar_contrasena`; spec del drawer (sin sección de contraseña para alumnos, la conserva para el personal).

**Consecuencias.** Siguen activos, a la espera de que el cliente decida: la aprobación de inscripción, el alta manual y la importación de alumnos generan contraseña temporal y envían "Tus credenciales de acceso" si hay correo; el menú del alumno (Mis materias, Mi Kardex, Mi información) sigue existiendo; y en Usuarios sigue el botón "Restablecer contraseña" para alumnos. El drawer exige correo y teléfono, aunque el dominio permite alumnos sin correo.

## ADR-033 — Acceso de alumnos apagado por bandera (2026-12, decisión del cliente)

**Contexto.** Tras ADR-032 el cliente confirmó ("Sí, apágalo todo"): por ahora los alumnos no tienen usuario. Se pidió que sea reversible y que se conserven sus datos.

**Decisión.** Una sola bandera, `Features:StudentPortalEnabled` (`FeatureSettings` + `FeatureStudentPortalSettings` en Infrastructure, puerto `IStudentPortalSettings` en Application), **false por omisión**. Apagada:
- `ApproveApplication`, `CreateStudent` e `ImportStudents` siguen creando la cuenta con una contraseña aleatoria que se hashea y se descarta (nadie la conoce: credencial inutilizable sin tocar el Domain), no envían "Tus credenciales de acceso" y devuelven `TemporaryPassword = null`.
- `Login`: un alumno recibe 403 `Auth.StudentPortalDisabled` ("El acceso de alumnos no está habilitado por ahora."); se revisa después de la contraseña para no revelar qué correos son de alumnos. `RefreshToken` revoca y rechaza el de un alumno. `ResetPassword` rechaza alumnos. `AuthorizationBehavior` rechaza cualquier caso de uso con un token de alumno todavía vigente.
- Frontend: `GET /auth/features` (anónimo) alimenta `FeatureFlagsService`; `filterNavGroups` oculta Mis materias / Mi Kardex / Mi información y `studentPortalGuard` redirige esas rutas a /admin. Usuarios ya excluía a los alumnos, así que "Restablecer contraseña" no aparecía para ellos.
- No cambian: el acuse "Hemos recibido tu solicitud" al solicitante ni el aviso "Nueva solicitud de admisión" a la administración (no son credenciales); las altas de personal.

**Pruebas.** `StudentPortalDisabledTests` (9: aprobación y alta manual sin credenciales, alta con la bandera encendida sí envía, login de alumno rechazado / personal OK / alumno OK con la bandera encendida, refresh, reset y token vigente rechazados); specs `feature-flags.service.spec` (guard) y `admin-shell.nav.spec` (menú). Verificado en una copia desechable: aprobación y alta sin correo nuevo en devMailbox, login de alumno con el mensaje en pantalla, reset rechazado.

**Consecuencias.** Para reactivarlo: `Features__StudentPortalEnabled=true` y reiniciar la API (RUNBOOK). Los alumnos creados mientras estuvo apagado necesitan "Restablecer contraseña" para recibir una. La importación por Excel no tiene prueba propia (mismo patrón que el alta manual).

## ADR-034 — Sistema visual compartido del panel admin y rediseño de Alumnos (2026-12, pedido del cliente)

**Contexto.** El cliente pidió ajustar Alumnos "con filtros, usabilidad y todo ello muy similar a lo que hicimos en Calificaciones" y, de paso, "actualiza toda la UI en la seccion admin para que no se vea asi de generica" — le gustó el estilo de Calificaciones "porque se ve ordenado, limpio y facil de usar". Además, 10 elementos por página en todas las listas (ADR-031).

**Decisión.**
- Estilos globales en `frontend/src/styles/admin-ui.scss` (importado en `styles.scss`), prefijo `shk-`: encabezado de página (`shk-page-header`), barra de filtros (`shk-filterbar`), selector segmentado (`shk-segmented`), barra de conteo (`shk-action-bar`), tabla (`shk-table`: cabecera azul marino con línea dorada, renglones alternados), chips de estatus (`shk-chip is-success/is-muted/is-warning/is-danger/is-gold/is-navy`), acciones por renglón en una "píldora" que aparece al pasar el mouse (`shk-row-host`/`shk-row-actions`/`shk-row-action`, con `shkTooltip`), estado vacío (`shk-empty`), avisos (`shk-notice`), indicadores (`shk-stats`/`shk-stat`), formularios en panel (`shk-panel-title`, `shk-label`) y `shk-field` global (antes se repetía en cada componente).
- `shared/ui/paginator/`: `createPager(items, resetOn)` (linkedSignal; vuelve a la página 1 cuando cambian los filtros, no cuando se recargan los datos) y `<shk-paginator>` ("a–b de N", Anterior/Siguiente). `PAGE_SIZE = 10`.
- `shared/ui/icon/`: `<shk-icon name>` con íconos de trazo para las acciones.
- Alumnos reescrito (`students-view.ts` con filtros puros): modalidad, región (solo Presencial), plan, término, estatus y búsqueda; columnas Alumno / Modalidad·Región / Plan / Estatus; acciones Kardex, Documentos, Editar, Baja/Reactivar, Eliminar. El diálogo de eliminación (`delete-student-dialog`) acepta un alumno ya dado de baja y en ese caso solo pide la confirmación definitiva.
- Mismo sistema en Usuarios (filtro de estatus nuevo), Inscripciones (paginación del servidor ahora de 10, antes 20), Pagos (indicadores, filtro "Al corriente / Con adeudo"), Materias (tablas por cuatrimestre con el orden manual intacto), Kardex (lista paginada de alumnos en vez de un buscador sin resultados), Regiones, Documentos de inscripción, Avisos, Calendario (solo encabezado), Inicio, Mi información, Cambio de contraseña y el menú lateral/cabecera (marca dorada en la opción activa). `admin-shell`: `min-w-0` en el contenido para que las tablas no desborden en móvil.
- Sin cambios de API: los filtros nuevos son del lado del cliente. Alumnos, Usuarios, Kardex y Pagos siguen cargando hasta 500 registros y filtran en el navegador (Alumnos avisa si el total supera ese límite).

**Verificación.** `ng test`: 45/45 (nuevas pruebas de Alumnos, Usuarios, Inscripciones, Pagos y del paginador). `ng build --configuration production`: OK. Revisado en el navegador sobre una copia desechable de la base (escritorio y 375 px, sin desbordes horizontales).

**Consecuencias.** Pantallas nuevas del panel deben usar estas clases y `createPager` en lugar de estilos propios. Calificaciones conserva su CSS propio (no se migró para no arriesgar la matriz). El límite de 500 en las listas filtradas en el navegador deberá pasar a paginación del servidor si el número de alumnos crece mucho. La barra inferior de pestañas en móvil (Ionic) no se tocó.

## ADR-035 — Panel y sitio usables en celular (2026-12, pedido del cliente)

**Contexto.** Tras ADR-034 el cliente pidió: "arregla todo lo que tenga que ver con los estilos mobil, para que se vea bien y se use bien". La barra inferior (`ion-tab-bar`) se veía como una franja delgada de texto, las tablas anchas obligaban a desplazarse de lado, las acciones solo aparecían con el mouse y los tooltips parpadeaban al tocar.

**Decisión.**
- **Barra inferior propia** en `admin-shell` (`nav.tabbar`, solo `lg:hidden`): ícono + texto, 56 px de alto, marca dorada en la opción activa, área segura del iPhone (`env(safe-area-inset-bottom)`, `viewport-fit=cover` en `index.html`) y el contenido (`.shell-main`) deja espacio para no quedar debajo. Se quitaron `IonTabBar`/`IonTabButton` del shell (era su único uso de componentes Ionic; `provideIonicAngular` y `core.css` siguen). El menú lateral tiene botón de cerrar, Escape y objetivos de 44 px.
- **Listas como tarjetas** (`.shk-table.stack` en `styles/admin-ui.scss`, < 1024 px; dos columnas de tarjetas en tableta, 640–1023 px): Alumnos, Usuarios, Inscripciones, Pagos, Kardex, Regiones y Documentos. Cada dato lleva su etiqueta con `data-label`; las acciones quedan siempre visibles debajo del nombre con botones de 44 px.
- **Filtros plegables** (`shared/ui/filter-toggle`, `<shk-filter-toggle>` dentro de `.shk-filterbar.collapsible`): en celular solo se ven la búsqueda (`label.grow`, y lo marcado `.keep`, p. ej. el Mes en Pagos) y un botón «Filtros (n)». En pantallas anchas no cambia nada. Usado en Alumnos, Usuarios y Pagos.
- **Matriz de Calificaciones**: columna fija del alumno más angosta (10.5 rem) con sus acciones debajo del nombre; la matriz se desplaza de lado. Tablas que se desplazan (resumen por región en Pagos) muestran una sombra lateral (`.scroll-hint`).
- **Diálogos** (`.dialog[role=dialog|alertdialog]`) se vuelven hoja inferior con el pie de botones fijo; los paneles laterales ya eran de pantalla completa y ahora sus botones van a todo lo ancho.
- **Calendario del panel**: encabezado propio (`headerTemplate`) con el día abreviado (lun, mar, mié…) en celular y sin margen interno de la tarjeta.
- **Campos a 16 px** en celular (evita el zoom automático de iOS), para panel y sitio público.
- **Tooltips táctiles** (`TooltipDirective`): un toque ya no los muestra; una pulsación larga sí, y ese toque no ejecuta la acción. El mouse los muestra como antes.
- **Sitio público**: el botón «Ir al panel» se reduce a las iniciales en ≤ 480 px; no había desbordes en las demás páginas (los carruseles de Planes y Catálogo son intencionales).

**Verificación.** `ng test`: 49/49 (nuevas pruebas de `FilterToggleComponent` y del tooltip táctil). `ng build --configuration production`: OK. Revisado en el navegador sobre una copia desechable de la base a 360, 375, 390, 414 y 768 px, sin desbordes horizontales de página.

**Consecuencias.** Pantallas nuevas con listas deben usar `.shk-table.stack` + `data-label`, y `.collapsible` si tienen más de dos filtros. Las capturas se hicieron con emulación de navegador, no en un iPhone/Android real: conviene probar en un teléfono (área segura, teclado sobre la hoja inferior).

## ADR-036 — Rediseño del sitio público con el lenguaje visual del panel (2026-12, pedido del cliente)

**Contexto.** El sitio público seguía siendo la copia 1:1 del sitio Laravel (heros a pantalla completa con foto, menú hamburguesa en celular, clases `.contenedor/.btn/#hero/#foot` globales). Tras ADR-034/035 el panel quedó "ordenado, limpio y fácil de usar"; el cliente aprobó un rediseño del sitio público que reutiliza ese mismo lenguaje (tarjetas blancas con borde suave, chips, azul marino con filo dorado, renglones crema) y que en celular se use como una app, con barra inferior igual a la del panel.

**Decisión.**
- **Estilos**: `frontend/src/styles/public-ui.scss` (importado en `styles.scss`), prefijo `pub-`: `pub-container`, `pub-eyebrow`, botones píldora `pub-btn` (`is-gold`, `is-navy`, `is-ghost`, `is-outline-light`, `is-sm`, `is-block`; 44 px de alto), `pub-card` (radio 14 px), `pub-icon-tile`, `pub-page-header` (encabezado compacto blanco), `pub-section`, `pub-cta` (caja azul con filo dorado), `pub-pills`, `pub-scroll-row`, `pub-anchor`. Los chips son los `.shk-chip` del panel. Se eliminaron de `styles.scss` las clases portadas de Blade (`#header`, `#menu*`, `#hero`, `.btn*`, `.seccion*`, `.cta-caja`, `#foot`, `.contenedor`, `.eyebrow`): solo las usaba el sitio público.
- **Shell público** (`layouts/public-shell`): en escritorio, header blanco con línea dorada, navegación segmentada (Inicio, Planes, Materias, Calendario), «Acceder» (o «Ir al panel» con iniciales si hay sesión) e «Inscríbete». En ≤ 860 px: header compacto con botón redondo de 44 px, sin hamburguesa, y **barra inferior fija** (Inicio, Planes, Materias, Fechas, Inscríbete) con área segura; no se muestra en `/inscripcion`, que tiene su propia barra de pasos. Pie compacto: marca (ICAP A.R. — Iglesia Cristiana Apostólica Pentecostés A.R.) y correo admin@institutoteologicoshekinah.com, misión, visión y objetivo del instituto en tres columnas (apiladas en celular) y enlaces del sitio. A pedido del cliente no lleva «Verificar un documento» ni «Más datos de contacto» por ahora. `withInMemoryScrolling({ anchorScrolling: 'enabled' })` en `app.config.ts` para que los enlaces del pie (`/#conocenos`, `/#galeria`) lleven a su sección.
- **Inicio**: hero azul partido (texto + indicadores 6/28/20 | foto con tarjeta flotante de modalidades), valores, «Conócenos» con la misión dentro (texto oficial de la misión, el mismo del pie), Ofrecemos + Dirigido a, galería en mosaico (fila deslizable con *scroll-snap* en celular) y CTA final. El carrusel con flechas y `SwipeHorizontalDirective` se retiró del inicio: el desplazamiento nativo ya responde al dedo, y así el sitio público deja de importar `@ionic/angular`. El archivo de la directiva sigue en `shared/gestures/` sin uso.
- **Planes**: encabezado compacto con «Descargar tríptico» (PDF en Google Drive, pestaña nueva; renglón propio a todo lo ancho en celular), 4 indicadores, franja de progreso (6 cuatrimestres + diplomado) y tarjetas por cuatrimestre con renglones que llevan a `/programas`; diplomado en caja azul. En celular: selector fijo 1–6/Dipl. y acordeón (uno abierto a la vez, signal `openTerm`).
- **Catálogo**: búsqueda por nombre (sin acentos), filtro de etapa y «Solo con PDF» (funciones puras `groupSubjects`/`normalizeText`, con pruebas). Escritorio: tabla `shk-table` con un renglón de encabezado por cuatrimestre; celular: listas en tarjetas con botón de descarga de 44 px. Los filtros reemplazan los chips de salto y el *scroll-spy*.
- **Calendario**: lateral con mini calendario del mes (días con eventos resaltados, el próximo en azul; clic lleva al evento), filtro por región (mismos colores deterministas de antes, `regionColor`) y CTA; eventos agrupados por mes con mosaico de fecha. Celular: píldoras de región fijas, tarjeta destacada «Próximo» y tarjetas compactas. **No se hizo** la vista «Mes» ni «Agregar al calendario» (.ics): el selector «Próximos | Mes» no se muestra.
- **Inscripción**: mismo formulario reactivo, validaciones, reCAPTCHA v3 y petición. Escritorio: lateral con enlaces a las 3 secciones y «¿Qué sigue?» (carpeta de Drive); modalidad como 3 tarjetas de opción ligadas al control `modality` y, según el caso, el select de región (Presencial) o de diplomado; la sección opcional empieza plegada. Celular (`mediaQuery()` de `shared/layout/media-query.ts`): 3 pasos con barra de progreso, pasos terminados como resumen con «Editar» y barra fija «Atrás / Continuar / Enviar solicitud»; cada paso se valida antes de avanzar, y Enter en los pasos 1–2 avanza en lugar de enviar.
- **Contacto y verificación**: encabezado compacto + tarjetas. Nueva ruta `/verificar` (sin código, `noIndex`) que pide el código y navega a `/verificar/:codigo` (hoy sin enlace en el pie); `/verificar/:folio`, destino de los QR, no cambia. Correo público corregido a admin@institutoteologicoshekinah.com y asociación a «Iglesia Cristiana Apostólica Pentecostés (ICAP) A.R.» (también en el JSON-LD de `index.html`).
- SEO sin cambios: mismos `title`/`description` por ruta, mismo `index.html`, mismas rutas prerenderizadas (inicio, planes, contacto).

**Verificación.** `ng build` (producción, con prerender): OK, «Prerendered 3 static routes», sin advertencias de presupuesto (solo las de `@import` de Sass que ya existían). `ng test`: 61/61 (antes 49; nuevas pruebas de filtros del catálogo, filtro de región del calendario, pasos de la inscripción y `/verificar` sin código). Revisado en el navegador integrado a 390 px y 1280 px contra una API simulada local (datos ficticios de materias, eventos y regiones), sin desbordes horizontales; se recorrieron los 3 pasos de la inscripción en celular. **No se envió** una solicitud real (reCAPTCHA y backend no estaban disponibles).

**Consecuencias.** Páginas públicas nuevas deben usar las clases `pub-*` y `pub-page-header`. El desplazamiento suave (`scrollIntoView({ behavior: 'smooth' })`) del selector de Planes y de los enlaces del lateral no avanzó en el navegador integrado (sí con desplazamiento instantáneo): conviene confirmarlo en un teléfono real. La vista «Mes» del calendario queda pendiente si el cliente la quiere. La agrupación por día del calendario sigue usando la fecha UTC de `startAtUtc` (igual que antes): un evento después de las 6 p. m. hora de México aparece en el día siguiente; no se cambió en este rediseño.


## ADR-037 — Endurecimiento de seguridad, Kardex con formato de certificado y Diploma (2026-12, pedido del cliente)

**Contexto.** El cliente pidió: "detectame vulnerabilidades de seguridad… corrigelo", revisar SEO y `sitemap.xml`, y "agregar ya la generacion del Kardex con este formato… y de paso la opcion para generar el diploma… se generan una vez que se ha completado la formacion completa… diferenciar entre si es plan cuatrimestral o Semestral". Entregó escaneos del certificado y del diploma físicos como formato de referencia.

**Decisión — seguridad.**
- **Secretos**: la contraseña de aplicación de Gmail estaba versionada en `appsettings.json`; se vació (`EmailSettings__SenderAppPassword` va como variable de entorno, R8). **Sigue en el historial de git: hay que revocarla en Google y generar otra.** Los logs de Serilog (`backend/**/logs/`) dejaron de versionarse (`.gitignore` + `git rm --cached`). `AuthExtensions` rechaza al arrancar una `Jwt:SigningKey` de menos de 32 bytes.
- **CORS**: antes aceptaba cualquier origen con credenciales; ahora solo `Cors:AllowedOrigins` (localhost:4200 y institutoteologicoshekinah.com con y sin www; otro dominio, p. ej. el de Vercel, con `Cors__AllowedOrigins__N`), sin credenciales y exponiendo `Content-Disposition`.
- **Límite de peticiones** (`RateLimitPolicies`, por IP, 429): login/refresh/logout 10/min, formularios públicos 20/min, verificación de folio 30/min. Los limitadores anteriores existían pero no estaban conectados a ningún endpoint.
- **Sesiones**: `/auth/logout` ahora revoca el refresh token (antes seguía sirviendo); cambiar o restablecer contraseña revoca todas las sesiones del usuario (`IRefreshTokenStore.RevokeAllForUserAsync`). Login hace una verificación BCrypt ficticia cuando la matrícula no existe (evita enumerar usuarios por tiempo de respuesta).
- **Entradas**: búsquedas por texto con `Regex.Escape` (una expresión maliciosa podía colgar Mongo); archivos subidos (alumnos, pagos, calificaciones) limitados a .xlsx/.csv de 5 MB (`UploadLimits`); `LocalFileStorage` rechaza rutas con directorios.
- **Encabezados**: API con CSP `default-src 'self'; frame-ancestors 'none'`, `X-Frame-Options`, `Permissions-Policy`. Vercel (`vercel.json`) con HSTS, nosniff, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy` y una CSP mínima obligatoria (`frame-ancestors`, `object-src`, `base-uri`); la CSP completa va como **Report-Only** porque no se pudo probar el sitio prerenderizado con reCAPTCHA y fuentes en producción.

**Decisión — SEO.** Ya existían meta por ruta, Open Graph, Twitter, canonical, JSON-LD, `robots.txt`, `sitemap.xml` y `noindex` del panel. Se añadió `theme-color`, `og:locale`, `apple-touch-icon`, `og:image:alt`, `lastmod` en el sitemap (más `/programas`, `/inscripcion`, `/calendario`) y `Disallow: /verificar` en `robots.txt`.

**Decisión — documentos de fin de formación.**
- **Kardex oficial = certificado de estudios** (`StudiesCertificateAndDiplomaPdf.cs`, parcial de `AcademicDocumentPdfGenerator`): carta vertical, logo actual, marca de agua (`shekina-logo-watermark.png`, el logo al 6 %), texto de certificación con director, asociación y registro, nombre del alumno, "MODALIDAD, PLAN, GENERACIÓN", espacio para foto y firma del alumno, recuadro de materias en dos columnas agrupadas por **cuatrimestre o semestre según el plan**, promedio general, "ampara N materias de un total de M" (M = materias activas del plan, términos 1–6), lugar y fecha en palabras, dos firmas y QR verificable. Sigue sujeto a RN-30 (6 boletas congeladas o egresado).
- **Diploma** (`IssueDiplomaCommand`, `GET /kardex/{id}/diploma/pdf`, `DocumentType.Diploma`, folio `ITS-D-…`): carta horizontal en azul marino y dorado, logo actual, nombre en letra caligráfica (Great Vibes, OFL, embebida), programa, generación (`ProgramGeneration`: año de la primera boleta congelada → año de egreso), dos firmas, fecha y QR. Mismo requisito que el Kardex oficial: 409 `Diploma.ProgramNotCompleted`.
- **Datos institucionales configurables** (`Documents:Institution` → `InstitutionDocumentSettings`): programa, asociación, registro, firmantes y cargos, lugar de expedición. Se tomaron de los escaneos como valores iniciales; se cambian sin recompilar (`Documents__Institution__DirectorName`, etc.).
- Panel (Kardex y Alumnos → documentos): botón «Diploma», deshabilitado hasta que `officialKardexAvailable`.

**Verificación.** `dotnet build`: 0 advertencias, 0 errores. `dotnet test`: Domain 42/42, Application 54/54, Architecture 6/6, Api 2/2, Infrastructure 24/25 (la que falla necesita Docker/Testcontainers, no disponible en esta máquina; no relacionada). Pruebas nuevas: certificado semestral y cuatrimestral y diploma en una página, fecha en palabras, diploma bloqueado si no terminó, folio y registro del diploma, conteo de materias. Los PDF de muestra se revisaron visualmente. `ng build` de producción y `ng test` OK. **No probado contra la API en ejecución ni en el navegador**: CORS, límites de peticiones, encabezados y la CSP de Vercel.

**Consecuencias.** Revocar la contraseña de Gmail expuesta y definir `EmailSettings__SenderAppPassword` en el host. Si el frontend se sirve desde otro dominio (p. ej. `*.vercel.app`), agregarlo a `Cors__AllowedOrigins__N` o el panel dejará de funcionar. Revisar los reportes de la CSP Report-Only antes de volverla obligatoria. La foto del alumno en el certificado es un recuadro para pegarla físicamente (no hay fotos en el sistema). Firmantes y textos de los escaneos son valores iniciales: confirmar con el cliente.

## ADR-038 — Administradores por región (2026-12, pedido del cliente)

**Contexto.** "Necesitamos pulir como debe de ser la sección de Usuarios… ni Alumno ni maestro por ahora se implementaran, pero si necesito que podamos asignar la administracion de la Region 1, Region 2, etc, Virtual incluso, para que cada uno de esos solo pueda [ver] la informacion necesaria para su region."

**Decisión.**
- **Sin rol nuevo**: "Administrador regional" es `UserRole.RegionalCoordinator`, que ya exigía región y ya tenía el filtro de región en servidor (RN-09, `IRegionScopeResolver`) para Pagos, Calendario, Alumnos y Kardex. "Administrador general" es `Administrator`. Virtual es una región más (los alumnos virtuales ya tienen la región Virtual forzada), así que un administrador de Virtual se crea igual que uno de Región 1. Sin migración de datos.
- **Usuarios** solo asigna esos dos roles (`StaffRoles`, validador de `CreateUserCommand`, `UpdateUserCommand`; en el frontend `ASSIGNABLE_STAFF_ROLES`). Cuentas existentes con otro rol lo conservan hasta que se cambie. El panel de edición cambia rol y región (`PUT /users/{id}`); el correo de alta usa la etiqueta en español.
- **Regla única en servidor** (`Application/Abstractions/RegionScope.cs`): `Restrict(regionId)` devuelve la región pedida para un administrador general, la propia para un regional, y 403 `Region.OutOfScope` si un regional pide otra; `Allows(...)` para acciones sobre una entidad. `AuthorizationBehavior` rechaza (403 `Auth.RegionMissing`) a un regional cuyo token no trae región, para que nunca caiga en "sin restricción".
- **Calificaciones** (matriz, guardar, plantilla, importar, promover, boletas por alumno y masivas): `[RequireRole]` admite al regional y `GradeGroupResolver` (por donde pasan todos) lo fija a su región; las boletas masivas también filtran las congeladas por región.
- **Inscripciones**: bandeja filtrada por la región solicitada (`IAdmissionApplicationRepository.SearchAsync(..., regionId)`); detalle, checklist, aprobar y rechazar solo de su región. Borrar solicitudes y configurar el catálogo de documentos sigue siendo del administrador general (el botón de borrar se oculta).
- **Alumnos**: alta (solo en su región), baja/reactivación y edición de datos de alumnos de su región; un regional no puede editar cuentas de personal. Importación, cambio de plan, borrado, captura histórica y correcciones de boletas siguen siendo solo del administrador general.
- **Menú y rutas**: Inscripciones y Calificaciones visibles para el regional; Usuarios, Materias y Configuración no. En Calificaciones la región se preselecciona y la lista de regiones se limita a la suya (`CurrentUserDto.regionId`); el servidor lo impone de todos modos.

**Verificación.** `RegionalAdministratorScopeTests` (Application): `Restrict` para general y regional, matriz de otra región ⇒ 403 y sin región ⇒ la propia, baja de alumno de otra región ⇒ 403, token regional sin región ⇒ 403 antes del handler, alta solo de roles permitidos. `EditUserDrawerComponent`: el cambio a regional envía `{ role, regionId }` y exige región. Suites completas como en ADR-037. **No probado** con un usuario regional real contra la API en ejecución.

**Consecuencias.** `RegionalSecretary` queda sin uso en la interfaz (sus datos y el filtro siguen). Un regional de una región presencial que elige "Virtual" en Calificaciones recibe el aviso de que su región no ofrece esa modalidad (correcto, pero se puede ocultar si el cliente lo pide). Pagos y Calendario ya estaban filtrados por región; no se cambiaron. Si más adelante se reactivan profesores o alumnos con acceso, sus roles deberán volver a `StaffRoles.Assignable` de forma consciente.

## ADR-039 — Kardex oficial y Diploma: réplica exacta de los originales del cliente (reemplaza el diseño de ADR-037)

**Contexto.** Tras ver la primera versión de ADR-037, el cliente pidió: "el diploma, nada que ver con el formato que te pase eh, cuida muy bien que los formatos se vean tal cual, lo único que cambia pues son los logos". Los originales son dos escaneos a 200 dpi (certificado vertical y diploma horizontal) que se compartieron en el hilo del proyecto.

**Decisión.**
- `StudiesCertificateAndDiplomaPdf.cs` se reescribió con colocación absoluta (QuestPDF `Layers`), con cada bloque en las coordenadas medidas sobre los escaneos (1 px = 0.36 pt). La comparación se hizo superponiendo el render y el escaneo a la misma escala hasta que coincidieran texto, cortes de línea, filetes y firmas.
- **Certificado (Kardex oficial):**
  - Letra Montserrat, título, texto de certificación con "C E R T I F I C A," espaciado y periodo "DE ENERO 2023 A ENERO 2026" (`ProgramGeneration.StudyPeriod`, nuevo `StudiesCertificatePdfModel.StudyPeriod`).
  - Óvalo de foto, línea vertical y leyenda "FIRMA DEL ALUMNO" girada.
  - Recuadro redondeado "MATERIAS", con términos 1–4 a la izquierda y 5–6 a la derecha. Cada término se rotula "1ER SEMESTRE" o "1ER CUATRIMESTRE" según el plan. Solo se listan los nombres de las materias, sin calificación por materia (como el original).
  - "PROMEDIO 9.4" en gris (Arimo).
  - Leyenda "Se expide el presente CERTIFICADO que ampara N materias…" y dos firmas en negritas.
- **Diploma:**
  - Marco y panel negros (SVG con las diagonales del original), "INSTITUTO TEOLOGICO / SHEKINAH" y "DIPLOMA" en Tinos.
  - "OTORGADO A" y el cuerpo en Noticia Text; el nombre en Pinyon Script con filete dorado.
  - Firmas con filete dorado y fecha dorada "27 de Enero de 2026" (`DiplomaDate`). El sello circular que el original tiene entre las dos firmas se quitó a pedido del cliente.
- **Único cambio intencional, los logos:**
  - El escudo redondo anterior se sustituye por el logo actual: azul marino en el certificado, dorado sobre el panel del diploma (`shekina-logo-gold.png`).
  - La marca de agua del certificado es el logo actual en dorado tenue (`shekina-logo-watermark.png`, 16 %).
- **Sin QR en estos dos documentos**, porque los originales no lo tienen. El folio (`ITS-K-…`/`ITS-D-…`) se sigue registrando como `IssuedDocument`, va en los metadatos del PDF y sigue siendo verificable en `/verificar/{folio}` si se teclea.
- **Textos institucionales tal cual los originales** en `Documents:Institution` (sin acentos donde el original no los lleva). Nuevas claves `DiplomaDirectorName`/`DiplomaDirectorTitle`/`DiplomaSecondSignatoryName`/`DiplomaSecondSignatoryTitle`, porque el diploma escribe las firmas distinto ("DAVID GUTIERREZ T." / "Director"); si están vacías se usan las del certificado.
- **Fuentes nuevas embebidas**, todas SIL OFL 1.1 con licencia en `Documents/Fonts/OFL-*.txt`: Montserrat, Arimo, Tinos, Noticia Text y Pinyon Script. Se elimina Great Vibes.

**Consecuencias.**
- ✅ Verificado en esta sesión:
  - `dotnet build` sin advertencias.
  - `dotnet test`: Domain 42/42, Application 54/54, Architecture 6/6, Api 2/2 e Infrastructure 24/25. La única falla es `Generador_de_matricula_es_atomico_bajo_concurrencia`, que requiere Docker/Testcontainers, ajeno a este cambio.
  - Renders a 200 dpi comparados contra los escaneos, en semestral y cuatrimestral.
- Riesgo residual: el diseño es de posiciones fijas. Si un plan tiene muchas más materias, el recuadro reduce su contenido proporcionalmente (`ScaleToFit`) y nombres de institución mucho más largos podrían no caber. El promedio se imprime en la posición del original aunque la columna derecha crezca.
- Si el cliente quiere el QR de vuelta, se puede añadir pequeño en una esquina sin tocar lo demás.
- Ajustes posteriores pedidos por el cliente:
  - Los valores por defecto de `InstitutionDocumentSettings` son los textos y nombres exactos de los originales (director David Gutierrez Torres, Apóstol General Eli Roa Barreto, registro, localidad). `appsettings.json` los repite, así que un ambiente sin esa sección imprime lo mismo.
  - La frase "Formación Bíblica y Ministerial" (encabezado del sitio público, `<title>`/og/twitter de `index.html`, título de la ruta de inicio y subtítulo de la ficha de inscripción, la solicitud y el recibo de pago en PDF) se cambió por **"Carácter, Madurez y Pasión"**, el lema del instituto.

## ADR-040 — Alta de usuarios con correo obligatorio, contraseña temporal exigida por la API e idempotencia de admisiones

**Contexto.** El cliente preguntó cómo se da de alta un usuario, porque el formulario no pide contraseña. La revisión encontró dos huecos, y el cliente pidió corregirlos: el correo era opcional aunque el inicio de sesión es por correo, y el cambio obligatorio de la contraseña temporal (RN-24) solo lo exigía el guard de Angular. Además pidió: "checa y valida los casos en que por ejemplo, un usuario haya enviado una solicitud y vuelva a enviar otra debe decirle que tiene ya una solicitud registrada… para ser coherentes con la idempotencia".

**Decisión.**
- **Correo obligatorio** en `CreateUserCommandValidator`. El formulario ya lo exigía.
- **RN-24 en el servidor:**
  - El access token lleva el claim `pwdChange=true` mientras `Credentials.MustChangePassword` (`JwtTokenService`, Login y Refresh) y `ICurrentUser.MustChangePassword` lo expone.
  - `AuthorizationBehavior` responde 403 `Auth.PasswordChangeRequired` a todo caso de uso que no tenga `[AllowedBeforePasswordChange]`. Hoy lo tienen `GetCurrentUserQuery` y `ChangePasswordCommand`; Login, Refresh y Logout son anónimos.
  - `ChangePasswordCommand` ahora devuelve un par de tokens nuevo sin la marca y el frontend lo guarda. Antes revocaba todos los refresh tokens, incluido el de la sesión actual, y el usuario quedaba fuera a los 15 minutos.
- **Solicitud de admisión repetida:**
  - `SubmitApplicationCommandHandler` busca una solicitud `Pending` con el mismo correo (`IAdmissionApplicationRepository.GetPendingByEmailAsync`) y responde 409 `Admission.AlreadySubmitted` con un mensaje para el aspirante. Si el correo ya es de un usuario responde 409 `Admission.AlreadyRegistered`.
  - La validación ocurre antes de consumir el folio.
  - Garantía en base de datos: migración `M008_OnePendingApplicationPerEmail`, índice único parcial `ux_pending_applicant_email` (status `Pending` y correo string).
- **Aprobación repetida:** `ApproveApplicationCommandHandler` responde 409 `AdmissionApplication.AlreadyDecided` antes de generar número de matrícula. También responde 409 `AdmissionApplication.EmailInUse` si ya existe un usuario con ese correo; antes eso terminaba en un 500 por el índice único de `users`.
- **Red de seguridad:** `GlobalExceptionHandler` convierte una violación de índice único (`MongoErrors.IsDuplicateKey`) en 409 `Conflict.Duplicate` en vez de 500. Cubre dos peticiones simultáneas que pasan la validación a la vez.
- Flujos revisados que ya eran idempotentes:
  - Alta e importación de alumnos (correo + índice único).
  - Pago manual e importación de pagos (`student.id`+`monthCode` único + validación).
  - Materias (clave única).
  - Promoción, que es transaccional, reutiliza la boleta congelada si ya existía y deja a los alumnos en el término siguiente.
  - Folios de documentos (únicos).

**Consecuencias.**
- ✅ Verificado en esta sesión:
  - `dotnet build` sin advertencias (compilado a otra carpeta porque la API local de Joab tenía bloqueados los binarios).
  - `dotnet test`: Domain 42/42, Application 59/59 (5 pruebas nuevas en `IdempotencyAndTemporaryPasswordTests`), Architecture 6/6, Api 2/2 e Infrastructure 24/25. La única falla es la de concurrencia de matrícula, que necesita Docker.
  - `ng build` y `ng test` 63/63.
- No verificado contra un Mongo real: la creación del índice de M008. Si ya existen solicitudes pendientes duplicadas, la migración lo omite y deja un aviso (RUNBOOK, "Solicitudes pendientes duplicadas").
- Tras desplegar, los tokens emitidos antes no traen `pwdChange`. Un usuario que ya tenía sesión abierta con contraseña temporal no queda bloqueado por la API hasta renovar el token (máximo 15 minutos); el guard de Angular sigue aplicando.
- `AlreadyRegistered` confirma a quien conozca un correo que pertenece al Instituto. Se aceptó porque el endpoint ya tiene reCAPTCHA y límite de peticiones, y el cliente pidió el aviso explícito.
- Eventos de calendario y anuncios no tienen protección contra duplicados más allá del botón deshabilitado mientras se guarda; duplicarlos no daña datos.

## ADR-041 — El catálogo público muestra solo el plan Cuatrimestral

**Contexto.** En la sección "Materias" del sitio público aparecían materias duplicadas (por ejemplo "Pentateuco" e "Introducción a la Teología" dos veces en el Primer Cuatrimestre, 54 materias en total). `GET /catalog/curriculum` devolvía las materias de los dos planes (`StudyPlan.Quarterly` y `StudyPlan.Semester`), y `groupSubjects()` del catálogo solo filtraba por `programType` y `termNumber`. El cliente pidió: "actualmente solo debemos mostrar en el sitio publico las materias del plan Cuatrimestral que es el unico que se estara ofreciendo para nuevo Ingreso". También pidió que el selector diga "Cuatrimestre" en lugar de "Etapa".

**Decisión.**
- `GetCurriculumQuery` recibe `IncludeAllPlans` (por defecto `false`). Sin él, `GetCurriculumQueryHandler` devuelve solo materias de Diplomado o del plan `Quarterly`. Las de Diplomado siempre tienen `Plan = Quarterly` (`Subject.CreateDiploma`), pero la condición las incluye de forma explícita.
- `GET /catalog/subjects` (autenticado) envía `IncludeAllPlans: true` y sigue devolviendo los dos planes. Ninguna pantalla del frontend lo consulta hoy, pero no se cambió su contrato.
- Defensa en el frontend: `groupSubjects()` (`features/public/catalog/catalog.component.ts`) exige además `plan === 'Quarterly'` en los grupos por cuatrimestre.
- El filtro y el encabezado de la tabla del catálogo dicen "Cuatrimestre" en lugar de "Etapa". Los identificadores (`stage`, `stage-label`) se quedan igual.
- El plan Semestral existe solo para alumnos dados de alta manualmente a mitad del programa, así que no se publica.

**Consecuencias.**
- ✅ Verificado en esta sesión:
  - `dotnet build` sin advertencias (SDK 10.0.401).
  - `dotnet test`: Domain 42/42, Application 61/61 (2 pruebas nuevas `RN_20_*` en `GetCurriculumQueryHandlerTests`), Architecture 6/6, Api 2/2 e Infrastructure 24/25. La única falla es la de concurrencia de matrícula, que necesita Docker.
  - `ng test` 64/64 (un caso nuevo en `catalog.component.spec.ts`) y `ng build`.
- No verificado contra datos reales: no había API ni Mongo accesibles en esta sesión, así que no se midió el nuevo total por cuatrimestre.
- Si algún día se vuelve a ofrecer el plan Semestral a nuevo ingreso, hay que mostrar el plan como un filtro más del catálogo en lugar de quitar este filtro.

## ADR-042 — Las materias del Diplomado en "Planes" salen del catálogo de materias

**Contexto.** En la página pública de planes (`/planes`), el recuadro del Diplomado mostraba cuatro materias escritas en el código (`diplomaSubjects` en `plans.component.ts`: Eclesiología, Apocalipsis, Neumatología, Administración pastoral). El cliente pidió: "arregla eso para que se tomen las que estan guardadas en el catalogo". Las materias de Diplomado sí viven en el catálogo de materias: son `Subject` creados con `Subject.CreateDiploma` (sembrados por `DatabaseSeeder` y editables en Materias), y `GET /catalog/curriculum` ya las devuelve con `programType = 'Diploma'` (ADR-041). El catálogo fijo `DiplomaPrograms` de ADR-018 es otra cosa: la lista de diplomados que se eligen en la admisión, no sus materias.

**Decisión.**
- `PlansComponent` pide `/catalog/curriculum` y se queda con las materias `Diploma` ordenadas por `displayOrder` (función pura `diplomaSubjectNames`, con prueba en `plans.component.spec.ts`).
- `/planes` sigue en `RenderMode.Prerender` (`app.routes.server.ts`). La petición se hace solo en el navegador (`isPlatformBrowser`), para que `ng build` no dependa de que la API responda (el mismo problema de timeout que dejó `/programas` en Client). El HTML prerenderizado muestra "Cargando materias del diplomado…" y el navegador lo reemplaza con la lista.
- Si la petición falla o el catálogo no tiene materias de Diplomado, el recuadro enlaza al catálogo de materias (`/programas`) en lugar de mostrar una lista vieja.
- Las tarjetas por cuatrimestre de la misma página siguen fijas en el código; no formaban parte del pedido.

**Consecuencias.**
- ✅ Verificado en esta sesión: `ng test` 66/66 (2 casos nuevos) y `ng build` sin errores; el `planes/index.html` prerenderizado contiene el texto de carga. Backend sin cambios.
- No verificado contra la API real: no se abrió la página con datos de producción.
- Los nombres de las materias del Diplomado ya no aparecen en el HTML prerenderizado (los rastreadores sin JavaScript no los ven). Siguen visibles en el navegador y en `/programas`.
- Si se quiere quitar también la lista fija de cuatrimestres, el mismo patrón sirve, filtrando `programType === 'Quarterly'` y `plan === 'Quarterly'` como en `groupSubjects()`.

## ADR-043 — Nombre completo obligatorio (nombre y apellido) en la solicitud de admisión

**Contexto.** En el formulario público de admisión, el campo "Nombre completo" solo exigía no estar vacío (frontend) y de 3 a 200 caracteres (`PersonName.Create`). Muchos solicitantes escribían solo un nombre corto ("Dul" en lugar de "Dulce Doe"). El cliente preguntó: "podemos agregar una validación en el form de angular para evitar eso?".

**Decisión.**
- Nueva regla **RN-35**: el nombre del solicitante, tras recortar y colapsar espacios (y componer acentos, NFC), debe tener al menos dos palabras con 2 letras o más cada una (nombre y apellido). Se permiten los conectores de una letra "y"/"e" ("Pérez y Gómez"), pero no cuentan como palabra. Cada palabra cumple `^\p{L}+(?:['’-]\p{L}+)*$`: letras (acentos, ñ, ü), unidas opcionalmente por guion o apóstrofo. Puntos, dígitos y otros símbolos se rechazan, así que "Dulce P." o "J. Pérez" no pasan.
- Dominio: nueva factory `PersonName.CreateFull` (`Shekinah.Domain/SharedKernel/PersonName.cs`). Devuelve `Result.Failure` con `PersonName.InvalidCharacters` o `PersonName.Incomplete` (400). `PersonName.Create` sigue siendo la factory permisiva: la usan la rehidratación desde Mongo (`AdmissionApplicationRepository`, `UserRepository`), importaciones, el migrador, el seeder y las pantallas de administración. Así, los registros ya guardados con nombres cortos se siguen cargando. Su único cambio: colapsa cualquier espacio en blanco (tabuladores, saltos de línea) y normaliza a NFC.
- Aplicación: `SubmitApplicationCommandHandler` usa `PersonName.CreateFull`. Solo aplica a solicitudes nuevas del formulario público.
- Frontend: regla pura en `domain/person-name.ts` (`fullNameIssue`, `normalizeFullName`, `FULL_NAME_MESSAGES`) y validador `shared/forms/full-name.validator.ts` con las claves `required`, `fullNameInvalidCharacters` y `fullNameIncomplete`. El formulario muestra el mensaje correspondiente bajo el campo, añade el placeholder "Nombre(s) y apellido(s)" y envía el nombre ya normalizado.
- Mensajes: "Escribe tu nombre completo." (vacío), "El nombre solo puede tener letras, espacios, guiones o apóstrofos." y "Escribe tu nombre completo: nombre(s) y apellido(s), sin abreviaturas (ej. Dulce María Pérez)."

**Consecuencias.**
- ✅ Verificado en esta sesión: `dotnet build` sin advertencias (SDK 10 en `~/.dotnet`). `dotnet test`: Domain 59/59, Application 62/62, Architecture 6/6, Api 2/2 e Infrastructure 24/25 (la única falla es la de concurrencia de matrícula, que necesita Docker). `ng test` 73/73 y `ng build` sin errores.
- No se probó en el navegador contra la API real.
- No detecta nombres falsos con forma válida ("Asd Asd"); el objetivo es solo evitar nombres incompletos.
- Una persona con un solo nombre legal no puede enviar el formulario; tendría que darse de alta desde administración. Las altas del panel (`CreateStudent`, `CreateUser`, `ImportStudents`) siguen con `PersonName.Create`. Si el cliente quiere la misma regla ahí, basta cambiar la factory en esos handlers.
