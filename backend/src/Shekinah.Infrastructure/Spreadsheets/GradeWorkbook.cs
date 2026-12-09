using System.Globalization;
using ClosedXML.Excel;
using Shekinah.Application.Abstractions;
using Shekinah.Domain.Common;
using Shekinah.Domain.SharedKernel;

namespace Shekinah.Infrastructure.Spreadsheets;

/// <summary>
/// ADR-021: plantilla Excel de calificaciones de un grupo (modalidad + región + cuatrimestre/semestre
/// del periodo activo). Hoja 1 "Calificaciones": MATRICULA, ALUMNO y una columna por materia,
/// prellenada con las calificaciones actuales. Hoja "_contexto" (muy oculta): periodo, modalidad,
/// región, término e ids de materias, para que el importador rechace una plantilla de otro grupo o
/// con materias distintas. Celda vacía al importar = "sin cambio".
/// </summary>
public sealed class GradeWorkbook : IGradeWorkbook
{
    internal const string DataSheetName = "Calificaciones";
    internal const string ContextSheetName = "_contexto";
    private const int FirstSubjectColumn = 3;
    private const string Marker = "SHEKINAH-GRADES-V1";

    public byte[] BuildTemplate(GradeTemplateModel model)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(DataSheetName);

        var navy = XLColor.FromArgb(26, 39, 68);
        var gold = XLColor.FromArgb(200, 162, 80);

        sheet.Cell(1, 1).Value = $"{model.TermLabel} · {ModalityLabel(model.Modality)} · {model.RegionName} · {model.PeriodName}";
        sheet.Range(1, 1, 1, FirstSubjectColumn - 1 + Math.Max(1, model.Subjects.Count)).Merge();
        sheet.Cell(1, 1).Style.Font.Bold = true;
        sheet.Cell(1, 1).Style.Font.FontColor = navy;
        sheet.Cell(1, 1).Style.Font.FontSize = 13;

        var headers = new List<string> { "MATRICULA", "ALUMNO" };
        headers.AddRange(model.Subjects.Select(s => s.Name));
        for (var i = 0; i < headers.Count; i++)
        {
            var cell = sheet.Cell(2, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = navy;
            cell.Style.Alignment.WrapText = true;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Alignment.Horizontal = i < 2 ? XLAlignmentHorizontalValues.Left : XLAlignmentHorizontalValues.Center;
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
            cell.Style.Border.BottomBorderColor = gold;
        }

        sheet.Row(2).Height = 42;

        var readonlyFill = XLColor.FromArgb(238, 240, 244);
        var row = 3;
        foreach (var student in model.Students)
        {
            sheet.Cell(row, 1).Value = student.Matricula;
            sheet.Cell(row, 2).Value = student.FullName;
            sheet.Cell(row, 1).Style.Fill.BackgroundColor = readonlyFill;
            sheet.Cell(row, 2).Style.Fill.BackgroundColor = readonlyFill;
            for (var i = 0; i < model.Subjects.Count; i++)
            {
                var cell = sheet.Cell(row, FirstSubjectColumn + i);
                var grade = i < student.Grades.Count ? student.Grades[i] : null;
                if (grade is not null)
                {
                    cell.Value = grade.Value;
                }

                cell.Style.NumberFormat.Format = "0.0";
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            }

            row++;
        }

        var lastRow = Math.Max(3, row - 1);
        if (model.Subjects.Count > 0)
        {
            var dv = sheet.Range(3, FirstSubjectColumn, lastRow, FirstSubjectColumn + model.Subjects.Count - 1).CreateDataValidation();
            dv.Decimal.Between(0, 10);
            dv.ErrorTitle = "Calificación inválida";
            dv.ErrorMessage = "La calificación debe ser un número de 0.0 a 10.0, con máximo un decimal.";
            dv.InputTitle = "Calificación";
            dv.InputMessage = "0.0 a 10.0 (un decimal). Menos de 7 se registra como 7. Vacío = sin cambio.";
        }

        sheet.Column(1).Width = 16;
        sheet.Column(2).Width = 36;
        for (var i = 0; i < model.Subjects.Count; i++)
        {
            sheet.Column(FirstSubjectColumn + i).Width = 18;
        }

        sheet.SheetView.FreezeRows(2);
        sheet.SheetView.FreezeColumns(2);

        BuildInstructionsSheet(workbook, model);
        BuildContextSheet(workbook, model);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public Result<GradeWorkbookContent> Read(Stream content, string fileName)
    {
        var invalid = Error.Validation("GradeImport.InvalidTemplate",
            "El archivo no es una plantilla de calificaciones generada por el sistema. Descarga la plantilla del grupo y vuelve a intentarlo.");

        if (!fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure<GradeWorkbookContent>(invalid);
        }

        XLWorkbook workbook;
        try
        {
            workbook = new XLWorkbook(content);
        }
        catch (Exception)
        {
            return Result.Failure<GradeWorkbookContent>(invalid);
        }

        using (workbook)
        {
            if (!workbook.TryGetWorksheet(DataSheetName, out var sheet) || !workbook.TryGetWorksheet(ContextSheetName, out var ctxSheet))
            {
                return Result.Failure<GradeWorkbookContent>(invalid);
            }

            if (ctxSheet.Cell(1, 2).GetString() != Marker)
            {
                return Result.Failure<GradeWorkbookContent>(invalid);
            }

            if (!Enum.TryParse<Modality>(ctxSheet.Cell(3, 2).GetString(), out var modality)
                || !int.TryParse(ctxSheet.Cell(5, 2).GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var term))
            {
                return Result.Failure<GradeWorkbookContent>(invalid);
            }

            var subjectIds = ctxSheet.Cell(6, 2).GetString()
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            // ADR-026: fila 7 = plan. Plantillas anteriores no la tienen ⇒ el plan que entonces se derivaba de la modalidad.
            var plan = Enum.TryParse<StudyPlan>(ctxSheet.Cell(7, 2).GetString(), out var storedPlan) && Enum.IsDefined(storedPlan)
                ? storedPlan
                : modality == Modality.Onsite ? StudyPlan.Semester : StudyPlan.Quarterly;
            var context = new GradeWorkbookContext(ctxSheet.Cell(2, 2).GetString(), modality, ctxSheet.Cell(4, 2).GetString(), term, subjectIds, plan);

            var rows = new List<GradeWorkbookRow>();
            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 2;
            for (var r = 3; r <= lastRow; r++)
            {
                var matricula = sheet.Cell(r, 1).GetString().Trim();
                var name = sheet.Cell(r, 2).GetString().Trim();
                var values = new string?[subjectIds.Length];
                var any = matricula.Length > 0 || name.Length > 0;
                for (var i = 0; i < subjectIds.Length; i++)
                {
                    values[i] = CellText(sheet.Cell(r, FirstSubjectColumn + i));
                    any |= !string.IsNullOrWhiteSpace(values[i]);
                }

                if (any)
                {
                    rows.Add(new GradeWorkbookRow(r, matricula, name, values));
                }
            }

            return Result.Success(new GradeWorkbookContent(context, rows));
        }
    }

    /// <summary>Números se devuelven en cultura invariante ("8.5"); el texto, tal cual (el caso de uso lo valida).</summary>
    private static string? CellText(IXLCell cell)
    {
        if (cell.IsEmpty())
        {
            return null;
        }

        return cell.DataType == XLDataType.Number
            ? cell.GetDouble().ToString("0.###############", CultureInfo.InvariantCulture)
            : cell.GetString();
    }

    private static void BuildContextSheet(XLWorkbook workbook, GradeTemplateModel model)
    {
        var ctx = workbook.Worksheets.Add(ContextSheetName);
        ctx.Cell(1, 1).Value = "marker";
        ctx.Cell(1, 2).Value = Marker;
        ctx.Cell(2, 1).Value = "periodId";
        ctx.Cell(2, 2).Value = model.PeriodId;
        ctx.Cell(3, 1).Value = "modality";
        ctx.Cell(3, 2).Value = model.Modality.ToString();
        ctx.Cell(4, 1).Value = "regionId";
        ctx.Cell(4, 2).Value = model.RegionId;
        ctx.Cell(5, 1).Value = "term";
        ctx.Cell(5, 2).SetValue(model.Term.ToString(CultureInfo.InvariantCulture));
        ctx.Cell(6, 1).Value = "subjectIds";
        ctx.Cell(6, 2).Value = string.Join(",", model.Subjects.Select(s => s.SubjectId));
        ctx.Cell(7, 1).Value = "plan";
        ctx.Cell(7, 2).Value = model.Plan.ToString();
        ctx.Visibility = XLWorksheetVisibility.VeryHidden;
    }

    private static void BuildInstructionsSheet(XLWorkbook workbook, GradeTemplateModel model)
    {
        var sheet = workbook.Worksheets.Add("Instrucciones");
        var row = 1;

        void Title(string text)
        {
            sheet.Cell(row, 1).Value = text;
            sheet.Cell(row, 1).Style.Font.Bold = true;
            sheet.Cell(row, 1).Style.Font.FontSize = 13;
            row += 2;
        }

        void Line(string text) => sheet.Cell(row++, 1).Value = text;

        Title($"Plantilla de calificaciones — {model.TermLabel} · {ModalityLabel(model.Modality)} · {model.RegionName} · {model.PeriodName}");
        Line("1. No cambies encabezados, orden de columnas ni las columnas MATRICULA y ALUMNO: el sistema ubica a cada alumno por su matrícula.");
        Line("2. Captura calificaciones de 0.0 a 10.0 con máximo un decimal (8, 8.5, 9.7). Se acepta punto o coma decimal.");
        Line("3. Una calificación menor a 7 se registra como 7 (el valor capturado queda solo en la bitácora interna).");
        Line("4. Celda vacía = sin cambio: no borra una calificación que ya exista en el sistema.");
        Line("5. Al subir el archivo verás una vista previa con lo que se guardará y los errores por fila; nada se guarda hasta confirmar.");
        Line("6. Esta plantilla solo sirve para este grupo y este periodo. Para otro grupo, descarga su propia plantilla.");
        row++;
        Title("Materias de este grupo");
        foreach (var subject in model.Subjects)
        {
            Line(subject.Name);
        }

        sheet.Column(1).Width = 110;
    }

    private static string ModalityLabel(Modality modality) => modality switch
    {
        Modality.Onsite => "Presencial",
        Modality.Online => "Virtual",
        Modality.Diploma => "Diplomado",
        _ => modality.ToString(),
    };
}
