using MongoDB.Bson;
using MongoDB.Driver;

namespace Shekinah.Infrastructure.Persistence.Migrations;

/// <summary>
/// ADR-040 (idempotency): at most one admission application under review ("Pending") per email.
/// SubmitApplicationCommandHandler already answers 409 <c>Admission.AlreadySubmitted</c>; this
/// partial unique index is the database-level guarantee for two submissions that race each other
/// (the loser gets a duplicate-key error, which GlobalExceptionHandler turns into a 409).
/// If the collection already holds duplicate pending applications the index cannot be built: the
/// migration then leaves it out (the application-level check still applies) — see RUNBOOK
/// "Solicitudes pendientes duplicadas" to clean them up and re-run it.
/// </summary>
public sealed class M008_OnePendingApplicationPerEmail : IMongoMigration
{
    public const string IndexName = "ux_pending_applicant_email";

    public int Version => 8;

    public string Description => "Índice único parcial: una sola solicitud pendiente por correo (idempotencia de admisiones).";

    public async Task UpAsync(IMongoDatabase db, CancellationToken ct)
    {
        var applications = db.GetCollection<BsonDocument>("admissionApplications");
        var filter = Builders<BsonDocument>.Filter;

        try
        {
            await applications.Indexes.CreateOneAsync(
                new CreateIndexModel<BsonDocument>(
                    Builders<BsonDocument>.IndexKeys.Ascending("applicant.email"),
                    new CreateIndexOptions<BsonDocument>
                    {
                        Name = IndexName,
                        Unique = true,
                        PartialFilterExpression = filter.Eq("status", "Pending") & filter.Type("applicant.email", BsonType.String),
                    }),
                cancellationToken: ct);
        }
        catch (MongoCommandException ex) when (ex.Code == 11000)
        {
            // Existing duplicates (data from before this check). Do not block start-up for this.
            System.Diagnostics.Trace.TraceWarning(
                "M008: no se creó {0}: ya hay solicitudes pendientes duplicadas por correo. {1}", IndexName, ex.Message);
        }
    }
}
