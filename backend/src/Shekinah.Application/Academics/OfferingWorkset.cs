using Shekinah.Domain.Academics;

namespace Shekinah.Application.Academics;

/// <summary>
/// Unidad de trabajo en memoria sobre <see cref="CourseOffering"/> para los casos de uso que tocan
/// muchas ofertas a la vez (matriz, importación, promoción, sincronización — ADR-021). Garantiza una
/// sola instancia por oferta durante el caso de uso (dos copias de la misma oferta modificadas por
/// separado se pisarían al guardar, porque el repositorio reemplaza el documento completo) y escribe
/// cada oferta una sola vez al final con <see cref="SaveAsync"/>.
/// </summary>
public sealed class OfferingWorkset(ICourseOfferingRepository repository)
{
    private readonly Dictionary<string, CourseOffering> _byId = [];
    private readonly HashSet<string> _new = [];
    private readonly HashSet<string> _dirty = [];
    private readonly HashSet<(string PeriodId, string SubjectId, string RegionId)> _knownMissing = [];

    public IReadOnlyCollection<CourseOffering> Tracked => _byId.Values;

    public int CreatedCount => _new.Count;

    public void Track(IEnumerable<CourseOffering> offerings)
    {
        foreach (var offering in offerings)
        {
            _byId.TryAdd(offering.Id, offering);
        }
    }

    public async Task<CourseOffering?> FindAsync(string periodId, string subjectId, string regionId, CancellationToken ct)
    {
        var tracked = _byId.Values.FirstOrDefault(o => o.Period.Id == periodId && o.Subject.Id == subjectId && o.Region.Id == regionId);
        if (tracked is not null || _knownMissing.Contains((periodId, subjectId, regionId)))
        {
            return tracked;
        }

        var found = await repository.FindAsync(periodId, subjectId, regionId, ct);
        if (found is null)
        {
            _knownMissing.Add((periodId, subjectId, regionId));
            return null;
        }

        _byId[found.Id] = found;
        return found;
    }

    public void AddNew(CourseOffering offering)
    {
        _byId[offering.Id] = offering;
        _new.Add(offering.Id);
        _knownMissing.Remove((offering.Period.Id, offering.Subject.Id, offering.Region.Id));
    }

    public void MarkDirty(CourseOffering offering)
    {
        _byId.TryAdd(offering.Id, offering);
        if (!_new.Contains(offering.Id))
        {
            _dirty.Add(offering.Id);
        }
    }

    public async Task SaveAsync(CancellationToken ct)
    {
        foreach (var id in _new)
        {
            await repository.AddAsync(_byId[id], ct);
        }

        foreach (var id in _dirty)
        {
            await repository.UpdateAsync(_byId[id], ct);
        }

        _new.Clear();
        _dirty.Clear();
    }
}
