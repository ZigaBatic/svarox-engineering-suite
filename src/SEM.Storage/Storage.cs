using System.Security.Cryptography;
using System.Text.Json.Nodes;
using SEM.Core;
using SEM.Core.Configuration;
using SEM.Core.Paths;

namespace SEM.Storage;

/// <summary>Dostop do datotek. Prva izvedba: lokalni disk ali UNC pot (kasneje strežnik – SRS Local First).</summary>
public interface IStorageProvider
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken = default);
    /// <summary>Preveri pravico pisanja z ustvarjanjem in brisanjem začasne datoteke.</summary>
    Result CheckWritable(string directory);
}

public sealed class LocalFileStorage : IStorageProvider
{
    public bool FileExists(string path) => File.Exists(path);
    public bool DirectoryExists(string path) => Directory.Exists(path);

    public async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken = default)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        var hash = await SHA256.HashDataAsync(fs, cancellationToken);
        return Convert.ToHexStringLower(hash);
    }

    public Result CheckWritable(string directory)
    {
        var probe = Path.Combine(directory, $".sem_write_test_{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(probe, "SVAROX");
            File.Delete(probe);
            return Result.Success();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result.Failure("STORAGE_NOT_WRITABLE", $"V mapo ni mogoče pisati: {directory} ({ex.Message})");
        }
    }
}

public enum RelinkIssueKind { Missing, ChecksumMismatch, UnresolvableRoot }

public sealed record RelinkIssue(RegisteredFile File, string? AbsolutePath, RelinkIssueKind Kind, string Detail);

public sealed record RelinkReport(int Checked, IReadOnlyList<RelinkIssue> Issues)
{
    public bool IsClean => Issues.Count == 0;
}

/// <summary>
/// »Relink« (SRS 7, 34): po premiku osnovne lokacije preveri, ali so vse registrirane datoteke
/// dosegljive in nespremenjene. Samo bere – ničesar ne premika ali popravlja.
/// </summary>
public sealed class RelinkChecker(IStorageProvider storage, PathResolver resolver)
{
    public async Task<RelinkReport> CheckAsync(IEnumerable<RegisteredFile> files, bool verifyChecksums,
        CancellationToken cancellationToken = default)
    {
        var issues = new List<RelinkIssue>();
        var count = 0;
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            count++;
            string path;
            try { path = resolver.Resolve(file.RootKey, file.RelativePath); }
            catch (PathResolutionException ex)
            {
                issues.Add(new(file, null, RelinkIssueKind.UnresolvableRoot, ex.Message));
                continue;
            }
            if (!storage.FileExists(path))
            {
                issues.Add(new(file, path, RelinkIssueKind.Missing, "Datoteka ne obstaja."));
                continue;
            }
            if (verifyChecksums && !string.IsNullOrEmpty(file.Sha256))
            {
                var actual = await storage.ComputeSha256Async(path, cancellationToken);
                if (!string.Equals(actual, file.Sha256, StringComparison.OrdinalIgnoreCase))
                    issues.Add(new(file, path, RelinkIssueKind.ChecksumMismatch, $"SHA-256 se ne ujema ({actual})."));
            }
        }
        return new RelinkReport(count, issues);
    }
}

public sealed record StorageRootChange(string? OldRoot, string NewRoot, string? MachineConfigBackup, IReadOnlyList<string> Warnings);

/// <summary>
/// Sprememba osnovne lokacije (StorageRoot) – ena vrednost v machine.json.
/// Mape se ne premikajo, ne ustvarjajo in ne brišejo; manjkajoče podmape so samo opozorila.
/// </summary>
public sealed class StorageRootService(ConfigurationStore store, IStorageProvider storage)
{
    public Result<StorageRootChange> Change(string newRoot, SemConfiguration current)
    {
        if (string.IsNullOrWhiteSpace(newRoot))
            return Result.Failure<StorageRootChange>("STORAGE_ROOT_EMPTY", "Osnovna lokacija ni izbrana.");
        if (!Path.IsPathFullyQualified(PathResolver.ToNative(newRoot)))
            return Result.Failure<StorageRootChange>("STORAGE_ROOT_RELATIVE", $"Osnovna lokacija mora biti absolutna pot: {newRoot}");

        var normalized = PathResolver.Normalize(newRoot);
        if (!storage.DirectoryExists(normalized))
            return Result.Failure<StorageRootChange>("STORAGE_ROOT_NOT_FOUND", $"Mapa ne obstaja: {normalized}");
        var writable = storage.CheckWritable(normalized);
        if (writable.IsFailure)
            return Result.Failure<StorageRootChange>(writable.Error!.Code, writable.Error.Message);

        // Opozorila: ali nova lokacija vsebuje pričakovano strukturo?
        var keys = new Dictionary<string, string?>(current.TopLevelStrings()) { [PathResolver.StorageRootKey] = normalized };
        var resolver = new PathResolver(keys);
        var warnings = new List<string>();
        foreach (var key in current.GetStringList("Validation.RequiredFolders"))
        {
            try
            {
                var p = resolver.ResolveKey(key);
                if (!storage.DirectoryExists(p)) warnings.Add($"{key}: mapa ne obstaja ({p})");
            }
            catch (PathResolutionException ex) { warnings.Add($"{key}: {ex.Message}"); }
        }

        var backup = store.SetMachineValue(PathResolver.StorageRootKey, JsonValue.Create(normalized));
        return Result.Success(new StorageRootChange(current.StorageRoot, normalized, backup, warnings));
    }
}
