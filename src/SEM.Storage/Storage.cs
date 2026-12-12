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
    /// <summary>Vsebina mape (imena map in datotek, brez poti).</summary>
    IReadOnlyList<string> ListEntries(string directory);
    /// <summary>Ustvari mapo (in manjkajoče nadrejene). Obstoječa mapa ni napaka.</summary>
    void CreateDirectory(string path);
    /// <summary>Kopira datoteko; cilj ne sme obstajati (nikoli ne prepiše).</summary>
    void CopyFile(string source, string target);
    /// <summary>Preimenuje/premakne mapo na istem nosilcu; cilj ne sme obstajati.</summary>
    void MoveDirectory(string source, string target);
    /// <summary>Preimenuje/premakne datoteko; cilj ne sme obstajati.</summary>
    void MoveFile(string source, string target);
    /// <summary>Datoteke v mapi (rekurzivno), ki jih ima odprte drug program (ni jih mogoče odpreti izključno).</summary>
    IReadOnlyList<string> FindLockedFiles(string directory);
    /// <summary>Izbriše datoteko. Klicatelj sme brisati samo datoteko, ki jo je sam ustvaril (razveljavitev).</summary>
    void DeleteFile(string path);
    /// <summary>ZIP arhiv mape (vključno z mapo samo); vrne število datotek v arhivu. Cilj ne sme obstajati.</summary>
    int CreateZip(string sourceDirectory, string zipFile);
    /// <summary>Izbriše mapo z vsebino. Klicatelj sme brisati samo mapo, ki jo je sam ustvaril (npr. začasno .tmp).</summary>
    void DeleteDirectory(string path);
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

    public IReadOnlyList<string> ListEntries(string directory) =>
        Directory.EnumerateFileSystemEntries(directory).Select(e => Path.GetFileName(e)).ToList();

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void CopyFile(string source, string target) => File.Copy(source, target, overwrite: false);

    public void MoveDirectory(string source, string target)
    {
        if (Directory.Exists(target) || File.Exists(target))
            throw new IOException($"Cilj že obstaja: {target}");
        // Dropbox/antivirus lahko novo mapo za trenutek zaklene – nekaj kratkih ponovitev.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(source, target);
                return;
            }
            catch (Exception ex) when (attempt < 5 && ex is IOException or UnauthorizedAccessException && !Directory.Exists(target))
            {
                Thread.Sleep(200 * attempt);
            }
        }
    }

    public void MoveFile(string source, string target) => File.Move(source, target, overwrite: false);

    public IReadOnlyList<string> FindLockedFiles(string directory)
    {
        var locked = new List<string>();
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            try
            {
                // Branje brez deljenja: ne uspe, če ima datoteko odprto katerikoli drug program (tudi samo za branje).
                using var _ = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
            }
            catch (IOException) { locked.Add(file); }
            catch (UnauthorizedAccessException) { locked.Add(file); }
        }
        return locked;
    }

    public void DeleteFile(string path) => File.Delete(path);

    public int CreateZip(string sourceDirectory, string zipFile)
    {
        if (File.Exists(zipFile)) throw new IOException($"Arhiv že obstaja: {zipFile}");
        Directory.CreateDirectory(Path.GetDirectoryName(zipFile)!);
        System.IO.Compression.ZipFile.CreateFromDirectory(sourceDirectory, zipFile, System.IO.Compression.CompressionLevel.Fastest, includeBaseDirectory: true);
        using var zip = System.IO.Compression.ZipFile.OpenRead(zipFile);
        return zip.Entries.Count(e => !e.FullName.EndsWith('/'));
    }

    public void DeleteDirectory(string path) => Directory.Delete(path, recursive: true);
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
