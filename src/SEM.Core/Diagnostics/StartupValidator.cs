using System.Text.Json.Nodes;
using SEM.Core.Configuration;
using SEM.Core.Paths;

namespace SEM.Core.Diagnostics;

public enum DiagnosticSeverity { Ok, Warning, Error }

public sealed record DiagnosticItem(DiagnosticSeverity Severity, string Check, string Detail);

/// <summary>
/// Preverjanje ob zagonu (samo branje – nič ne ustvarja in ne spreminja): osnovna lokacija,
/// korenske mape, predloge in materialna knjižnica. Seznami so v konfiguraciji (Validation.*).
/// </summary>
public sealed class StartupValidator(SemConfiguration configuration, PathResolver resolver)
{
    public IReadOnlyList<DiagnosticItem> Run()
    {
        var items = new List<DiagnosticItem>();

        string storageRoot;
        try
        {
            storageRoot = resolver.ResolveKey(PathResolver.StorageRootKey);
        }
        catch (PathResolutionException ex)
        {
            items.Add(new(DiagnosticSeverity.Error, "Osnovna lokacija", ex.Message + " Nastavi jo v Nastavitvah."));
            return items;
        }

        if (!Directory.Exists(storageRoot))
        {
            items.Add(new(DiagnosticSeverity.Error, "Osnovna lokacija", $"Mapa ne obstaja: {storageRoot}"));
            return items;
        }
        items.Add(new(DiagnosticSeverity.Ok, "Osnovna lokacija", storageRoot));

        foreach (var key in configuration.GetStringList("Validation.RequiredFolders"))
            items.Add(CheckFolder(key, DiagnosticSeverity.Error));
        foreach (var key in configuration.GetStringList("Validation.OptionalFolders"))
            items.Add(CheckFolder(key, DiagnosticSeverity.Warning));

        if (configuration.GetNode("Validation.RequiredFiles") is JsonArray files)
        {
            foreach (var f in files.OfType<JsonObject>())
            {
                var rootKey = f["Root"]?.GetValue<string>();
                var name = f["File"]?.GetValue<string>();
                if (rootKey is null || name is null) continue;
                items.Add(CheckFile(rootKey, name));
            }
        }
        return items;
    }

    private DiagnosticItem CheckFolder(string key, DiagnosticSeverity missingSeverity)
    {
        try
        {
            var path = resolver.ResolveKey(key);
            return Directory.Exists(path)
                ? new(DiagnosticSeverity.Ok, key, path)
                : new(missingSeverity, key, $"Mapa ne obstaja: {path}");
        }
        catch (PathResolutionException ex)
        {
            return new(DiagnosticSeverity.Error, key, ex.Message);
        }
    }

    private DiagnosticItem CheckFile(string rootKey, string fileName)
    {
        try
        {
            var path = resolver.Resolve(rootKey, fileName);
            return File.Exists(path)
                ? new(DiagnosticSeverity.Ok, fileName, path)
                : new(DiagnosticSeverity.Error, fileName, $"Datoteka ne obstaja: {path}");
        }
        catch (PathResolutionException ex)
        {
            return new(DiagnosticSeverity.Error, fileName, ex.Message);
        }
    }
}
