using Shekinah.Domain.Common;
using Shekinah.Domain.SharedKernel;
using Shouldly;
using Xunit;

namespace Shekinah.Domain.UnitTests.Admissions;

/// <summary>RN-35 (ADR-043): the admission form asks for the applicant's full name.</summary>
public class FullNameTests
{
    [Theory(DisplayName = "RN_35_Nombre_completo_exige_nombre_y_apellido_sin_abreviaturas")]
    [InlineData("Dul")]
    [InlineData("Dulce")]
    [InlineData("  Dulce   ")]
    [InlineData("Dulce P")]
    [InlineData("J Pérez")]
    [InlineData("Dulce y")]
    public void RN_35_Rechaza_nombre_incompleto(string fullName)
    {
        var result = PersonName.CreateFull(fullName);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBeOneOf("PersonName.Incomplete", "PersonName.Length");
        result.Error.Type.ShouldBe(ErrorType.Validation);
    }

    [Theory(DisplayName = "RN_35_Nombre_completo_solo_admite_letras_espacios_guiones_y_apostrofos")]
    [InlineData("Dulce P. Pérez")]
    [InlineData("Dulce María 2")]
    [InlineData("Dulce_Pérez Gómez")]
    [InlineData("Dulce @Pérez")]
    public void RN_35_Rechaza_caracteres_no_permitidos(string fullName)
    {
        var result = PersonName.CreateFull(fullName);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("PersonName.InvalidCharacters");
    }

    [Theory(DisplayName = "RN_35_Nombre_completo_valido_se_normaliza")]
    [InlineData("Dulce Doe", "Dulce Doe")]
    [InlineData("  Dulce   María  Pérez ", "Dulce María Pérez")]
    [InlineData("José Ñúñez Güémez", "José Ñúñez Güémez")]
    [InlineData("Ana-María O'Connor", "Ana-María O'Connor")]
    [InlineData("María de la Luz Pérez y Gómez", "María de la Luz Pérez y Gómez")]
    [InlineData("Li Wu", "Li Wu")]
    public void RN_35_Acepta_nombre_completo(string fullName, string expected)
    {
        var result = PersonName.CreateFull(fullName);

        result.IsSuccess.ShouldBeTrue();
        result.Value.FullName.ShouldBe(expected);
    }

    [Fact(DisplayName = "RN_35_Registros_existentes_con_nombre_corto_se_siguen_cargando")]
    public void RN_35_Create_sigue_aceptando_nombres_cortos_guardados()
    {
        PersonName.Create("Dul").IsSuccess.ShouldBeTrue();
    }
}
