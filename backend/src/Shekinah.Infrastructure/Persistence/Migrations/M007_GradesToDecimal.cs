using MongoDB.Bson;
using MongoDB.Driver;

namespace Shekinah.Infrastructure.Persistence.Migrations;

/// <summary>
/// ADR-021 (RN-25): las calificaciones pasan de entero a decimal (Decimal128). Por cada inscripción
/// con calificación en <c>courseOfferings</c>: (1) convierte <c>grade</c> a Decimal128; (2) si es
/// menor a 7, guarda el valor original en <c>capturedValue</c> (solo auditoría) y deja <c>grade</c>
/// en 7; (3) si no, <c>capturedValue</c> = <c>grade</c>; (4) agrega <c>notPresented: false</c> si
/// falta. Idempotente: una inscripción ya convertida (Decimal128 ≥ 7 con capturedValue) no cambia.
/// Además crea los índices de las colecciones nuevas <c>termReportCards</c> e <c>issuedDocuments</c>.
/// </summary>
public sealed class M007_GradesToDecimal : IMongoMigration
{
    private static readonly Decimal128 Floor = new(7m);

    public int Version => 7;

    public string Description => "Calificaciones a decimal (Decimal128), piso de 7 con capturedValue, notPresented, e índices de boletas/documentos.";

    public async Task UpAsync(IMongoDatabase db, CancellationToken ct)
    {
        var offerings = db.GetCollection<BsonDocument>("courseOfferings");
        var filter = Builders<BsonDocument>.Filter.Exists("enrollments.0");

        using (var cursor = await offerings.Find(filter).ToCursorAsync(ct))
        {
            while (await cursor.MoveNextAsync(ct))
            {
                foreach (var doc in cursor.Current)
                {
                    if (ConvertEnrollments(doc))
                    {
                        await offerings.ReplaceOneAsync(Builders<BsonDocument>.Filter.Eq("_id", doc["_id"]), doc, cancellationToken: ct);
                    }
                }
            }
        }

        var cards = db.GetCollection<BsonDocument>("termReportCards");
        await cards.Indexes.CreateManyAsync(
        [
            new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("folio"), new CreateIndexOptions { Unique = true, Name = "ux_folio" }),
            new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("student.id").Ascending("term"), new CreateIndexOptions { Name = "ix_student_term" }),
            new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("term").Ascending("student.modality").Ascending("student.regionId"), new CreateIndexOptions { Name = "ix_term_modality_region" }),
        ], ct);

        var issued = db.GetCollection<BsonDocument>("issuedDocuments");
        await issued.Indexes.CreateOneAsync(
            new CreateIndexModel<BsonDocument>(Builders<BsonDocument>.IndexKeys.Ascending("folio"), new CreateIndexOptions { Unique = true, Name = "ux_folio" }),
            cancellationToken: ct);
    }

    /// <summary>Convierte en sitio; devuelve true si cambió algo. Público para pruebas sin Mongo.</summary>
    public static bool ConvertEnrollments(BsonDocument offering)
    {
        if (!offering.TryGetValue("enrollments", out var enrollmentsValue) || !enrollmentsValue.IsBsonArray)
        {
            return false;
        }

        var changed = false;
        foreach (var enrollment in enrollmentsValue.AsBsonArray.OfType<BsonDocument>())
        {
            if (!enrollment.Contains("notPresented"))
            {
                enrollment["notPresented"] = false;
                changed = true;
            }

            if (!enrollment.TryGetValue("grade", out var grade) || grade.IsBsonNull)
            {
                continue;
            }

            var value = BsonMappingExtensions.ReadDecimal(grade);
            var hasCaptured = enrollment.TryGetValue("capturedValue", out var captured) && !captured.IsBsonNull;

            if (value < 7m)
            {
                enrollment["capturedValue"] = new BsonDecimal128(value);
                enrollment["grade"] = Floor;
                changed = true;
                continue;
            }

            if (grade.BsonType != BsonType.Decimal128)
            {
                enrollment["grade"] = new BsonDecimal128(value);
                changed = true;
            }

            if (!hasCaptured)
            {
                enrollment["capturedValue"] = new BsonDecimal128(value);
                changed = true;
            }
        }

        return changed;
    }
}
