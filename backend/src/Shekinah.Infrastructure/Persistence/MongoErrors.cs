using MongoDB.Driver;

namespace Shekinah.Infrastructure.Persistence;

/// <summary>
/// ADR-040: lets the Api recognize a unique-index violation without referencing the Mongo driver.
/// Every flow checks for duplicates first and answers with a Result; this only catches two
/// requests that pass that check at the same time and collide on a unique index.
/// </summary>
public static class MongoErrors
{
    public static bool IsDuplicateKey(Exception exception) => exception switch
    {
        MongoWriteException write => write.WriteError?.Category == ServerErrorCategory.DuplicateKey,
        MongoBulkWriteException bulk => bulk.WriteErrors.Any(e => e.Category == ServerErrorCategory.DuplicateKey),
        MongoCommandException command => command.Code == 11000,
        _ => exception.InnerException is not null && IsDuplicateKey(exception.InnerException),
    };
}
