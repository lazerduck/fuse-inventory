using Fuse.Core.Interfaces;
using Fuse.Core.Models;

namespace Fuse.Core.Helpers;

internal static class InventoryStoreExtensions
{
    // Validate and build the record against the same snapshot used for the write.
    // A rejected change returns the original snapshot, so the store skips persistence
    // and notifications. Keep asynchronous lookups and auditing outside this callback.
    internal static async Task<Result<T>> UpdateInventoryAsync<T>(
        this IFuseStore store,
        Func<Snapshot, Result<T>> prepare,
        Func<Snapshot, T, Snapshot> apply) where T : class
    {
        Result<T>? result = null;
        await store.UpdateAsync(current =>
        {
            result = prepare(current);
            return result.IsSuccess ? apply(current, result.Value!) : current;
        });
        return result ?? throw new InvalidOperationException("The store did not run the update.");
    }
}
