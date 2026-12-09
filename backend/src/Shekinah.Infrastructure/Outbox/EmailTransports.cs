using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MimeKit;
using MongoDB.Bson;
using Shekinah.Infrastructure.Persistence;

namespace Shekinah.Infrastructure.Outbox;

/// <summary>
/// ADR-025: cómo sale un correo del outbox. <see cref="EmailDeliveryMode.Smtp"/> = envío real por
/// Gmail SMTP (producción). <see cref="EmailDeliveryMode.MongoCapture"/> = nunca se envía: se guarda
/// en la colección <c>devMailbox</c> (desarrollo local), sin los bytes de los adjuntos.
/// </summary>
public enum EmailDeliveryMode
{
    Smtp,
    MongoCapture,
}

/// <summary>Último eslabón del outbox: <see cref="OutboxProcessor"/> le entrega cada mensaje pendiente.</summary>
public interface IEmailTransport
{
    EmailDeliveryMode Mode { get; }

    /// <summary>Entrega el mensaje del outbox (<c>outboxMessages</c>, con su <c>payload</c>). Lanza si falla (el outbox reintenta).</summary>
    Task DeliverAsync(BsonDocument outboxMessage, CancellationToken ct);
}

/// <summary>
/// ADR-025: elige el modo de entrega. <c>EmailSettings:DeliveryMode</c> explícito manda; si no está
/// configurado (o no se reconoce), en el entorno Development se CAPTURA (nunca se envía) y en
/// cualquier otro entorno se envía por SMTP — así producción no cambia y un desarrollador que olvide
/// configurarlo no manda correos reales al administrador, a la copia ni a los alumnos.
/// </summary>
public static class EmailDeliveryModeResolver
{
    public static EmailDeliveryMode Resolve(string? configuredMode, string? environmentName)
    {
        if (Enum.TryParse<EmailDeliveryMode>(configuredMode?.Trim(), ignoreCase: true, out var mode)
            && Enum.IsDefined(mode))
        {
            return mode;
        }

        return string.Equals(environmentName, Environments.Development, StringComparison.OrdinalIgnoreCase)
            ? EmailDeliveryMode.MongoCapture
            : EmailDeliveryMode.Smtp;
    }
}

/// <summary>Envío real por SMTP (Gmail, STARTTLS en 587) — el comportamiento de siempre del outbox.</summary>
public sealed class SmtpEmailTransport(IOptions<EmailSettings> emailOptions) : IEmailTransport
{
    public EmailDeliveryMode Mode => EmailDeliveryMode.Smtp;

    public async Task DeliverAsync(BsonDocument outboxMessage, CancellationToken ct)
    {
        var payload = outboxMessage["payload"].AsBsonDocument;
        var opts = emailOptions.Value;

        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(opts.SenderDisplayName, opts.SenderEmail));
        mime.To.Add(MailboxAddress.Parse(payload["to"].AsString));
        if (payload.TryGetValue("cc", out var ccValue) && !ccValue.IsBsonNull)
        {
            mime.Cc.Add(MailboxAddress.Parse(ccValue.AsString));
        }

        mime.Subject = payload["subject"].AsString;

        // Fase 8 (Kardex): si el mensaje trae adjuntos (PDF), se arma como multipart con BodyBuilder;
        // el resto de correos del sistema no trae "attachments" y sigue como texto plano HTML.
        if (payload.TryGetValue("attachments", out var attachmentsValue) && !attachmentsValue.IsBsonNull && attachmentsValue.AsBsonArray.Count > 0)
        {
            var builder = new BodyBuilder { HtmlBody = payload["htmlBody"].AsString };
            foreach (var attachmentValue in attachmentsValue.AsBsonArray)
            {
                var attachment = attachmentValue.AsBsonDocument;
                builder.Attachments.Add(
                    attachment["fileName"].AsString,
                    attachment["content"].AsBsonBinaryData.Bytes,
                    ContentType.Parse(attachment["contentType"].AsString));
            }

            mime.Body = builder.ToMessageBody();
        }
        else
        {
            mime.Body = new TextPart("html") { Text = payload["htmlBody"].AsString };
        }

        // Puerto 587 ⇒ STARTTLS (Gmail no acepta SSL implícito de 465 con contraseña de aplicación).
        using var client = new MailKit.Net.Smtp.SmtpClient();
        await client.ConnectAsync(opts.SmtpHost, opts.SmtpPort, MailKit.Security.SecureSocketOptions.StartTls, ct);
        await client.AuthenticateAsync(opts.SenderEmail, opts.SenderAppPassword, ct);
        await client.SendAsync(mime, ct);
        await client.DisconnectAsync(true, ct);
    }
}

/// <summary>
/// ADR-025: desarrollo local — el correo NO sale; se guarda en <c>devMailbox</c> (para, copia,
/// asunto, HTML, fecha y origen). De los adjuntos solo se guardan nombre, tipo y tamaño, nunca su
/// contenido. El mensaje del outbox se marca "Processed" igual que con SMTP.
/// </summary>
public sealed class MongoCaptureEmailTransport(MongoContext context, IOptions<EmailSettings> emailOptions) : IEmailTransport
{
    public const string CollectionName = "devMailbox";

    public EmailDeliveryMode Mode => EmailDeliveryMode.MongoCapture;

    public async Task DeliverAsync(BsonDocument outboxMessage, CancellationToken ct) =>
        await context.Database.GetCollection<BsonDocument>(CollectionName)
            .InsertOneAsync(ToCapturedEmail(outboxMessage, emailOptions.Value, DateTime.UtcNow), cancellationToken: ct);

    /// <summary>Documento que se guarda en <c>devMailbox</c> — público para poder probarlo sin Mongo.</summary>
    public static BsonDocument ToCapturedEmail(BsonDocument outboxMessage, EmailSettings settings, DateTime capturedAtUtc)
    {
        var payload = outboxMessage["payload"].AsBsonDocument;
        var attachments = payload.TryGetValue("attachments", out var a) && a.IsBsonArray
            ? new BsonArray(a.AsBsonArray.Select(v => v.AsBsonDocument).Select(att => new BsonDocument
            {
                ["fileName"] = att.GetValue("fileName", BsonNull.Value),
                ["contentType"] = att.GetValue("contentType", BsonNull.Value),
                ["sizeBytes"] = att.TryGetValue("content", out var c) && c.IsBsonBinaryData ? c.AsBsonBinaryData.Bytes.Length : 0,
            }))
            : new BsonArray();

        return new BsonDocument
        {
            ["_id"] = ObjectId.GenerateNewId(),
            ["outboxMessageId"] = outboxMessage.GetValue("_id", BsonNull.Value),
            ["source"] = outboxMessage.GetValue("type", "Email"),
            ["from"] = string.IsNullOrWhiteSpace(settings.SenderEmail) ? BsonNull.Value : settings.SenderEmail,
            ["to"] = payload.GetValue("to", BsonNull.Value),
            ["cc"] = payload.GetValue("cc", BsonNull.Value),
            ["bcc"] = payload.GetValue("bcc", BsonNull.Value),
            ["subject"] = payload.GetValue("subject", BsonNull.Value),
            ["htmlBody"] = payload.GetValue("htmlBody", BsonNull.Value),
            ["attachments"] = attachments,
            ["queuedAt"] = outboxMessage.GetValue("occurredAt", BsonNull.Value),
            ["createdAt"] = capturedAtUtc,
        };
    }
}
