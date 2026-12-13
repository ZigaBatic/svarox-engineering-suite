using SEM.Core;
using SEM.Core.Paths;
using SEM.Database;

namespace SEM.Projects.Documents;

/// <summary>Kos v knjižnici s potmi do datotek (04d-2).</summary>
public sealed record LibraryItem(LibraryRow Row, string? Model, string? Drawing, string Group)
{
    public bool IsValid => Row.IsValid;
}

/// <summary>
/// Stran »Knjižnica« (04d-2): izdani kosi iz registra. Za vstavljanje in odpiranje se ponudijo samo veljavni kosi
/// (izdani, nezaklenjeni, datoteka v mapi skupine – ne v <c>_Revizije</c> ali <c>_Nadomesceni</c>). Samo branje.
/// </summary>
public sealed class LibraryService(PathResolver paths, IDatabaseProvider database)
{
    private readonly DocumentRepository _repo = new();

    public IReadOnlyList<LibraryItem> Items(bool includeSuperseded = false)
    {
        using var c = database.OpenConnection();
        var files = _repo.AllFiles(c).ToLookup(f => f.RevisionID);
        return _repo.LibraryItems(c, includeSuperseded).Select(r => ToItem(r, files[r.RevisionID])).ToList();
    }

    public IReadOnlyList<RevisionHistoryRow> History(string documentId)
    {
        using var c = database.OpenConnection();
        return _repo.RevisionHistory(c, documentId);
    }

    public IReadOnlyList<ChangeRecordRow> Changes(string documentId)
    {
        using var c = database.OpenConnection();
        return _repo.Changes(c, documentId);
    }

    /// <summary>
    /// Ali se datoteka sme vstaviti ali odpreti iz knjižnice (Add-In preveri zahtevo Engineering Managerja):
    /// mora biti model ali risba veljavnega kosa. Nadomeščeni kosi se ne ponudijo (D17).
    /// </summary>
    public Result<LibraryItem> Validate(string file, bool modelOnly)
    {
        var full = Path.GetFullPath(file);
        var item = Items().FirstOrDefault(i =>
            SamePath(i.Model, full) || (!modelOnly && SamePath(i.Drawing, full)));
        if (item is null)
            return Result.Failure<LibraryItem>("NOT_IN_LIBRARY",
                $"{Path.GetFileName(full)} ni veljaven kos knjižnice (ni izdan, je nadomeščen ali ni v registru).");
        var target = modelOnly ? item.Model : (SamePath(item.Model, full) ? item.Model : item.Drawing);
        if (target is null || !File.Exists(target))
            return Result.Failure<LibraryItem>("FILE_MISSING", $"Datoteka ne obstaja: {full}");
        return Result.Success(item);
    }

    private LibraryItem ToItem(LibraryRow r, IEnumerable<DocumentFileRow> files)
    {
        string? model = null, drawing = null;
        foreach (var f in files)
        {
            string path;
            try { path = paths.Resolve(f.RootKey, f.RelativePath); }
            catch (PathResolutionException) { continue; }
            var ext = Path.GetExtension(f.FileName).ToLowerInvariant();
            if (ext is ".ipt" or ".iam") model = path;
            else if (ext is ".idw" or ".dwg") drawing = path;
        }
        var group = r.LibraryRelativePath?.TrimEnd('/').Split('/').LastOrDefault() ?? "";
        return new LibraryItem(r, model, drawing, group);
    }

    private static bool SamePath(string? a, string b) =>
        a is not null && string.Equals(Path.GetFullPath(a), b, StringComparison.OrdinalIgnoreCase);
}
