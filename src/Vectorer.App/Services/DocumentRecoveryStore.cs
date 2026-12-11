using System.Text.Json;

namespace Vectorer.App.Services;

internal sealed record RecoveryContents(string Svg, string? ProtectedSource);

internal sealed class DocumentRecoveryStore(string directory)
{
    public RecoveryLease Create()
    {
        Directory.CreateDirectory(directory);
        return OpenLease(Path.Combine(directory, $"{Guid.NewGuid():N}.json"), FileMode.CreateNew);
    }

    public RecoveryLease? FindLatest()
    {
        if (!Directory.Exists(directory)) return null;
        foreach (var file in Directory.EnumerateFiles(directory, "*.json").OrderByDescending(File.GetLastWriteTimeUtc))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out _)) continue;
            RecoveryLease lease;
            try { lease = OpenLease(file, FileMode.OpenOrCreate); }
            catch (IOException) { continue; } // A different instance may still own the snapshot.
            if (File.Exists(file)) return lease;
            lease.Dispose();
        }
        return null;
    }

    private static RecoveryLease OpenLease(string path, FileMode mode)
    {
        var lockPath = Path.ChangeExtension(path, ".lock");
        return new RecoveryLease(path, lockPath, new FileStream(lockPath, mode, FileAccess.ReadWrite, FileShare.None));
    }
}

internal sealed class RecoveryLease(string path, string lockPath, FileStream fileLock) : IDisposable
{
    public DateTimeOffset SavedAt => File.GetLastWriteTimeUtc(path);

    public Task WriteAsync(RecoveryContents contents) =>
        AtomicFileSave.WriteAsync(path, stream => JsonSerializer.SerializeAsync(stream, contents));

    public async Task<RecoveryContents?> ReadAsync()
    {
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<RecoveryContents>(stream);
    }

    public void Delete()
    {
        File.Delete(path);
        Dispose();
        File.Delete(lockPath);
    }

    public void Dispose() => fileLock.Dispose();
}
