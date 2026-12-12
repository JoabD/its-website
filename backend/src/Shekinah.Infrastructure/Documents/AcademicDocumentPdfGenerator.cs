using System.Globalization;
using QRCoder;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Shekinah.Application.Abstractions;

namespace Shekinah.Infrastructure.Documents;

/// <summary>
/// ADR-021/ADR-023/ADR-029/ADR-030: boleta, boletas masivas, Kardex oficial y constancia de
/// estudios con un lenguaje visual "Material": tamaño carta, barra superior azul marino (#1a2744)
/// con el escudo y el título, un solo acento dorado (#c8a250), tipografía sans (Lato, OFL,
/// embebida) con escala clara, contenido en tarjetas (superficie #f5f6f8 o contorno fino, esquinas
/// redondeadas, rejilla de 8 pt), datos del alumno como pares etiqueta/valor, tabla de materias
/// tipo "data table" (encabezado gris en mayúsculas, divisores finos, cifras tabulares a la
/// derecha), indicadores destacados (promedio) y pie con matrícula, fecha de emisión, número de
/// página y tarjeta con el QR de verificación.
/// ADR-030: el folio ya no se imprime; viaja solo dentro del QR (URL de /verificar).
/// Nunca imprime el valor capturado original ni marca ajustes a 7 (RN-25: solo auditoría).
/// </summary>
public sealed partial class AcademicDocumentPdfGenerator : IAcademicDocumentPdfGenerator
{
    internal const string FontFamily = "Lato";
    private const string NotPresentedNote = "No presentó: la materia se registra con 7.0 conforme al reglamento.";

    private static readonly Color Navy = Color.FromHex("#1a2744");
    private static readonly Color Gold = Color.FromHex("#c8a250");
    private static readonly Color Ink = Color.FromHex("#1f2430");
    private static readonly Color Body = Color.FromHex("#3d4350");
    private static readonly Color Muted = Color.FromHex("#6b7280");
    private static readonly Color Surface = Color.FromHex("#f5f6f8");
    private static readonly Color Outline = Color.FromHex("#e2e5ea");
    private static readonly Color Divider = Color.FromHex("#eceef2");
    private static readonly Color OnNavyMuted = Color.FromHex("#b9c0d0");
    private static readonly byte[] LogoBytes = LoadResource("shekina-logo.png");

    private const float PageInset = 44;
    private const float Radius = 8;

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

    private readonly InstitutionDocumentSettings _institution;

    public AcademicDocumentPdfGenerator(string verificationBaseUrl, InstitutionDocumentSettings? institution = null)
    {
        _verificationBaseUrl = verificationBaseUrl.TrimEnd('/');
        _institution = institution ?? new InstitutionDocumentSettings();
    }

    public byte[] GenerateReportCard(ReportCardPdfModel model) => GenerateReportCards([model]);

    public byte[] GenerateReportCards(IReadOnlyList<ReportCardPdfModel> models) => ComposeReportCards(models).GeneratePdf();

    public byte[] GenerateKardex(KardexPdfModel model) => ComposeKardex(model).GeneratePdf();

    public byte[] GenerateEnrollmentCertificate(EnrollmentCertificatePdfModel model) => ComposeEnrollmentCertificate(model).GeneratePdf();

    // Los Compose* devuelven el documento sin generar, para poder rasterizarlo (revisión visual).

    internal Document ComposeReportCards(IReadOnlyList<ReportCardPdfModel> models) =>
        Document.Create(container =>
        {
            foreach (var model in models)
            {
                container.Page(page =>
                {
                    SetupPage(page);
                    page.Header().Element(c => AppBar(c, "Boleta de calificaciones", model.TermLabel, model.PeriodName));
                    page.Content().Element(c => ReportCardBody(c, model));
                    page.Footer().Element(c => Footer(c, model.Folio, MatriculaOf(model.Student), model.IssuedAtUtc, showPageNumbers: false));
                });
            }
        }).WithMetadata(Metadata("Boleta de calificaciones"));

    internal Document ComposeKardex(KardexPdfModel model) =>
        Document.Create(container => container.Page(page =>
        {
            SetupPage(page);
            page.Header().Element(c => AppBar(c, "Kardex oficial", "Historial académico", model.IsGraduated ? "Plan concluido" : null));
            page.Content().Element(c => KardexBody(c, model));
            page.Footer().Element(c => Footer(c, model.Folio, MatriculaOf(model.Student), model.IssuedAtUtc));
        })).WithMetadata(Metadata("Kardex oficial"));

    internal Document ComposeEnrollmentCertificate(EnrollmentCertificatePdfModel model) =>
        Document.Create(container => container.Page(page =>
        {
            SetupPage(page);
            page.Header().Element(c => AppBar(c, "Constancia de estudios", model.CurrentTermLabel, model.CurrentPeriodName));
            page.Content().Element(c => CertificateBody(c, model));
            page.Footer().Element(c => Footer(c, model.Folio, MatriculaOf(model.Student), model.IssuedAtUtc));
        })).WithMetadata(Metadata("Constancia de estudios"));

    // ------------------------------------------------------------------------------------------
    // Sistema visual común
    // ------------------------------------------------------------------------------------------

    private static DocumentMetadata Metadata(string title) => new()
    {
        Title = title,
        Author = "Instituto Teológico Shekinah",
        Creator = "Shekinah ITS",
    };

    /// <summary>Sin márgenes de página: la barra superior va a sangre; el resto lleva su propio margen.</summary>
    private static void SetupPage(PageDescriptor page)
    {
        page.Size(PageSizes.Letter);
        page.Margin(0);
        page.PageColor(Colors.White);
        page.DefaultTextStyle(x => x.FontFamily(FontFamily).FontSize(10).FontColor(Body).LineHeight(1.25f));
    }

    private static TextSpanDescriptor Figures(TextSpanDescriptor span) =>
        span.EnableFontFeature(FontFeatures.LiningFigures).EnableFontFeature(FontFeatures.TabularFigures);

    /// <summary>Etiqueta de sección: 7.5 pt, mayúsculas espaciadas, gris.</summary>
    private static void Overline(IContainer container, string text, Color? color = null) =>
        container.Text(text.ToUpper(CultureInfo.GetCultureInfo("es-MX"))).FontSize(7.5f).SemiBold().LetterSpacing(0.1f).FontColor(color ?? Muted);

    /// <summary>Barra superior azul marino a sangre (estilo "app bar") con escudo, Instituto y título.</summary>
    private static void AppBar(IContainer container, string title, string? subtitle, string? detail) =>
        container.Column(col =>
        {
            col.Item().Background(Navy).PaddingHorizontal(PageInset).PaddingVertical(16).Row(row =>
            {
                row.ConstantItem(46).Height(46).Background(Colors.White).CornerRadius(10).Padding(5).Image(LogoBytes).FitArea();
                row.ConstantItem(14);
                row.RelativeItem().AlignMiddle().Column(text =>
                {
                    text.Item().Element(c => Overline(c, "Instituto Teológico Shekinah", Gold));
                    text.Item().PaddingTop(2).Text(title).FontSize(21).Medium().FontColor(Colors.White).LineHeight(1.1f);
                });
                if (subtitle is not null || detail is not null)
                {
                    row.AutoItem().AlignMiddle().AlignRight().Column(meta =>
                    {
                        if (subtitle is not null)
                        {
                            meta.Item().AlignRight().Text(subtitle).FontSize(10.5f).SemiBold().FontColor(Colors.White);
                        }

                        if (detail is not null)
                        {
                            meta.Item().AlignRight().Text(detail).FontSize(9).FontColor(OnNavyMuted);
                        }
                    });
                }
            });
            col.Item().Height(3).Background(Gold);
        });

    /// <summary>Tarjeta de superficie gris claro (sin sombra), esquinas redondeadas.</summary>
    private static IContainer SurfaceCard(IContainer container, float padding = 14) =>
        container.Background(Surface).CornerRadius(Radius).Padding(padding);

    /// <summary>Tarjeta con contorno fino (elevación sugerida por el borde, no por sombra).</summary>
    private static IContainer OutlinedCard(IContainer container, float padding = 14) =>
        container.Border(0.75f).BorderColor(Outline).CornerRadius(Radius).Padding(padding);

    private static void Field(IContainer container, string label, string value, bool emphasize = false) =>
        container.Column(col =>
        {
            col.Item().Element(c => Overline(c, label));
            var text = col.Item().PaddingTop(2).Text(value).FontColor(Ink);
            if (emphasize)
            {
                text.FontSize(12.5f).Bold().FontColor(Navy);
            }
            else
            {
                text.FontSize(10.5f);
            }
        });

    /// <summary>Tarjeta del alumno: nombre y matrícula destacados; abajo, rejilla de pares etiqueta/valor.</summary>
    private static void StudentCard(IContainer container, AcademicPdfStudent student, IReadOnlyList<(string Label, string Value)> extra) =>
        SurfaceCard(container, 16).Column(col =>
        {
            col.Item().Row(row =>
            {
                row.RelativeItem().Column(name =>
                {
                    name.Item().Element(c => Overline(c, "Alumno"));
                    name.Item().PaddingTop(2).Text(student.FullName).FontSize(16).SemiBold().FontColor(Navy);
                });
                row.ConstantItem(16);
                row.AutoItem().AlignMiddle().Element(c => MatriculaChip(c, MatriculaOf(student)));
            });
            col.Item().PaddingVertical(12).LineHorizontal(0.75f).LineColor(Outline);

            var fields = new List<(string Label, string Value)>
            {
                ("Plan", student.PlanLabel),
                ("Modalidad", student.ModalityLabel),
                ("Región", student.RegionName ?? "—"),
            };
            fields.AddRange(extra);
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(c =>
                {
                    for (var i = 0; i < Math.Min(fields.Count, 4); i++)
                    {
                        c.RelativeColumn();
                    }
                });
                for (var i = 0; i < fields.Count; i++)
                {
                    var (label, value) = fields[i];
                    table.Cell().PaddingTop(i >= 4 ? 10 : 0).PaddingRight(10).Element(c => Field(c, label, value));
                }
            });
        });

    private static void MatriculaChip(IContainer container, string matricula) =>
        container.Background(Colors.White).Border(0.75f).BorderColor(Outline).CornerRadius(Radius).PaddingVertical(7).PaddingHorizontal(12).Column(col =>
        {
            col.Item().AlignRight().Element(c => Overline(c, "Matrícula"));
            col.Item().AlignRight().PaddingTop(1).Text(t => Figures(t.Span(matricula)).FontSize(13).Bold().FontColor(Navy).LetterSpacing(0.02f));
        });

    /// <summary>"NP" como chip contorneado pequeño (no presentó, RN-27).</summary>
    private static void NotPresentedChip(IContainer container) =>
        container.Border(0.6f).BorderColor(Gold).CornerRadius(6).PaddingHorizontal(4).PaddingVertical(0.5f)
            .Text("NP").FontSize(6.5f).Bold().LetterSpacing(0.06f).FontColor(Color.FromHex("#9c7a32"));

    /// <summary>Tabla de materias estilo "data table". En el Kardex (compact) solo asignatura y calificación.</summary>
    private static void GradesTable(IContainer container, IReadOnlyList<AcademicPdfLine> lines, bool compact, bool dense = false)
    {
        var rowPadding = compact ? 4.5f : dense ? 4.2f : 8f;
        container.Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.RelativeColumn();
                c.ConstantColumn(compact ? 40 : 84);
                if (!compact)
                {
                    c.ConstantColumn(150);
                }
            });

            table.Header(h =>
            {
                IContainer Head(IContainer c) => c.BorderBottom(0.75f).BorderColor(Outline).PaddingBottom(6);
                h.Cell().Element(Head).Element(c => Overline(c, "Asignatura"));
                h.Cell().Element(Head).AlignRight().Element(c => Overline(c, compact ? "Calif." : "Calificación"));
                if (!compact)
                {
                    h.Cell().Element(Head).PaddingLeft(22).Element(c => Overline(c, "Con letra"));
                }
            });

            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                var last = i == lines.Count - 1;
                IContainer Cell(IContainer c) => (last ? c : c.BorderBottom(0.6f).BorderColor(Divider)).PaddingVertical(rowPadding).AlignMiddle();
                table.Cell().Element(Cell).Row(r =>
                {
                    r.AutoItem().AlignMiddle().Text(line.SubjectName).FontSize(compact ? 9.5f : 10.5f).FontColor(Ink);
                    if (line.NotPresented)
                    {
                        r.ConstantItem(6);
                        r.AutoItem().AlignMiddle().Element(NotPresentedChip);
                    }
                });
                table.Cell().Element(Cell).AlignRight().Text(t => Figures(t.Span(FormatGrade(line.Grade))).FontSize(compact ? 10 : 11.5f).Bold().FontColor(Navy));
                if (!compact)
                {
                    table.Cell().Element(Cell).PaddingLeft(22).Text(GradeInWords(line.Grade)).FontSize(9.5f).Light().FontColor(Muted);
                }
            }
        });
    }

    /// <summary>Indicador destacado (tarjeta azul marino): etiqueta, cifra grande y la cifra con letra.</summary>
    private static void StatCard(IContainer container, string label, decimal? value) =>
        container.Background(Navy).CornerRadius(Radius).PaddingVertical(12).PaddingHorizontal(16).Column(col =>
        {
            col.Item().Element(c => Overline(c, label, OnNavyMuted));
            col.Item().PaddingTop(2).Row(row =>
            {
                row.AutoItem().AlignBottom().Text(t => Figures(t.Span(value is { } v ? FormatGrade(v) : "—")).FontSize(28).Bold().FontColor(Colors.White).LineHeight(1f));
                if (value is { } words)
                {
                    row.ConstantItem(10);
                    row.RelativeItem().AlignBottom().PaddingBottom(4).Text(GradeInWords(words)).FontSize(9.5f).FontColor(OnNavyMuted);
                }
            });
        });

    private static void Notes(IContainer container, IEnumerable<string> notes, bool showNotPresentedLegend)
    {
        var list = notes.ToList();
        container.Column(col =>
        {
            if (showNotPresentedLegend)
            {
                col.Item().Row(r =>
                {
                    r.AutoItem().AlignMiddle().Element(NotPresentedChip);
                    r.ConstantItem(6);
                    r.RelativeItem().AlignMiddle().Text(NotPresentedNote).FontSize(8).FontColor(Muted);
                });
            }

            foreach (var note in list)
            {
                col.Item().PaddingTop(3).Text(note).FontSize(8).FontColor(Muted).LineHeight(1.2f);
            }
        });
    }

    /// <summary>Firma: Vo.Bo. / Director General / Instituto (ADR-030: sin círculo de sello).</summary>
    private static void SignatureBlock(IContainer container) =>
        container.Row(row =>
        {
            row.ConstantItem(230).AlignBottom().Column(col =>
            {
                col.Item().Element(c => Overline(c, "Vo.Bo."));
                col.Item().PaddingTop(26).LineHorizontal(0.75f).LineColor(Ink);
                col.Item().PaddingTop(5).Text("Director General").FontSize(10.5f).SemiBold().FontColor(Navy);
                col.Item().Text("Instituto Teológico Shekinah").FontSize(8.5f).FontColor(Muted);
            });
            row.RelativeItem();
        });

    /// <summary>
    /// Pie: matrícula, fecha de emisión y página a la izquierda; solo el QR de verificación a la
    /// derecha, sin leyendas. ADR-030: el código del documento no se imprime, solo va dentro del QR.
    /// </summary>
    private void Footer(IContainer container, string verificationCode, string matricula, DateTime issuedAtUtc, bool showPageNumbers = true) =>
        container.PaddingHorizontal(PageInset).PaddingBottom(24).PaddingTop(8).Column(col =>
        {
            col.Item().LineHorizontal(0.75f).LineColor(Outline);
            col.Item().PaddingTop(10).Row(row =>
            {
                row.RelativeItem().AlignMiddle().Row(meta =>
                {
                    meta.AutoItem().Element(c => Field(c, "Matrícula", matricula));
                    meta.ConstantItem(28);
                    meta.AutoItem().Element(c => Field(c, "Fecha de emisión", LongDate(issuedAtUtc)));
                    if (showPageNumbers)
                    {
                        meta.ConstantItem(28);
                        meta.AutoItem().Column(page =>
                        {
                            page.Item().Element(c => Overline(c, "Página"));
                            page.Item().PaddingTop(2).Text(t =>
                            {
                                t.DefaultTextStyle(x => x.FontSize(10.5f).FontColor(Ink));
                                t.CurrentPageNumber();
                                t.Span(" de ");
                                t.TotalPages();
                            });
                        });
                    }
                });
                row.ConstantItem(58).Height(58).AlignMiddle().Image(QrPng(VerificationUrl(verificationCode))).FitArea();
            });
        });

    // ------------------------------------------------------------------------------------------
    // Cuerpos
    // ------------------------------------------------------------------------------------------

    private static void ReportCardBody(IContainer container, ReportCardPdfModel model) =>
        container.PaddingHorizontal(PageInset).PaddingTop(20).Column(col =>
        {
            col.Spacing(14);
            col.Item().Element(c => StudentCard(c, model.Student, [(Capitalize(UnitName(model.TermLabel)), model.TermLabel)]));
            col.Item().Element(c => OutlinedCard(c, 14)).Element(c => GradesTable(c, model.Lines, compact: false, dense: model.Lines.Count > 5));
            col.Item().AlignRight().Width(240).Element(c => StatCard(c, "Promedio Final", model.Average));

            var notes = new List<string>();
            if (model.IsHistorical)
            {
                notes.Add("Captura histórica: periodo cursado antes de la operación de este sistema, registrado por Control Escolar a partir del expediente del alumno.");
            }

            if (model.Revision > 1)
            {
                var when = model.LastCorrectedAtUtc is { } at ? $" el {LongDate(at)}" : string.Empty;
                notes.Add($"Revisión {model.Revision}: esta boleta fue corregida{when} por Control Escolar y sustituye a las versiones anteriores.");
            }

            col.Item().ExtendVertical().AlignBottom().ShowEntire().Column(bottom =>
            {
                bottom.Item().Element(SignatureBlock);
                var hasNotPresented = model.Lines.Any(l => l.NotPresented);
                if (hasNotPresented || notes.Count > 0)
                {
                    bottom.Item().PaddingTop(12).Element(c => Notes(c, notes, hasNotPresented));
                }
            });
        });

    private static void KardexBody(IContainer container, KardexPdfModel model) =>
        container.PaddingHorizontal(PageInset).PaddingTop(20).Column(col =>
        {
            col.Spacing(14);
            col.Item().Element(c => StudentCard(c, model.Student, [("Situación", model.IsGraduated ? "Egresado" : "Alumno regular")]));

            // Términos como tarjetas, a dos columnas.
            for (var i = 0; i < model.Terms.Count; i += 2)
            {
                var pair = model.Terms.Skip(i).Take(2).ToList();
                col.Item().ShowEntire().Row(row =>
                {
                    row.RelativeItem().Element(c => KardexTerm(c, pair[0]));
                    row.ConstantItem(12);
                    row.RelativeItem().Element(c =>
                    {
                        if (pair.Count > 1)
                        {
                            KardexTerm(c, pair[1]);
                        }
                    });
                });
            }

            col.Item().AlignRight().Width(240).Element(c => StatCard(c, "Promedio Final", model.GeneralAverage));

            var notes = new List<string> { "Escala de calificación de 7.0 a 10.0; los promedios se truncan a un decimal." };
            if (model.IsGraduated)
            {
                notes.Add("El alumno concluyó la totalidad del plan de estudios.");
            }

            col.Item().PaddingTop(10).ShowEntire().Column(bottom =>
            {
                bottom.Item().Element(SignatureBlock);
                bottom.Item().PaddingTop(12).Element(c => Notes(c, notes, model.Terms.Any(t => t.Lines.Any(l => l.NotPresented))));
            });
        });

    private static void KardexTerm(IContainer container, AcademicPdfTerm term) =>
        OutlinedCard(container, 12).Column(t =>
        {
            t.Item().PaddingBottom(8).Row(r =>
            {
                r.RelativeItem().Column(h =>
                {
                    h.Item().Text(term.TermLabel).FontSize(11).SemiBold().FontColor(Navy);
                    h.Item().Text(term.IsHistorical ? $"{term.PeriodName} · captura histórica" : term.PeriodName).FontSize(8.5f).FontColor(Muted);
                });
                r.AutoItem().AlignMiddle().Background(Surface).CornerRadius(10).PaddingVertical(3).PaddingHorizontal(8).Text(x =>
                {
                    x.Span("Prom. ").FontSize(8).FontColor(Muted);
                    Figures(x.Span(term.Average is { } a ? FormatGrade(a) : "—")).FontSize(10).Bold().FontColor(Navy);
                });
            });
            t.Item().Element(c => GradesTable(c, term.Lines, compact: true));
        });

    private static void CertificateBody(IContainer container, EnrollmentCertificatePdfModel model) =>
        container.PaddingHorizontal(PageInset).PaddingTop(20).Column(col =>
        {
            col.Spacing(14);
            col.Item().Element(c => StudentCard(c, model.Student, [("Cursa", model.CurrentTermLabel)]));
            col.Item().Element(c => OutlinedCard(c, 20)).Column(body =>
            {
                body.Item().Element(c => Overline(c, "A quien corresponda"));
                body.Item().PaddingTop(10).Text(t =>
                {
                    t.Justify();
                    t.DefaultTextStyle(x => x.FontSize(11).LineHeight(1.55f).FontColor(Ink));
                    t.Span("El Instituto Teológico Shekinah hace constar que ");
                    t.Span(model.Student.FullName).SemiBold().FontColor(Navy);
                    t.Span(", con matrícula ");
                    Figures(t.Span(Unbreakable(MatriculaOf(model.Student)))).SemiBold().FontColor(Navy);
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
                    body.Item().PaddingTop(10).Text(t =>
                    {
                        t.Justify();
                        t.DefaultTextStyle(x => x.FontSize(11).LineHeight(1.55f).FontColor(Ink));
                        t.Span($"A la fecha ha acreditado {model.CompletedTerms.Count} {(model.CompletedTerms.Count == 1 ? "periodo" : "periodos")} del plan de estudios");
                        t.Span(model.GeneralAverage is { } g ? $", con un promedio general de {FormatGrade(g)} ({GradeInWords(g)})." : ".");
                    });

                    body.Item().PaddingTop(14).Table(table =>
                    {
                        table.ColumnsDefinition(c =>
                        {
                            c.RelativeColumn(3);
                            c.RelativeColumn(3);
                            c.ConstantColumn(70);
                        });
                        table.Header(h =>
                        {
                            IContainer Head(IContainer c) => c.BorderBottom(0.75f).BorderColor(Outline).PaddingBottom(6);
                            h.Cell().Element(Head).Element(c => Overline(c, "Periodo acreditado"));
                            h.Cell().Element(Head).Element(c => Overline(c, "Ciclo"));
                            h.Cell().Element(Head).AlignRight().Element(c => Overline(c, "Promedio"));
                        });
                        for (var i = 0; i < model.CompletedTerms.Count; i++)
                        {
                            var term = model.CompletedTerms[i];
                            var last = i == model.CompletedTerms.Count - 1;
                            IContainer Cell(IContainer c) => (last ? c : c.BorderBottom(0.6f).BorderColor(Divider)).PaddingVertical(6);
                            table.Cell().Element(Cell).Text(term.TermLabel).FontColor(Ink);
                            table.Cell().Element(Cell).Text(term.PeriodName).FontColor(Muted);
                            table.Cell().Element(Cell).AlignRight().Text(t => Figures(t.Span(term.Average is { } a ? FormatGrade(a) : "—")).Bold().FontColor(Navy));
                        }
                    });
                }

                body.Item().PaddingTop(14).Text(t =>
                {
                    t.Justify();
                    t.DefaultTextStyle(x => x.FontSize(11).LineHeight(1.55f).FontColor(Ink));
                    t.Span($"Se extiende la presente a petición del interesado, para los fines que a él convengan, el {LongDate(model.IssuedAtUtc)}.");
                });
            });

            col.Item().ExtendVertical().AlignBottom().ShowEntire().Column(bottom =>
            {
                bottom.Item().Element(SignatureBlock);
                bottom.Item().PaddingTop(12).Element(c => Notes(c,
                    ["Este documento no sustituye al Kardex oficial, que se emite al concluir los seis periodos del plan de estudios."], false));
            });
        });

    // ------------------------------------------------------------------------------------------
    // Utilidades
    // ------------------------------------------------------------------------------------------

    private static string MatriculaOf(AcademicPdfStudent student) =>
        student.Matricula ?? student.EnrollmentNumber.ToString(CultureInfo.InvariantCulture);

    /// <summary>Evita que la matrícula se parta en las diagonales ("ITS/CU/ 00003").</summary>
    private static string Unbreakable(string text) => text.Replace("/", "/⁠", StringComparison.Ordinal);

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>"Primer cuatrimestre" → "cuatrimestre"; "Tercer semestre" → "semestre".</summary>
    private static string UnitName(string termLabel) =>
        termLabel.Contains("semestre", StringComparison.OrdinalIgnoreCase) && !termLabel.Contains("cuatrimestre", StringComparison.OrdinalIgnoreCase)
            ? "semestre"
            : "cuatrimestre";

    private string VerificationUrl(string code) => $"{_verificationBaseUrl}/{Uri.EscapeDataString(code)}";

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
