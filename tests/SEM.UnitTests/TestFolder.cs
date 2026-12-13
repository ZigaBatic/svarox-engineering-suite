namespace SEM.Tests;

/// <summary>Začasna mapa za test (s šumniki in presledki, kot pri uporabniku); ob koncu se izbriše.</summary>
public sealed class TestFolder : IDisposable
{
    public TestFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SEM test " + Guid.NewGuid().ToString("N")[..8], "Dropbox", "01_Svarox Defence");
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }
    public string Root => System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(Path))!;

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public string CreateDir(params string[] parts)
    {
        var p = Combine(parts);
        Directory.CreateDirectory(p);
        return p;
    }

    public string CreateFile(string content, params string[] parts)
    {
        var p = Combine(parts);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        File.WriteAllText(p, content);
        return p;
    }

    /// <summary>Struktura iz inventure 12. 12. 2026 (samo mape in prazne datoteke predlog).</summary>
    public void CreateSvaroxStructure(string? at = null)
    {
        var baseDir = at ?? Path;
        string[] dirs =
        [
            "01_Projekti", "02_Knjižnica/01_Master_modeli", "02_Knjižnica/02_Templates", "02_Knjižnica/03_iLogic",
            "02_Knjižnica/05_Nastavitve_inventor/01_Design Data", "02_Knjižnica/05_Nastavitve_inventor/02_Material Database/02_Inventor",
            "02_Knjižnica/05_Nastavitve_inventor/03_Application Options", "02_Knjižnica/06_Projektna_predloga",
        ];
        foreach (var d in dirs) Directory.CreateDirectory(System.IO.Path.Combine(baseDir, d));
        foreach (var f in new[] { "Model_SVAROX.ipt", "Assembly_SVAROX.iam", "Drawing_SVAROX.idw" })
            File.WriteAllText(System.IO.Path.Combine(baseDir, "02_Knjižnica/02_Templates", f), "x");
        File.WriteAllText(System.IO.Path.Combine(baseDir, "02_Knjižnica/05_Nastavitve_inventor/02_Material Database/02_Inventor/SVAROX_Materials.adsklib"), "x");
    }

    public void Dispose()
    {
        try
        {
            // Knjižnične datoteke so samo za branje (D32) – sicer jih Directory.Delete ne pobriše.
            foreach (var f in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(Root, recursive: true);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
