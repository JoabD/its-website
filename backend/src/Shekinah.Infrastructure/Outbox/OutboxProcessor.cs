using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using Polly;
using Polly.Retry;
using Shekinah.Infrastructure.Persistence;

namespace Shekinah.Infrastructure.Outbox;

/// <summary>
/// BackgroundService que drena outboxMessages con reintentos exponenciales (Polly, spec técnico §3.7).
/// Los mensajes "Dead" tras agotar reintentos quedan para revisión manual (no se pierden ni bloquean el resto).
/// La entrega final la hace <see cref="IEmailTransport"/> (ADR-025): SMTP real o captura en devMailbox.
/// </summary>
public sealed class OutboxProcessor(
    MongoContext context, IEmailTransport transport, ILogger<OutboxProcessor> logger) : BackgroundService
{
    private const int MaxAttempts = 5;
    private static readonly ResiliencePipeline RetryPipeline = new ResiliencePipelineBuilder()
        .AddRetry(new RetryStrategyOptions { MaxRetryAttempts = 2, Delay = TimeSpan.FromSeconds(2), BackoffType = DelayBackoffType.Exponential })
        .Build();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessPendingAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error inesperado procesando el outbox.");
            }

            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }

    private async Task ProcessPendingAsync(CancellationToken ct)
    {
        var filter = Builders<BsonDocument>.Filter.Eq("status", "Pending") &
                     Builders<BsonDocument>.Filter.Lte("nextAttemptAt", DateTime.UtcNow);

        var pending = await context.OutboxMessages.Find(filter).Limit(50).ToListAsync(ct);

        foreach (var message in pending)
        {
            try
            {
                await RetryPipeline.ExecuteAsync(async token => await transport.DeliverAsync(message, token), ct);

                var update = Builders<BsonDocument>.Update.Set("status", "Processed").Set("processedAt", DateTime.UtcNow);
                await context.OutboxMessages.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", message["_id"]), update, cancellationToken: ct);
            }
            catch (Exception ex)
            {
                var attempts = message.GetValue("attempts", 0).AsInt32 + 1;
                var status = attempts >= MaxAttempts ? "Dead" : "Pending";
                var nextAttempt = DateTime.UtcNow.AddSeconds(Math.Pow(2, attempts) * 5);

                var update = Builders<BsonDocument>.Update
                    .Set("attempts", attempts).Set("status", status).Set("nextAttemptAt", nextAttempt).Set("lastError", ex.Message);
                await context.OutboxMessages.UpdateOneAsync(Builders<BsonDocument>.Filter.Eq("_id", message["_id"]), update, cancellationToken: ct);

                logger.LogWarning(ex, "Fallo enviando mensaje de outbox {MessageId}, intento {Attempts}", message["_id"], attempts);
            }
        }
    }
}
