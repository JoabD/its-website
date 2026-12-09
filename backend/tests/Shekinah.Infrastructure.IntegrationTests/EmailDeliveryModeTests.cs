using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using MongoDB.Bson;
using Shekinah.Infrastructure.Outbox;
using Shouldly;
using Xunit;

namespace Shekinah.Infrastructure.IntegrationTests;

/// <summary>ADR-025: selección del transporte de correo y forma del documento capturado (sin Mongo).</summary>
public class EmailDeliveryModeTests
{
    [Theory(DisplayName = "Modo_de_entrega_explicito_manda_y_vacio_depende_del_entorno")]
    [InlineData("Smtp", "Development", EmailDeliveryMode.Smtp)]
    [InlineData("smtp", "Production", EmailDeliveryMode.Smtp)]
    [InlineData("MongoCapture", "Production", EmailDeliveryMode.MongoCapture)]
    [InlineData("mongocapture", "Development", EmailDeliveryMode.MongoCapture)]
    [InlineData(null, "Development", EmailDeliveryMode.MongoCapture)]
    [InlineData("", "Development", EmailDeliveryMode.MongoCapture)]
    [InlineData("otra-cosa", "Development", EmailDeliveryMode.MongoCapture)]
    [InlineData("5", "Development", EmailDeliveryMode.MongoCapture)] // un número no es un modo válido
    [InlineData(null, "Production", EmailDeliveryMode.Smtp)]
    [InlineData(null, "Staging", EmailDeliveryMode.Smtp)]
    [InlineData(null, null, EmailDeliveryMode.Smtp)]
    public void Resolver(string? configured, string? environment, EmailDeliveryMode expected) =>
        EmailDeliveryModeResolver.Resolve(configured, environment).ShouldBe(expected);

    [Theory(DisplayName = "AddInfrastructure_registra_el_transporte_segun_modo_y_entorno")]
    [InlineData(null, "Development", typeof(MongoCaptureEmailTransport))]
    [InlineData("Smtp", "Development", typeof(SmtpEmailTransport))]
    [InlineData(null, "Production", typeof(SmtpEmailTransport))]
    public void Registro_en_DI(string? configured, string environment, Type expected)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Mongo:ConnectionString"] = "mongodb://127.0.0.1:1",
            ["Mongo:DatabaseName"] = "unit-test-never-connects",
            ["EmailSettings:DeliveryMode"] = configured,
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new FakeEnvironment(environment));
        services.AddInfrastructure(configuration);

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IEmailTransport>().ShouldBeOfType(expected);
    }

    [Fact(DisplayName = "Correo_capturado_guarda_destinatarios_y_HTML_pero_nunca_los_bytes_de_los_adjuntos")]
    public void Captura_sin_adjuntos()
    {
        var pdf = new byte[] { 0x25, 0x50, 0x44, 0x46, 1, 2, 3, 4, 5, 6 };
        var outboxId = ObjectId.GenerateNewId();
        var message = new BsonDocument
        {
            ["_id"] = outboxId,
            ["type"] = "Email",
            ["occurredAt"] = new DateTime(2026, 12, 8, 18, 0, 0, DateTimeKind.Utc),
            ["payload"] = new BsonDocument
            {
                ["to"] = "alumno@example.test",
                ["cc"] = "copia@example.test",
                ["subject"] = "Tu Kardex",
                ["htmlBody"] = "<p>Hola</p>",
                ["attachments"] = new BsonArray
                {
                    new BsonDocument { ["fileName"] = "Kardex-1001.pdf", ["contentType"] = "application/pdf", ["content"] = new BsonBinaryData(pdf) },
                },
            },
        };

        var captured = MongoCaptureEmailTransport.ToCapturedEmail(
            message, new EmailSettings { SenderEmail = "remitente@example.test" }, new DateTime(2026, 12, 8, 18, 0, 5, DateTimeKind.Utc));

        captured["outboxMessageId"].ShouldBe(outboxId);
        captured["to"].AsString.ShouldBe("alumno@example.test");
        captured["cc"].AsString.ShouldBe("copia@example.test");
        captured["bcc"].IsBsonNull.ShouldBeTrue();
        captured["subject"].AsString.ShouldBe("Tu Kardex");
        captured["htmlBody"].AsString.ShouldBe("<p>Hola</p>");
        var attachment = captured["attachments"].AsBsonArray.Single().AsBsonDocument;
        attachment["fileName"].AsString.ShouldBe("Kardex-1001.pdf");
        attachment["sizeBytes"].AsInt32.ShouldBe(pdf.Length);
        attachment.Contains("content").ShouldBeFalse();
        captured.ToBson().Length.ShouldBeLessThan(1000);
        captured.ToString().ShouldNotContain("JVBERg"); // base64 de "%PDF": ningún byte del adjunto se guarda
    }

    [Fact(DisplayName = "Correo_capturado_sin_copia_ni_adjuntos")]
    public void Captura_simple()
    {
        var message = new BsonDocument
        {
            ["_id"] = ObjectId.GenerateNewId(),
            ["type"] = "Email",
            ["payload"] = new BsonDocument { ["to"] = "admin@example.test", ["subject"] = "Nueva solicitud", ["htmlBody"] = "<p>x</p>" },
        };

        var captured = MongoCaptureEmailTransport.ToCapturedEmail(message, new EmailSettings(), DateTime.UtcNow);

        captured["cc"].IsBsonNull.ShouldBeTrue();
        captured["from"].IsBsonNull.ShouldBeTrue();
        captured["attachments"].AsBsonArray.ShouldBeEmpty();
        captured["source"].AsString.ShouldBe("Email");
    }

    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
