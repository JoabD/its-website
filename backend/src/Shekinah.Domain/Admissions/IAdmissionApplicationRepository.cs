using Shekinah.Domain.SharedKernel;

namespace Shekinah.Domain.Admissions;

public interface IAdmissionApplicationRepository
{
    Task<AdmissionApplication?> GetByIdAsync(string id, CancellationToken ct);

    Task<AdmissionApplication?> GetByFolioAsync(string folio, CancellationToken ct);

    Task<(IReadOnlyList<AdmissionApplication> Items, long TotalCount)> SearchAsync(
        ApplicationStatus? status, string? searchText, int page, int pageSize, CancellationToken ct, string? regionId = null);

    /// <summary>ADR-040: the applicant's application still under review, if any (one per email).</summary>
    Task<AdmissionApplication?> GetPendingByEmailAsync(string email, CancellationToken ct);

    Task AddAsync(AdmissionApplication application, CancellationToken ct);

    Task UpdateAsync(AdmissionApplication application, CancellationToken ct);

    Task DeleteAsync(string id, CancellationToken ct);

    Task<int> GetNextLegacySequenceAsync(CancellationToken ct);
}
