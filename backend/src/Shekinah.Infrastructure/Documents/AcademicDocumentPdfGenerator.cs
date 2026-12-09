using System.Globalization;
using QRCoder;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Shekinah.Application.Abstractions;

namespace Shekinah.Infrastructure.Documents;

/// <summary>
/// ADR-021/ADR-023: boleta, boletas masivas, Kardex oficial y constancia de estudios. Tamaño carta,
/// EB Garamond (OFL, embebida), filetes dorados #c8a250 sobre azul marino #1a2744, calificación en
/// número y letra, notas marginales (RN-27 "no presentó", revisiones RN-29), folio, fecha de
/// emisión, bloque de firma "Vo.Bo." y QR a la página pública de verificación del folio.
/// Nunca imprime el valor capturado original (RN-25: solo auditoría).
/// </summary>
public sealed class AcademicDocumentPdfGenerator : IAcademicDocumentPdfGenerator
{
    internal const string FontFamily = "EB Garamond";
    private const string NotPresentedNote = "El alumno no presentó esta materia.";

    private static readonly Color Navy = Color.FromHex("#1a2744");
    private static readonly Color Gold = Color.FromHex("#c8a250");
    private static readonly Color Ink = Color.FromHex("#2b2b2b");
    private static readonly Color Muted = Color.FromHex("#6b6f7a");
    private static readonly Color Paper = Color.FromHex("#fbf8f1");
    private static readonly byte[] LogoBytes = LoadResource("shekina-logo.png");

    private static readonly string[] MonthNames =
        ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    private static readonly string[] DigitWords = ["cero", "uno", "dos", "tres", "cuatro", "cinco", "seis", "siete", "ocho", "nueve", "diez"];

    private readonly string _verificationBaseUrl;

    static AcademicDocumentPdfGenerator()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var assembly = typeof(AcademicDocumentPdfGenerator).Assembly;
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            FontManager.RegisterFont(stream);
        }
    }

    public AcademicDocumentPdfGenerator(string verificationBaseUrl) =>
        _verificationBaseUrl = verificationBaseUrl.TrimEnd('/');

    public byte[] GenerateReportCard(ReportCardPdfModel model) => GenerateReportCards([model]);

    public byte[] GenerateReportCards(IReadOnlyList<ReportCardPdfModel> models) =>
        Document.Create(container =>
        {
            foreach (var model in models)
            {
                container.Page(page =>
                {
                    SetupPage(page);
                    page.Header().Element(c => Letterhead(c, "Boleta de calificaciones", model.Folio, model.IssuedAtUtc));
                    page.Content().Element(c => ReportCardBody(c, model));
                    page.Footer().Element(c => Footer(c, model.Folio, model.IssuedAtUtc, showPageNumbers: false));
                });
            }
        }).WithMetadata(Metadata("Boleta de calificaciones")).GeneratePdf();

    public byte[] GenerateKardex(KardexPdfModel model) =>
        Document.Create(container => container.Page(page =>
        {
            SetupPage(page);
            page.Header().Element(c => Letterhead(c, "Kardex oficial", model.Folio, model.IssuedAtUtc));
            page.Content().Element(c => KardexBody(c, model));
            page.Footer().Element(c => Footer(c, model.Folio, model.IssuedAtUtc, showPageNumbers: true));
        })).WithMetadata(Metadata("Kardex oficial")).GeneratePdf();

    public byte[] GenerateEnrollmentCertificate(EnrollmentCertificatePdfModel model) =>
        Document.Create(container => container.Page(page =>
        {
            SetupPage(page);
            page.Header().Element(c => Letterhead(c, "Constancia de estudios", model.Folio, model.IssuedAtUtc));
            page.Content().Element(c => CertificateBody(c, model));
            page.Footer().Element(c => Footer(c, model.Folio, model.IssuedAtUtc, showPageNumbers: true));
        })).WithMetadata(Metadata("Constancia de estudios")).GeneratePdf();

    // ------------------------------------------------------------------------------------------
    // Layout común
    // ------------------------------------------------------------------------------------------

    private static DocumentMetadata Metadata(string title) => new()
    {
        Title = title,
        Author = "Instituto Teológico Shekinah",
        Creator = "Shekinah ITS",
    };

    private static void SetupPage(PageDescriptor page)
    {
        page.Size(PageSizes.Letter);
        page.MarginVertical(40);
        page.MarginHorizontal(50);
        page.PageColor(Colors.White);
        page.DefaultTextStyle(x => x.FontFamily(FontFamily).FontSize(11).FontColor(Ink).LineHeight(1.15f));
    }

    private static void Letterhead(IContainer container, string title, string folio, DateTime issuedAtUtc) =>
        container.Column(col =>
        {
            col.Item().Row(row =>
            {
                row.ConstantItem(62).Height(62).Image(LogoBytes).FitArea();
                row.ConstantItem(14);
                row.RelativeItem().AlignMiddle().Column(name =>
                {
                    name.Item().Text("INSTITUTO TEOLÓGICO SHEKINAH").FontSize(17).SemiBold().FontColor(Navy).LetterSpacing(0.06f);
                    name.Item().Text("Formación Bíblica y Ministerial").FontSize(10.5f).Italic().FontColor(Muted);
                });
                row.ConstantItem(150).AlignRight().AlignMiddle().Column(meta =>
                {
                    meta.Item().AlignRight().Text("FOLIO").FontSize(7.5f).FontColor(Muted).LetterSpacing(0.15f);
                    meta.Item().AlignRight().Text(folio).FontSize(10.5f).SemiBold().FontColor(Navy);
                    meta.Item().PaddingTop(3).AlignRight().Text("FECHA DE EMISIÓN").FontSize(7.5f).FontColor(Muted).LetterSpacing(0.15f);
                    meta.Item().AlignRight().Text(LongDate(issuedAtUtc)).FontSize(10);
                });
            });
            col.Item().PaddingTop(10).LineHorizontal(1.6f).LineColor(Gold);
            col.Item().PaddingTop(1.5f).LineHorizontal(0.5f).LineColor(Gold);
            col.Item().PaddingTop(10).AlignCenter().Text(title.ToUpperInvariant()).FontSize(14.5f).SemiBold().FontColor(Navy).LetterSpacing(0.18f);
        });

    private void Footer(IContainer container, string folio, DateTime issuedAtUtc, bool showPageNumbers) =>
        container.Column(col =>
        {
            col.Item().LineHorizontal(0.5f).LineColor(Gold);
            col.Item().PaddingTop(6).Row(row =>
            {
                row.ConstantItem(58).Height(58).Image(QrPng(VerificationUrl(folio))).FitArea();
                row.ConstantItem(10);
                row.RelativeItem().AlignMiddle().Column(text =>
                {
                    text.Item().Text("Verifique la autenticidad de este documento escaneando el código QR o en:").FontSize(8).FontColor(Muted);
                    text.Item().Text(VerificationUrl(folio)).FontSize(8).FontColor(Navy);
                    text.Item().Text($"Folio {folio} · Emitido el {LongDate(issuedAtUtc)}").FontSize(8).FontColor(Muted);
                });
                if (showPageNumbers)
                {
                    row.ConstantItem(70).AlignRight().AlignBottom().Text(t =>
                    {
                        t.DefaultTextStyle(x => x.FontSize(8).FontColor(Muted));
                        t.Span("Página ");
                        t.CurrentPageNumber();
                        t.Span(" de ");
                        t.TotalPages();
                    });
                }
            });
        });

    private static void StudentBlock(IContainer container, AcademicPdfStudent student, params (string Label, string Value)[] extra) =>
        container.Background(Paper).BorderLeft(2.5f).BorderColor(Gold).PaddingVertical(9).PaddingHorizontal(12).Column(col =>
        {
            col.Item().Text(student.FullName).FontSize(14).SemiBold().FontColor(Navy);
            col.Item().PaddingTop(5).Table(table =>
            {
                table.ColumnsDefinition(c =>
                {
                    c.RelativeColumn();
                    c.RelativeColumn();
                    c.RelativeColumn();
                });

                var fields = new List<(string Label, string Value)>
                {
                    ("Matrícula", student.Matricula ?? student.EnrollmentNumber.ToString(CultureInfo.InvariantCulture)),
                    ("Modalidad", student.ModalityLabel),
                    ("Región", student.RegionName ?? "—"),
                    ("Plan de estudios", student.PlanLabel),
                };
                fields.AddRange(extra);
                foreach (var (label, value) in fields)
                {
                    table.Cell().PaddingBottom(4).Column(f =>
                    {
                        f.Item().Text(label.ToUpperInvariant()).FontSize(7.5f).FontColor(Muted).LetterSpacing(0.12f);
                        f.Item().Text(value).FontSize(10.5f);
                    });
                }
            });
        });

    /// <summary>Tabla de materias: #, materia, calificación (número), en letra; "*" marginal si no presentó.</summary>
    private static void GradesTable(IContainer container, IReadOnlyList<AcademicPdfLine> lines, decimal? average, string averageLabel) =>
        container.Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.ConstantColumn(26);
                c.RelativeColumn(5);
                c.ConstantColumn(62);
                c.RelativeColumn(2.6f);
                c.ConstantColumn(18);
            });

            table.Header(h =>
            {
                static IContainer Head(IContainer c) => c.Background(Navy).PaddingVertical(5).PaddingHorizontal(6);
                h.Cell().Element(Head).Text("#").FontSize(8.5f).FontColor(Colors.White).SemiBold();
                h.Cell().Element(Head).Text("ASIGNATURA").FontSize(8.5f).FontColor(Colors.White).SemiBold().LetterSpacing(0.1f);
                h.Cell().Element(Head).AlignCenter().Text("CALIF.").FontSize(8.5f).FontColor(Colors.White).SemiBold().LetterSpacing(0.1f);
                h.Cell().Element(Head).Text("CON LETRA").FontSize(8.5f).FontColor(Colors.White).SemiBold().LetterSpacing(0.1f);
                h.Cell().Element(Head).Text(string.Empty);
            });

            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                var bg = i % 2 == 0 ? Colors.White : Paper;
                IContainer Cell(IContainer c) => c.Background(bg).BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(5).PaddingHorizontal(6);
                table.Cell().Element(Cell).Text((i + 1).ToString(CultureInfo.InvariantCulture)).FontColor(Muted).FontSize(10);
                table.Cell().Element(Cell).Text(line.SubjectName);
                table.Cell().Element(Cell).AlignCenter().Text(FormatGrade(line.Grade)).SemiBold().FontColor(Navy);
                table.Cell().Element(Cell).Text(GradeInWords(line.Grade)).Italic().FontSize(10);
                table.Cell().Background(bg).BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(5).AlignCenter().Text(line.NotPresented ? "*" : string.Empty).FontColor(Gold).SemiBold();
            }

            if (average is not null)
            {
                IContainer Total(IContainer c) => c.BorderTop(1.2f).BorderColor(Gold).PaddingVertical(6).PaddingHorizontal(6);
                table.Cell().ColumnSpan(2).Element(Total).AlignRight().Text(averageLabel.ToUpperInvariant()).FontSize(9).SemiBold().LetterSpacing(0.12f).FontColor(Navy);
                table.Cell().Element(Total).AlignCenter().Text(FormatGrade(average.Value)).FontSize(12).SemiBold().FontColor(Navy);
                table.Cell().ColumnSpan(2).Element(Total).Text(GradeInWords(average.Value)).Italic().FontSize(10);
            }
        });

    private static void Notes(IContainer container, IEnumerable<string> notes)
    {
        var list = notes.ToList();
        if (list.Count == 0)
        {
            return;
        }

        container.Column(col =>
        {
            col.Item().Text("NOTAS").FontSize(8).SemiBold().FontColor(Muted).LetterSpacing(0.15f);
            foreach (var note in list)
            {
                col.Item().PaddingTop(2).Text(note).FontSize(9).Italic().FontColor(Ink);
            }
        });
    }

    private static void SignatureBlock(IContainer container) =>
        container.PaddingTop(28).AlignCenter().Width(240).Column(col =>
        {
            col.Item().AlignCenter().Text("Vo.Bo.").FontSize(10).Italic().FontColor(Muted);
            col.Item().PaddingTop(34).LineHorizontal(0.8f).LineColor(Navy);
            col.Item().PaddingTop(3).AlignCenter().Text("Director General").SemiBold().FontColor(Navy);
            col.Item().AlignCenter().Text("Instituto Teológico Shekinah").FontSize(9).FontColor(Muted);
        });

    // ------------------------------------------------------------------------------------------
    // Cuerpos
    // ------------------------------------------------------------------------------------------

    private static void ReportCardBody(IContainer container, ReportCardPdfModel model) =>
        container.PaddingTop(14).Column(col =>
        {
            col.Item().Element(c => StudentBlock(c, model.Student, ("Periodo", model.PeriodName), ("Cursó", model.TermLabel)));
            col.Item().PaddingTop(14).Element(c => GradesTable(c, model.Lines, model.Average, "Promedio"));

            var notes = new List<string>();
            if (model.Lines.Any(l => l.NotPresented))
            {
                notes.Add($"* {NotPresentedNote}");
            }

            if (model.IsHistorical)
            {
                notes.Add("Captura histórica: periodo cursado antes de la operación de este sistema, registrado por Control Escolar a partir del expediente del alumno.");
            }

            if (model.Revision > 1)
            {
                var when = model.LastCorrectedAtUtc is { } at ? $" el {LongDate(at)}" : string.Empty;
                notes.Add($"Revisión {model.Revision}: esta boleta fue corregida{when} por Control Escolar; sustituye a las versiones anteriores.");
            }

            notes.Add("Escala de calificación de 7.0 a 10.0. El promedio se trunca a un decimal.");
            col.Item().PaddingTop(12).Element(c => Notes(c, notes));
            col.Item().Element(SignatureBlock);
        });

    private static void KardexBody(IContainer container, KardexPdfModel model) =>
        container.PaddingTop(14).Column(col =>
        {
            col.Item().Element(c => StudentBlock(c, model.Student,
                ("Situación", model.IsGraduated ? "Egresado" : "Alumno regular"),
                ("Promedio general", model.GeneralAverage is { } avg ? FormatGrade(avg) : "—")));

            foreach (var term in model.Terms)
            {
                col.Item().PaddingTop(14).ShowEntire().Column(t =>
                {
                    t.Item().Row(r =>
                    {
                        r.RelativeItem().Text(term.TermLabel.ToUpperInvariant()).FontSize(10.5f).SemiBold().FontColor(Navy).LetterSpacing(0.1f);
                        r.AutoItem().Text(term.IsHistorical ? $"{term.PeriodName} · captura histórica" : term.PeriodName).FontSize(9.5f).Italic().FontColor(Muted);
                    });
                    t.Item().PaddingTop(3).Element(c => GradesTable(c, term.Lines, term.Average, $"Promedio del {term.TermLabel.ToLowerInvariant()}"));
                });
            }

            col.Item().PaddingTop(16).Background(Paper).BorderTop(1.2f).BorderBottom(1.2f).BorderColor(Gold).Padding(8).Row(r =>
            {
                r.RelativeItem().AlignMiddle().Text("PROMEDIO GENERAL").FontSize(10).SemiBold().LetterSpacing(0.15f).FontColor(Navy);
                r.AutoItem().AlignMiddle().Text(model.GeneralAverage is { } g ? $"{FormatGrade(g)}  ({GradeInWords(g)})" : "—").FontSize(12).SemiBold().FontColor(Navy);
            });

            var notes = new List<string>();
            if (model.Terms.Any(t => t.Lines.Any(l => l.NotPresented)))
            {
                notes.Add($"* {NotPresentedNote}");
            }

            notes.Add("Escala de calificación de 7.0 a 10.0. Los promedios se truncan a un decimal.");
            if (model.IsGraduated)
            {
                notes.Add("El alumno concluyó la totalidad del plan de estudios.");
            }

            col.Item().PaddingTop(10).Element(c => Notes(c, notes));
            col.Item().ShowEntire().Element(SignatureBlock);
        });

    private static void CertificateBody(IContainer container, EnrollmentCertificatePdfModel model) =>
        container.PaddingTop(18).Column(col =>
        {
            col.Item().Text("A QUIEN CORRESPONDA:").SemiBold().FontColor(Navy).LetterSpacing(0.1f);
            col.Item().PaddingTop(12).Text(t =>
            {
                t.Justify();
                t.DefaultTextStyle(x => x.FontSize(12).LineHeight(1.45f));
                t.Span("El Instituto Teológico Shekinah hace constar que ");
                t.Span(model.Student.FullName).SemiBold();
                t.Span(", con matrícula ");
                t.Span(model.Student.Matricula ?? model.Student.EnrollmentNumber.ToString(CultureInfo.InvariantCulture)).SemiBold();
                t.Span($", es alumno(a) regular de este Instituto en la modalidad {model.Student.ModalityLabel.ToLowerInvariant()}");
                if (!string.IsNullOrWhiteSpace(model.Student.RegionName))
                {
                    t.Span($", región {model.Student.RegionName}");
                }

                t.Span($", plan {model.Student.PlanLabel.ToLowerInvariant()}, y cursa actualmente el ");
                t.Span(model.CurrentTermLabel.ToLowerInvariant()).SemiBold();
                t.Span(model.CurrentPeriodName is null ? "." : $" durante el periodo {model.CurrentPeriodName}.");
            });

            if (model.CompletedTerms.Count > 0)
            {
                col.Item().PaddingTop(10).Text(t =>
                {
                    t.Justify();
                    t.DefaultTextStyle(x => x.FontSize(12).LineHeight(1.45f));
                    t.Span($"A la fecha ha acreditado {model.CompletedTerms.Count} {(model.CompletedTerms.Count == 1 ? "periodo" : "periodos")} del plan de estudios");
                    t.Span(model.GeneralAverage is { } g ? $", con un promedio general de {FormatGrade(g)} ({GradeInWords(g)})." : ".");
                });

                col.Item().PaddingTop(12).Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn(3);
                        c.RelativeColumn(3);
                        c.ConstantColumn(70);
                    });
                    table.Header(h =>
                    {
                        static IContainer Head(IContainer c) => c.Background(Navy).PaddingVertical(5).PaddingHorizontal(6);
                        h.Cell().Element(Head).Text("PERIODO ACREDITADO").FontSize(8.5f).FontColor(Colors.White).SemiBold();
                        h.Cell().Element(Head).Text("CICLO").FontSize(8.5f).FontColor(Colors.White).SemiBold();
                        h.Cell().Element(Head).AlignCenter().Text("PROMEDIO").FontSize(8.5f).FontColor(Colors.White).SemiBold();
                    });
                    foreach (var term in model.CompletedTerms)
                    {
                        static IContainer Cell(IContainer c) => c.BorderBottom(0.4f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(5).PaddingHorizontal(6);
                        table.Cell().Element(Cell).Text(term.TermLabel);
                        table.Cell().Element(Cell).Text(term.PeriodName).Italic();
                        table.Cell().Element(Cell).AlignCenter().Text(term.Average is { } a ? FormatGrade(a) : "—").SemiBold().FontColor(Navy);
                    }
                });
            }

            col.Item().PaddingTop(14).Text(t =>
            {
                t.Justify();
                t.DefaultTextStyle(x => x.FontSize(12).LineHeight(1.45f));
                t.Span($"Se extiende la presente a petición del interesado, para los fines que a él convengan, el {LongDate(model.IssuedAtUtc)}.");
            });

            col.Item().PaddingTop(10).Element(c => Notes(c,
            [
                "Este documento no sustituye al Kardex oficial, que se emite al concluir los seis periodos del plan de estudios.",
            ]));
            col.Item().Element(SignatureBlock);
        });

    // ------------------------------------------------------------------------------------------
    // Utilidades
    // ------------------------------------------------------------------------------------------

    private string VerificationUrl(string folio) => $"{_verificationBaseUrl}/{Uri.EscapeDataString(folio)}";

    private static byte[] QrPng(string content)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(content, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data);
        return png.GetGraphic(8, [0x1a, 0x27, 0x44, 0xff], [0xff, 0xff, 0xff, 0xff], drawQuietZones: false);
    }

    internal static string FormatGrade(decimal value) => value.ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>"8.5" → "ocho punto cinco"; "10.0" → "diez". Solo cubre 0.0–10.0 con un decimal (RN-25/RN-28).</summary>
    internal static string GradeInWords(decimal value)
    {
        var truncated = Math.Truncate(value * 10) / 10;
        var whole = (int)Math.Truncate(truncated);
        var tenth = (int)((truncated - whole) * 10);
        if (whole is < 0 or > 10)
        {
            return FormatGrade(value);
        }

        var words = DigitWords[whole];
        if (tenth > 0)
        {
            words += " punto " + DigitWords[tenth];
        }

        return words;
    }

    /// <summary>Fecha larga en español, en hora del centro de México (sin depender de ICU del servidor).</summary>
    internal static string LongDate(DateTime utc)
    {
        var local = ToMexicoTime(utc);
        return $"{local.Day} de {MonthNames[local.Month - 1]} de {local.Year}";
    }

    private static DateTime ToMexicoTime(DateTime utc)
    {
        var asUtc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        foreach (var id in new[] { "America/Mexico_City", "Central Standard Time (Mexico)" })
        {
            try
            {
                return TimeZoneInfo.ConvertTimeFromUtc(asUtc, TimeZoneInfo.FindSystemTimeZoneById(id));
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return asUtc.AddHours(-6);
    }

    private static byte[] LoadResource(string suffix)
    {
        var assembly = typeof(AcademicDocumentPdfGenerator).Assembly;
        var name = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"No se encontró el recurso embebido '{suffix}'.");
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}
