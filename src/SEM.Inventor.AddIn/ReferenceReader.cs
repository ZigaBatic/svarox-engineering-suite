using System.Runtime.InteropServices;
using System.Text;
using Inventor;
using SEM.Projects.Documents;

namespace SEM.Inventor.AddIn;

/// <summary>
/// Reference odprtega dokumenta (03d, samo branje): vse datoteke prek File.ReferencedFileDescriptors (rekurzivno,
/// tudi manjkajoče), pojavitve in drevo prek ComponentOccurrences (samo sestav).
/// </summary>
internal static partial class ReferenceReader
{
    private const int MaxTreeLines = 1500;

    public sealed record Result(IReadOnlyList<ReferencedFile> Files, string Tree, bool TreeTruncated);

    public static Result Read(Document doc)
    {
        var occurrences = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var tree = new StringBuilder();
        var lines = 0;
        if (doc is AssemblyDocument asm)
            Walk(asm.ComponentDefinition.Occurrences, 0, occurrences, tree, ref lines);

        // Naloženi dokumenti: Part Number in Content Center.
        var loaded = new Dictionary<string, Document>(StringComparer.OrdinalIgnoreCase);
        foreach (Document d in doc.AllReferencedDocuments)
            if (!string.IsNullOrEmpty(d.FullFileName)) loaded.TryAdd(d.FullFileName, d);

        var files = new Dictionary<string, (bool Missing, string Name)>(StringComparer.OrdinalIgnoreCase);
        Collect(doc.File, files, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        var result = files.Select(kv =>
        {
            loaded.TryGetValue(kv.Key, out var d);
            return new ReferencedFile(kv.Key, kv.Value.Missing, IsContentCenter(d), PartNumber(d),
                occurrences.GetValueOrDefault(kv.Key));
        }).ToList();
        return new Result(result, tree.ToString(), lines >= MaxTreeLines);
    }

    private static void Collect(global::Inventor.File? file, Dictionary<string, (bool, string)> files, HashSet<string> visited)
    {
        if (file is null || !visited.Add(file.FullFileName)) return;
        foreach (FileDescriptor fd in file.ReferencedFileDescriptors)
        {
            var name = fd.FullFileName;
            if (fd.ReferenceMissing)
            {
                files[name] = (true, name);
                continue;
            }
            files.TryAdd(name, (false, name));
            global::Inventor.File? child = null;
            try { child = fd.ReferencedFile; }
            catch (COMException) { }
            Collect(child, files, visited);
        }
    }

    private sealed record Occ(ComponentOccurrence Item, string File, bool Missing, bool Suppressed, string? State)
    {
        public string Key => $"{File}|{Missing}|{Suppressed}|{State}";
    }

    /// <summary>
    /// Pojavitve se štejejo vse; v drevesu se enake komponente na isti ravni (ista datoteka, Model State, izključenost)
    /// združijo v eno vrstico »ime ×n«, poddrevo pa se izpiše enkrat.
    /// </summary>
    private static void Walk(System.Collections.IEnumerable occs, int depth, Dictionary<string, int> counts, StringBuilder? tree, ref int lines)
    {
        var items = new List<Occ>();
        foreach (ComponentOccurrence occ in occs)
        {
            string file;
            bool missing;
            try
            {
                var dd = occ.ReferencedDocumentDescriptor;
                missing = dd.ReferenceMissing;
                file = dd.ReferencedFileDescriptor.FullFileName;
            }
            catch (COMException) { file = "?"; missing = true; }
            string? state = null;
            try { state = occ.ActiveModelState; } catch (COMException) { }
            items.Add(new Occ(occ, file, missing, occ.Suppressed, state));
        }

        foreach (var group in items.GroupBy(o => o.Key))
        {
            var first = group.First();
            if (tree is not null && lines < MaxTreeLines)
            {
                var name = TrailingIndex().Replace(first.Item.Name, "");
                tree.Append(' ', depth * 2).Append(name)
                    .Append(group.Count() > 1 ? $" ×{group.Count()}" : "")
                    .Append(first.State is { Length: > 0 } st && st != "[Primary]" ? $"  ⟨{st}⟩" : "")
                    .Append(first.Suppressed ? " [izključen]" : "")
                    .Append(first.Missing ? " [MANJKA]" : "")
                    .AppendLine();
                lines++;
            }

            var printed = false;
            foreach (var o in group)
            {
                counts[o.File] = counts.GetValueOrDefault(o.File) + 1;
                if (o.Suppressed || o.Missing || o.Item.DefinitionDocumentType != DocumentTypeEnum.kAssemblyDocumentObject) continue;
                ComponentOccurrencesEnumerator? subs = null;
                try { subs = o.Item.SubOccurrences; } catch (COMException) { }
                if (subs is null) continue;
                Walk(subs, depth + 1, counts, printed ? null : tree, ref lines);
                printed = true;
            }
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@":\d+$")]
    private static partial System.Text.RegularExpressions.Regex TrailingIndex();

    private static bool IsContentCenter(Document? d)
    {
        try { return d is PartDocument p && p.ComponentDefinition.IsContentMember; }
        catch (COMException) { return false; }
    }

    private static string? PartNumber(Document? d)
    {
        if (d is null) return null;
        try { return d.PropertySets["Design Tracking Properties"]["Part Number"].Value?.ToString(); }
        catch (COMException) { return null; }
    }
}
