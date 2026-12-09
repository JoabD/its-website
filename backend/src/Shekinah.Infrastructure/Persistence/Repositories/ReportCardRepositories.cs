using MongoDB.Bson;
using MongoDB.Driver;
using Shekinah.Domain.Academics.ReportCards;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Infrastructure.Persistence.Repositories;

/// <summary>
/// RN-29 (ADR-021): colección <c>termReportCards</c>, mapeo manual (ADR-006). Índices (M007): único
/// por <c>folio</c> y compuesto por (<c>student.id</c>, <c>term</c>).
/// </summary>
public sealed class TermReportCardRepository(MongoContext context) : ITermReportCardRepository
{
    public async Task<TermReportCard?> GetByIdAsync(string id, CancellationToken ct)
    {
        if (!ObjectId.TryParse(id, out var oid)) return null;
        var doc = await context.TermReportCards.Find(Builders<BsonDocument>.Filter.Eq("_id", oid)).FirstOrDefaultAsync(ct);
        return doc is null ? null : ToDomain(doc);
    }

    public async Task<TermReportCard?> GetByFolioAsync(string folio, CancellationToken ct)
    {
        var doc = await context.TermReportCards.Find(Builders<BsonDocument>.Filter.Eq("folio", folio)).FirstOrDefaultAsync(ct);
        return doc is null ? null : ToDomain(doc);
    }

    public async Task<TermReportCard?> GetByStudentAndTermAsync(string studentId, int term, CancellationToken ct)
    {
        var filter = Builders<BsonDocument>.Filter.Eq("student.id", ObjectId.Parse(studentId)) & Builders<BsonDocument>.Filter.Eq("term", term);
        var doc = await context.TermReportCards.Find(filter).SortByDescending(d => d["createdAt"]).FirstOrDefaultAsync(ct);
        return doc is null ? null : ToDomain(doc);
    }

    public async Task<IReadOnlyList<TermReportCard>> GetByStudentAsync(string studentId, CancellationToken ct)
    {
        var docs = await context.TermReportCards.Find(Builders<BsonDocument>.Filter.Eq("student.id", ObjectId.Parse(studentId))).ToListAsync(ct);
        return docs.Select(ToDomain).ToList();
    }

    public async Task<IReadOnlyList<TermReportCard>> GetByTermAsync(int term, Modality modality, StudyPlan plan, string? regionId, CancellationToken ct)
    {
        var builder = Builders<BsonDocument>.Filter;
        var filter = builder.Eq("term", term) & builder.Eq("student.modality", modality.ToString()) & builder.Eq("student.plan", plan.ToString());
        if (!string.IsNullOrWhiteSpace(regionId) && ObjectId.TryParse(regionId, out var regionOid))
        {
            filter &= builder.Eq("student.regionId", regionOid);
        }

        var docs = await context.TermReportCards.Find(filter).ToListAsync(ct);
        return docs.Select(ToDomain).ToList();
    }

    public async Task AddAsync(TermReportCard card, CancellationToken ct) =>
        await context.TermReportCards.InsertOneAsync(ToBson(card), cancellationToken: ct);

    public async Task UpdateAsync(TermReportCard card, CancellationToken ct) =>
        await context.TermReportCards.ReplaceOneAsync(Builders<BsonDocument>.Filter.Eq("_id", ObjectId.Parse(card.Id)), ToBson(card), cancellationToken: ct);

    internal static BsonDocument ToBson(TermReportCard card) => new()
    {
        ["_id"] = ObjectId.Parse(card.Id),
        ["folio"] = card.Folio,
        ["student"] = new BsonDocument
        {
            ["id"] = ObjectId.Parse(card.Student.StudentId),
            ["enrollmentNumber"] = card.Student.EnrollmentNumber,
            ["matricula"] = card.Student.Matricula is null ? BsonNull.Value : card.Student.Matricula,
            ["fullName"] = card.Student.FullName,
            ["modality"] = card.Student.Modality is null ? BsonNull.Value : card.Student.Modality.Value.ToString(),
            ["regionId"] = card.Student.RegionId is null ? BsonNull.Value : ObjectId.Parse(card.Student.RegionId),
            ["regionName"] = card.Student.RegionName is null ? BsonNull.Value : card.Student.RegionName,
            ["plan"] = card.Student.Plan.ToString(),
        },
        // RN-33 (ADR-024): una captura histórica no tiene periodo del sistema — period.id = null y
        // period.name es la etiqueta libre que tecleó el administrador.
        ["period"] = new BsonDocument
        {
            ["id"] = string.IsNullOrEmpty(card.PeriodId) ? BsonNull.Value : ObjectId.Parse(card.PeriodId),
            ["name"] = card.PeriodName,
        },
        ["historical"] = card.IsHistorical,
        ["term"] = card.Term,
        ["lines"] = new BsonArray(card.Lines.Select(l => new BsonDocument
        {
            ["subjectId"] = ObjectId.Parse(l.SubjectId),
            ["subjectName"] = l.SubjectName,
            ["displayOrder"] = l.DisplayOrder,
            ["grade"] = new BsonDecimal128(l.Grade),
            ["notPresented"] = l.NotPresented,
            ["capturedValue"] = l.CapturedValue is null ? BsonNull.Value : new BsonDecimal128(l.CapturedValue.Value),
        })),
        ["average"] = new BsonDecimal128(card.Average),
        ["revision"] = card.Revision,
        ["corrections"] = new BsonArray(card.Corrections.Select(c => new BsonDocument
        {
            ["subjectId"] = ObjectId.Parse(c.SubjectId),
            ["subjectName"] = c.SubjectName,
            ["previousGrade"] = new BsonDecimal128(c.PreviousGrade),
            ["previousNotPresented"] = c.PreviousNotPresented,
            ["newGrade"] = new BsonDecimal128(c.NewGrade),
            ["newCapturedValue"] = new BsonDecimal128(c.NewCapturedValue),
            ["reason"] = c.Reason,
            ["correctedAt"] = c.CorrectedAtUtc,
            ["correctedBy"] = c.CorrectedByUserId,
        })),
        ["createdAt"] = card.CreatedAtUtc,
        ["createdBy"] = card.CreatedByUserId,
        ["version"] = 1,
        ["updatedAt"] = DateTime.UtcNow,
    };

    internal static TermReportCard ToDomain(BsonDocument doc)
    {
        var s = doc["student"].AsBsonDocument;
        var student = new ReportCardStudentSnapshot(
            s["id"].AsObjectId.ToString(),
            s["enrollmentNumber"].AsInt32,
            s.TryGetValue("matricula", out var m) && !m.IsBsonNull ? m.AsString : null,
            s["fullName"].AsString,
            s.TryGetValue("modality", out var mo) && !mo.IsBsonNull ? Enum.Parse<Modality>(mo.AsString) : null,
            s.TryGetValue("regionId", out var ri) && !ri.IsBsonNull ? ri.AsObjectId.ToString() : null,
            s.TryGetValue("regionName", out var rn) && !rn.IsBsonNull ? rn.AsString : null,
            Enum.Parse<StudyPlan>(s["plan"].AsString));

        var period = doc["period"].AsBsonDocument;
        var lines = doc["lines"].AsBsonArray.Select(v =>
        {
            var l = v.AsBsonDocument;
            return new ReportCardLine(
                l["subjectId"].AsObjectId.ToString(), l["subjectName"].AsString, l.GetValue("displayOrder", 0).ToInt32(),
                BsonMappingExtensions.ReadDecimal(l["grade"]), l.GetValue("notPresented", false).AsBoolean,
                l.TryGetValue("capturedValue", out var cv) && !cv.IsBsonNull ? BsonMappingExtensions.ReadDecimal(cv) : null);
        });
        var corrections = doc.TryGetValue("corrections", out var cs) && cs.IsBsonArray
            ? cs.AsBsonArray.Select(v =>
            {
                var c = v.AsBsonDocument;
                return new ReportCardCorrection(
                    c["subjectId"].AsObjectId.ToString(), c["subjectName"].AsString, BsonMappingExtensions.ReadDecimal(c["previousGrade"]),
                    c.GetValue("previousNotPresented", false).AsBoolean, BsonMappingExtensions.ReadDecimal(c["newGrade"]),
                    BsonMappingExtensions.ReadDecimal(c["newCapturedValue"]), c["reason"].AsString, c["correctedAt"].ToUniversalTime(),
                    c["correctedBy"].AsString);
            })
            : [];

        return TermReportCard.Rehydrate(
            doc["_id"].AsObjectId.ToString(), doc["folio"].AsString, student, period.TryGetValue("id", out var pid) && !pid.IsBsonNull ? pid.AsObjectId.ToString() : string.Empty, period["name"].AsString,
            doc["term"].AsInt32, lines, BsonMappingExtensions.ReadDecimal(doc["average"]), doc["createdAt"].ToUniversalTime(),
            doc["createdBy"].AsString, corrections, doc.GetValue("historical", false).AsBoolean);
    }
}

/// <summary>ADR-023: colección <c>issuedDocuments</c> (Kardex oficiales y constancias), índice único por folio (M007).</summary>
public sealed class IssuedDocumentRepository(MongoContext context) : IIssuedDocumentRepository
{
    public async Task AddAsync(IssuedDocument document, CancellationToken ct) => await context.IssuedDocuments.InsertOneAsync(new BsonDocument
    {
        ["_id"] = ObjectId.Parse(document.Id),
        ["folio"] = document.Folio,
        ["type"] = document.Type.ToString(),
        ["studentId"] = ObjectId.Parse(document.StudentId),
        ["studentName"] = document.StudentName,
        ["description"] = document.Description,
        ["issuedAt"] = document.IssuedAtUtc,
        ["issuedBy"] = document.IssuedByUserId,
    }, cancellationToken: ct);

    public async Task<IssuedDocument?> GetByFolioAsync(string folio, CancellationToken ct)
    {
        var doc = await context.IssuedDocuments.Find(Builders<BsonDocument>.Filter.Eq("folio", folio)).FirstOrDefaultAsync(ct);
        return doc is null
            ? null
            : new IssuedDocument(
                doc["_id"].AsObjectId.ToString(), doc["folio"].AsString, Enum.Parse<DocumentType>(doc["type"].AsString),
                doc["studentId"].AsObjectId.ToString(), doc["studentName"].AsString, doc["description"].AsString,
                doc["issuedAt"].ToUniversalTime(), doc["issuedBy"].AsString);
    }
}
