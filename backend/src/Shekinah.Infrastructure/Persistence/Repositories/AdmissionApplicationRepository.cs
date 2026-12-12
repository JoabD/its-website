using MongoDB.Bson;
using MongoDB.Driver;
using Shekinah.Domain.Admissions;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Infrastructure.Persistence.Repositories;

public sealed class AdmissionApplicationRepository(MongoContext context) : IAdmissionApplicationRepository
{
    public async Task<AdmissionApplication?> GetByIdAsync(string id, CancellationToken ct)
    {
        var doc = await context.AdmissionApplications.Find(Builders<BsonDocument>.Filter.Eq("_id", ObjectId.Parse(id))).FirstOrDefaultAsync(ct);
        return doc is null ? null : ToDomain(doc);
    }

    public async Task<AdmissionApplication?> GetByFolioAsync(string folio, CancellationToken ct)
    {
        var doc = await context.AdmissionApplications.Find(Builders<BsonDocument>.Filter.Eq("folio", folio)).FirstOrDefaultAsync(ct);
        return doc is null ? null : ToDomain(doc);
    }

    public async Task<(IReadOnlyList<AdmissionApplication> Items, long TotalCount)> SearchAsync(ApplicationStatus? status, string? searchText, int page, int pageSize, CancellationToken ct, string? regionId = null)
    {
        var builder = Builders<BsonDocument>.Filter;
        var filter = builder.Empty;
        if (status is not null) filter &= builder.Eq("status", status.Value.ToString());
        if (!string.IsNullOrWhiteSpace(regionId) && ObjectId.TryParse(regionId, out var regionObjectId)) filter &= builder.Eq("requestedRegion.id", regionObjectId);
        if (!string.IsNullOrWhiteSpace(searchText)) filter &= builder.Regex("applicant.fullName", new BsonRegularExpression(System.Text.RegularExpressions.Regex.Escape(searchText.Trim()), "i"));

        var total = await context.AdmissionApplications.CountDocumentsAsync(filter, cancellationToken: ct);
        var docs = await context.AdmissionApplications.Find(filter).SortByDescending(d => d["submittedAt"])
            .Skip((page - 1) * pageSize).Limit(pageSize).ToListAsync(ct);
        return (docs.Select(ToDomain).ToList(), total);
    }

    public async Task<AdmissionApplication?> GetPendingByEmailAsync(string email, CancellationToken ct)
    {
        var builder = Builders<BsonDocument>.Filter;
        var filter = builder.Eq("status", ApplicationStatus.Pending.ToString())
            & builder.Eq("applicant.email", email.Trim().ToLowerInvariant());
        var doc = await context.AdmissionApplications.Find(filter).FirstOrDefaultAsync(ct);
        return doc is null ? null : ToDomain(doc);
    }

    public async Task AddAsync(AdmissionApplication application, CancellationToken ct) =>
        await context.AdmissionApplications.InsertOneAsync(ToBson(application), cancellationToken: ct);

    public async Task UpdateAsync(AdmissionApplication application, CancellationToken ct) =>
        await context.AdmissionApplications.ReplaceOneAsync(Builders<BsonDocument>.Filter.Eq("_id", ObjectId.Parse(application.Id)), ToBson(application), cancellationToken: ct);

    public async Task DeleteAsync(string id, CancellationToken ct) =>
        await context.AdmissionApplications.DeleteOneAsync(Builders<BsonDocument>.Filter.Eq("_id", ObjectId.Parse(id)), ct);

    public async Task<int> GetNextLegacySequenceAsync(CancellationToken ct)
    {
        var filter = Builders<BsonDocument>.Filter.Eq("_id", "admissionApplicationFolio");
        var update = Builders<BsonDocument>.Update.Inc("seq", 1);
        var options = new FindOneAndUpdateOptions<BsonDocument> { IsUpsert = true, ReturnDocument = ReturnDocument.After };
        var doc = await context.Counters.FindOneAndUpdateAsync(filter, update, options, ct);
        return doc["seq"].AsInt32;
    }

    internal static BsonDocument ToBson(AdmissionApplication app) => new()
    {
        ["_id"] = ObjectId.Parse(app.Id),
        ["folio"] = app.Folio,
        ["legacyId"] = app.LegacyId.HasValue ? app.LegacyId.Value : BsonNull.Value,
        ["applicant"] = new BsonDocument
        {
            ["fullName"] = app.Applicant.FullName.FullName,
            ["birthDate"] = app.Applicant.BirthDate is null ? BsonNull.Value : app.Applicant.BirthDate.Value.ToDateTime(TimeOnly.MinValue),
            ["maritalStatus"] = app.Applicant.MaritalStatus,
            ["email"] = app.Applicant.Email.Value,
            ["phone"] = app.Applicant.Phone.Value,
            ["address"] = app.Applicant.Address.ToBson(),
            ["church"] = app.Applicant.Church.ToBson(),
            ["education"] = app.Applicant.Education.ToBson(),
            ["theologicalBackground"] = app.Applicant.TheologicalBackground,
            ["studyPurpose"] = app.Applicant.StudyPurpose,
        },
        ["modality"] = app.ModalityChoice.Modality.ToString(),
        ["onlineReason"] = app.ModalityChoice.OnlineReason is null ? BsonNull.Value : app.ModalityChoice.OnlineReason,
        ["diplomaProgram"] = app.ModalityChoice.DiplomaProgram is null ? BsonNull.Value : app.ModalityChoice.DiplomaProgram,
        ["requestedRegion"] = new BsonDocument
        {
            ["id"] = ObjectId.Parse(app.ModalityChoice.RegionId),
            ["code"] = app.ModalityChoice.RegionCode,
            ["name"] = app.ModalityChoice.RegionName,
        },
        ["documents"] = new BsonArray(app.Documents.Select(d => new BsonDocument
        {
            ["fileId"] = d.FileId, ["fileName"] = d.FileName, ["contentType"] = d.ContentType,
            ["sizeBytes"] = d.SizeBytes, ["uploadedAt"] = d.UploadedAtUtc,
        })),
        ["status"] = app.Status.ToString(),
        ["submittedAt"] = app.SubmittedAtUtc,
        ["decision"] = app.Decision is null ? BsonNull.Value : new BsonDocument
        {
            ["decidedAt"] = app.Decision.DecidedAtUtc,
            ["decidedBy"] = app.Decision.DecidedByUserId,
            ["decidedByName"] = app.Decision.DecidedByName,
            ["reason"] = app.Decision.Reason is null ? BsonNull.Value : app.Decision.Reason,
        },
        ["createdUserId"] = app.CreatedUserId is null ? BsonNull.Value : ObjectId.Parse(app.CreatedUserId),
        ["checkedChecklistItemIds"] = new BsonArray(app.CheckedChecklistItemIds),
        ["approvedViaQuickAction"] = app.ApprovedViaQuickAction,
        ["purgeScheduledAt"] = app.PurgeScheduledAtUtc.HasValue ? app.PurgeScheduledAtUtc.Value : BsonNull.Value,
        ["version"] = 1,
        ["createdAt"] = app.SubmittedAtUtc,
        ["updatedAt"] = DateTime.UtcNow,
    };

    internal static AdmissionApplication ToDomain(BsonDocument doc)
    {
        var applicantDoc = doc["applicant"].AsBsonDocument;
        var applicant = ApplicantProfile.Create(
            PersonName.Create(applicantDoc["fullName"].AsString).Value,
            applicantDoc.TryGetValue("birthDate", out var birthDate) && !birthDate.IsBsonNull
                ? DateOnly.FromDateTime(birthDate.ToUniversalTime())
                : null,
            applicantDoc.GetValue("maritalStatus", "").AsString,
            Email.Create(applicantDoc["email"].AsString).Value,
            PhoneNumber.Create(applicantDoc["phone"].AsString).Value,
            BsonMappingExtensions.AddressFromBson(applicantDoc["address"].AsBsonDocument),
            BsonMappingExtensions.ChurchFromBson(applicantDoc["church"].AsBsonDocument),
            BsonMappingExtensions.EducationFromBson(applicantDoc["education"].AsBsonDocument),
            applicantDoc.GetValue("theologicalBackground", "").AsString,
            applicantDoc.GetValue("studyPurpose", "").AsString).Value;

        // Rehydrate (not Create): Diploma applications stored before ADR-018 have no "diplomaProgram"
        // and must keep loading instead of failing the new "program required" rule.
        var regionDoc = doc["requestedRegion"].AsBsonDocument;
        var modalityChoice = ModalityChoice.Rehydrate(
            Enum.Parse<Modality>(doc["modality"].AsString),
            regionDoc["id"].AsObjectId.ToString(), regionDoc["code"].AsInt32, regionDoc["name"].AsString,
            doc.TryGetValue("onlineReason", out var or) && !or.IsBsonNull ? or.AsString : null,
            doc.TryGetValue("diplomaProgram", out var dp) && !dp.IsBsonNull ? dp.AsString : null);

        var decisionDoc = doc.TryGetValue("decision", out var d) && !d.IsBsonNull ? d.AsBsonDocument : null;
        ApplicationDecision? decision = decisionDoc is null ? null : new ApplicationDecision(
            decisionDoc["decidedAt"].ToUniversalTime(), decisionDoc["decidedBy"].AsString, decisionDoc["decidedByName"].AsString,
            decisionDoc.TryGetValue("reason", out var r) && !r.IsBsonNull ? r.AsString : null);

        var checkedItemIds = ReadCheckedChecklistItemIds(doc);

        return AdmissionApplication.Rehydrate(
            doc["_id"].AsObjectId.ToString(), doc["folio"].AsString,
            doc.TryGetValue("legacyId", out var lid) && !lid.IsBsonNull ? lid.AsInt32 : 0,
            applicant, modalityChoice, Enum.Parse<ApplicationStatus>(doc["status"].AsString),
            doc["submittedAt"].ToUniversalTime(), decision,
            doc.TryGetValue("createdUserId", out var cu) && !cu.IsBsonNull ? cu.AsObjectId.ToString() : null,
            checkedItemIds, doc.GetValue("approvedViaQuickAction", false).AsBoolean,
            doc.TryGetValue("purgeScheduledAt", out var pa) && !pa.IsBsonNull ? pa.ToUniversalTime() : null);
    }

    /// <summary>
    /// Compatibilidad hacia atrás: documentos escritos antes del catálogo editable guardaban el
    /// checklist como 4 booleanos fijos (<c>officialId</c>, etc.) en vez de una lista de ids. Se
    /// traducen aquí a los ids "conocidos" que <c>ChecklistItemDefinitionSeed</c> usa para sembrar
    /// esos mismos 4 documentos por defecto, así el progreso ya marcado no se pierde al migrar.
    /// </summary>
    private static List<string> ReadCheckedChecklistItemIds(BsonDocument doc)
    {
        if (doc.TryGetValue("checkedChecklistItemIds", out var arr) && arr is BsonArray idsArray)
        {
            return idsArray.Select(v => v.AsString).ToList();
        }

        if (doc.TryGetValue("checklist", out var cl) && !cl.IsBsonNull && cl.IsBsonDocument)
        {
            var legacy = cl.AsBsonDocument;
            var ids = new List<string>();
            if (legacy.GetValue("officialId", false).AsBoolean) ids.Add(ChecklistItemDefinitionSeed.OfficialIdItemId);
            if (legacy.GetValue("enrollmentRequest", false).AsBoolean) ids.Add(ChecklistItemDefinitionSeed.EnrollmentRequestItemId);
            if (legacy.GetValue("pastoralRecommendation", false).AsBoolean) ids.Add(ChecklistItemDefinitionSeed.PastoralRecommendationItemId);
            if (legacy.GetValue("baptismCertificate", false).AsBoolean) ids.Add(ChecklistItemDefinitionSeed.BaptismCertificateItemId);
            return ids;
        }

        return [];
    }
}
