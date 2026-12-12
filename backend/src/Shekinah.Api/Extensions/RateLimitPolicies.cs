namespace Shekinah.Api.Extensions;

/// <summary>
/// Names of the per-client-IP rate limiting policies registered in Program.cs (security audit
/// 2026-12). Anonymous endpoints that an attacker could hammer must use one of these.
/// </summary>
public static class RateLimitPolicies
{
    /// <summary>Login, refresh and logout: 10 requests per minute per IP (password guessing).</summary>
    public const string Auth = "auth";

    /// <summary>Public forms that write data or send email (admission request): 20 per minute per IP.</summary>
    public const string PublicForms = "public-forms";

    /// <summary>Public read-only lookups (document verification by code): 30 per minute per IP.</summary>
    public const string PublicLookup = "public-lookup";
}

/// <summary>Upload guard shared by the Excel/CSV import endpoints (security audit 2026-12).</summary>
public static class UploadLimits
{
    /// <summary>5 MB is far above any real roster or grade sheet and keeps a crafted spreadsheet
    /// (zip bomb) from being opened by ClosedXML.</summary>
    public const long MaxSpreadsheetBytes = 5 * 1024 * 1024;

    public static IResult? RejectIfInvalidSpreadsheet(IFormFile? file)
    {
        if (file is null || file.Length == 0)
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Upload.Empty", detail: "Selecciona un archivo.");
        }

        if (file.Length > MaxSpreadsheetBytes)
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Upload.TooLarge", detail: "El archivo supera el límite de 5 MB.");
        }

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (extension is not (".xlsx" or ".csv"))
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Upload.InvalidType", detail: "Solo se aceptan archivos .xlsx o .csv.");
        }

        return null;
    }
}
