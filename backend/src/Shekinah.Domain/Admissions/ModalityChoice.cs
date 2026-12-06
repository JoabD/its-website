using Shekinah.Domain.Catalog;
using Shekinah.Domain.Common;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Domain.Admissions;

/// <summary>
/// Elección de modalidad + región derivada (RN-02, RN-03). La coherencia se valida aquí, en el
/// dominio, no en el navegador (hallazgo de auditoría #2: "el backend no valida").
/// </summary>
public sealed record ModalityChoice
{
    public Modality Modality { get; }

    public string RegionId { get; }

    public int RegionCode { get; }

    public string RegionName { get; }

    /// <summary>Motivo opcional cuando la modalidad es virtual.</summary>
    public string? OnlineReason { get; }

    /// <summary>
    /// Diplomado elegido (uno de <see cref="DiplomaPrograms.All"/>). Obligatorio para solicitudes
    /// nuevas con modalidad Diploma (RN-02, ADR-018); siempre null para otras modalidades. Puede ser
    /// null en solicitudes Diploma anteriores a ADR-018 o migradas del legado.
    /// </summary>
    public string? DiplomaProgram { get; }

    private ModalityChoice(Modality modality, string regionId, int regionCode, string regionName, string? onlineReason, string? diplomaProgram)
    {
        Modality = modality;
        RegionId = regionId;
        RegionCode = regionCode;
        RegionName = regionName;
        OnlineReason = onlineReason;
        DiplomaProgram = diplomaProgram;
    }

    /// <summary>
    /// Único factory: recibe la región ya resuelta por <c>RegionAssignmentPolicy</c> (Domain Service)
    /// para no duplicar la regla "modalidad → región" en dos sitios.
    /// </summary>
    /// <param name="diplomaProgram">RN-02 (ADR-018): obligatorio y debe existir en
    /// <see cref="DiplomaPrograms"/> cuando <paramref name="modality"/> es Diploma; se ignora en
    /// cualquier otra modalidad.</param>
    public static Result<ModalityChoice> Create(Modality modality, Region region, string? onlineReason, string? diplomaProgram = null)
    {
        if (!region.Serves(modality))
        {
            return Result.Failure<ModalityChoice>(Error.Validation(
                "ModalityChoice.RegionMismatch",
                $"La región '{region.Name}' no atiende la modalidad '{modality}'."));
        }

        string? program = null;
        if (modality == Modality.Diploma)
        {
            if (string.IsNullOrWhiteSpace(diplomaProgram))
            {
                return Result.Failure<ModalityChoice>(Error.Validation(
                    "ModalityChoice.DiplomaProgramRequired",
                    "Selecciona el diplomado al que deseas inscribirte."));
            }

            program = DiplomaPrograms.Normalize(diplomaProgram);
            if (program is null)
            {
                return Result.Failure<ModalityChoice>(Error.Validation(
                    "ModalityChoice.UnknownDiplomaProgram",
                    $"El diplomado '{diplomaProgram.Trim()}' no está disponible."));
            }
        }

        return Result.Success(new ModalityChoice(
            modality, region.Id, region.LegacyCode, region.Name,
            modality == Modality.Online && !string.IsNullOrWhiteSpace(onlineReason) ? onlineReason.Trim() : null,
            program));
    }

    /// <summary>
    /// Reconstrucción desde persistencia o desde el migrador del legado: confía en los datos ya
    /// guardados y NO vuelve a aplicar las reglas de <see cref="Create"/> (las solicitudes Diploma
    /// anteriores a ADR-018 no tienen diplomado y deben seguir cargándose).
    /// </summary>
    public static ModalityChoice Rehydrate(
        Modality modality, string regionId, int regionCode, string regionName, string? onlineReason, string? diplomaProgram) =>
        new(modality, regionId, regionCode, regionName, onlineReason,
            modality == Modality.Diploma ? diplomaProgram : null);
}
