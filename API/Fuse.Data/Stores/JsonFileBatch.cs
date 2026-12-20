using System.Text.Json;

namespace Fuse.Data.Stores;

// The store holds its write lock until the whole batch has been published or rolled back.
internal sealed class JsonFileBatch(string directory, JsonSerializerOptions options)
{
    private readonly List<Entry> _files = [];

    public void Add<T>(string name, T value)
    {
        AddFile(name, (stream, ct) => JsonSerializer.SerializeAsync(stream, value, options, ct));
    }

    public void AddFile(string name, Func<Stream, CancellationToken, Task> write)
    {
        _files.Add(new Entry(Path.Combine(directory, name), write));
    }

    public async Task SaveAsync(CancellationToken ct)
    {
        var published = 0;
        try
        {
            // Wait for all writers to close, including when one fails. Cancellation
            // is safe up to this point. Finish or undo the replacements as a unit.
            await Task.WhenAll(_files.Select(file => file.StageAsync(ct)));
            ct.ThrowIfCancellationRequested();
            for (; published < _files.Count; published++)
                _files[published].Publish(keepOriginal: published < _files.Count - 1);
        }
        catch (Exception failure)
        {
            var errors = new List<Exception>();
            for (var i = published - 1; i >= 0; i--)
            {
                try { _files[i].Restore(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    errors.Add(e);
                }
            }

            if (errors.Count > 0)
                throw new IOException("Could not restore all inventory files after a failed save. Check retained rollback files.",
                    new AggregateException([failure, .. errors]));
            throw;
        }
        finally
        {
            foreach (var file in _files)
                file.Cleanup(committed: published == _files.Count);
        }
    }

    private sealed class Entry(string path, Func<Stream, CancellationToken, Task> serialize)
    {
        private readonly string _temporary = path + ".tmp";
        private bool _staged;
        private string? _backup;

        public async Task StageAsync(CancellationToken ct)
        {
            await using var stream = File.Create(_temporary);
            _staged = true;
            await serialize(stream, ct);
        }

        public void Publish(bool keepOriginal)
        {
            if (keepOriginal && File.Exists(path))
            {
                _backup = $"{path}.{Guid.NewGuid():N}.rollback";
                File.Replace(_temporary, path, _backup);
            }
            else
            {
                // Single-file saves and the last file need no rollback copy.
                File.Move(_temporary, path, overwrite: !keepOriginal);
            }
            _staged = false;
        }

        public void Restore()
        {
            if (_backup is null)
                File.Delete(path);
            else
                File.Move(_backup, path, overwrite: true);
        }

        public void Cleanup(bool committed)
        {
            // Never remove a recovery copy after a failed rollback, or turn a
            // committed save into a reported failure if cleanup alone fails.
            try
            {
                if (_staged) File.Delete(_temporary);
                if (committed && _backup is not null) File.Delete(_backup);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning("Failed to clean up an inventory write: {0}", e.Message);
            }
        }
    }
}
