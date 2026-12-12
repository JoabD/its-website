using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Scalar.AspNetCore;
using Serilog;
using Shekinah.Api.Endpoints;
using Shekinah.Api.Extensions;
using Shekinah.Api.Middleware;
using Shekinah.Application;
using Shekinah.Infrastructure;
using Shekinah.Infrastructure.Persistence;
using Shekinah.Infrastructure.Persistence.Migrations;
using Shekinah.Infrastructure.Seeding;

var builder = WebApplication.CreateBuilder(args);

// --- Serilog: logs estructurados a consola + archivo con correlationId (spec técnico §11) ---
builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File("logs/shekinah-api-.log", rollingInterval: RollingInterval.Day));

// --- Composition root (spec técnico §4-D) ---
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddShekinahAuth(builder.Configuration);

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services.AddOpenApi();

// BUG REAL encontrado en producción: sin este converter, System.Text.Json serializa todo enum
// (UserRole, Modality, ApplicationStatusDto, etc.) como su valor numérico subyacente (0, 1, 2…)
// en vez de su nombre. El frontend entero está escrito asumiendo strings — comparaciones como
// auth.role() === 'Administrator', los array de roles del menú/rutas (roleGuard(['Administrator'])),
// el filtro por modalidad, etc. — así que cualquier usuario que iniciaba sesión recibía su rol como
// un número, todas esas comparaciones fallaban en silencio, y el panel se veía vacío (el menú
// lateral solo mostraba los ítems SIN restricción de rol, como Avisos, y el dashboard no mostraba
// ningún atajo). Esto probablemente explica el reporte "ya inicié sesión... y no veo nada de nada".
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

// Security audit 2026-12: CORS used to reflect ANY origin with credentials. The API authenticates
// with a Bearer token (no cookies), so credentials are not needed, and only the configured origins
// (Cors:AllowedOrigins, overridable with Cors__AllowedOrigins__N in the host) may call it.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddPolicy("Frontend", policy => policy
    .WithOrigins(allowedOrigins)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .WithExposedHeaders("Content-Disposition")));

// Security audit 2026-12: the "login"/"public-forms" limiters existed but were never attached to
// any endpoint, and as plain fixed windows they would have been shared by every client. Now they
// are partitioned per client IP and attached in the endpoint mappings (RateLimitPolicies).
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(RateLimitPolicies.Auth, context => PerClientIp(context, permitLimit: 10));
    options.AddPolicy(RateLimitPolicies.PublicForms, context => PerClientIp(context, permitLimit: 20));
    options.AddPolicy(RateLimitPolicies.PublicLookup, context => PerClientIp(context, permitLimit: 30));

    static RateLimitPartition<string> PerClientIp(HttpContext context, int permitLimit) =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permitLimit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
});

builder.Services.AddHealthChecks()
    .AddMongoDb(name: "mongodb", tags: ["ready"]);

var app = builder.Build();

// --- Migraciones + seed al arrancar (docker compose up levanta el sistema sembrado, DoD §8) ---
using (var scope = app.Services.CreateScope())
{
    var runner = scope.ServiceProvider.GetRequiredService<MigrationRunner>();
    await runner.RunAsync(CancellationToken.None);

    var seeder = scope.ServiceProvider.GetRequiredService<DatabaseSeeder>();
    await seeder.SeedAsync(CancellationToken.None);
}

// ADR-025: una sola línea clara de cómo saldrán los correos (SMTP real o captura en devMailbox).
var emailTransport = app.Services.GetRequiredService<Shekinah.Infrastructure.Outbox.IEmailTransport>();
app.Logger.LogInformation(
    emailTransport.Mode == Shekinah.Infrastructure.Outbox.EmailDeliveryMode.MongoCapture
        ? "Correo: modo {Mode} — los correos NO se envían; se guardan en la colección devMailbox."
        : "Correo: modo {Mode} — los correos se envían por SMTP.",
    emailTransport.Mode);

app.UseExceptionHandler();

// Cabeceras de seguridad (spec técnico §11: CSP, HSTS, X-Content-Type-Options, Referrer-Policy).
app.Use(async (context, next) =>
{
    context.Response.Headers.Append("X-Content-Type-Options", "nosniff");
    context.Response.Headers.Append("Referrer-Policy", "strict-origin-when-cross-origin");
    // Security audit 2026-12: the API only serves JSON and PDFs, so nothing may frame it.
    context.Response.Headers.Append("Content-Security-Policy", "default-src 'self'; frame-ancestors 'none'");
    context.Response.Headers.Append("X-Frame-Options", "DENY");
    context.Response.Headers.Append("Permissions-Policy", "camera=(), microphone=(), geolocation=()");
    await next();
});

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference(); // Scalar UI en /scalar
}

app.UseCors("Frontend");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapAdmissionsEndpoints();
app.MapCatalogEndpoints();
app.MapAcademicEndpoints();
app.MapStudentEndpoints();
app.MapUsersEndpoints();
app.MapPaymentsEndpoints();
app.MapAnnouncementsEndpoints();
app.MapCalendarEndpoints();
app.MapKardexEndpoints();
app.MapOperationEndpoints();

app.Run();

// Necesario para que Shekinah.Api.FunctionalTests pueda usar WebApplicationFactory<Program>.
public partial class Program;
