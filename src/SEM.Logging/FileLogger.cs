using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace SEM.Logging;

/// <summary>
/// Tehnični log v datoteke SEM_yyyy-MM-dd.log (en dan = ena datoteka).
/// Več procesov (aplikacija in Add-In) lahko piše hkrati – datoteka se odpre z deljenim dostopom.
/// Housekeep: datoteke, starejše od hrambe, se dodajo v Archive\SEM_yyyy-MM.zip in nato izbrišejo.
/// </summary>
public sealed class FileLogger : ISemLogger
{
    public const string FilePrefix = "SEM_";
    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    private readonly object _sync = new();
    private readonly string _user;
    private readonly string _version;
    private readonly TimeProvider _time;

    public FileLogger(string logsDirectory, string user, string version, LogLevel minimumLevel = LogLevel.Info, TimeProvider? time = null)
    {
        LogsDirectory = Path.GetFullPath(logsDirectory);
        _user = user;
        _version = version;
        MinimumLevel = minimumLevel;
        _time = time ?? TimeProvider.System;
        Directory.CreateDirectory(LogsDirectory);
    }

    public string LogsDirectory { get; }
    public string ArchiveDirectory => Path.Combine(LogsDirectory, "Archive");
    public LogLevel MinimumLevel { get; set; }

    public string CurrentFile => FileFor(DateOnly.FromDateTime(_time.GetLocalNow().DateTime));

    public string FileFor(DateOnly day) => Path.Combine(LogsDirectory, $"{FilePrefix}{day:yyyy-MM-dd}.log");

    public void Write(LogEntry entry)
    {
        if (entry.Level < MinimumLevel) return;
        var text = Format(entry);
        lock (_sync)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    using var fs = new FileStream(CurrentFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    var bytes = Utf8.GetBytes(text);
                    fs.Write(bytes, 0, bytes.Length);
                    return;
                }
                catch (IOException) when (attempt < 5)
                {
                    Thread.Sleep(20 * attempt); // drug proces ravno piše
                }
                catch (Exception)
                {
                    return; // log ne sme zrušiti programa
                }
            }
        }
    }

    /// <summary>čas | nivo | verzija | modul | operacija | uporabnik | projekt | dokument | rezultat | trajanje ms | sporočilo</summary>
    public string Format(LogEntry e)
    {
        var sb = new StringBuilder();
        sb.Append(e.Time.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture)).Append(" | ")
          .Append(e.Level.ToString().ToUpperInvariant()).Append(" | ")
          .Append(_version).Append(" | ")
          .Append(Clean(e.Module)).Append(" | ")
          .Append(Clean(e.Operation)).Append(" | ")
          .Append(Clean(_user)).Append(" | ")
          .Append(Clean(e.Project)).Append(" | ")
          .Append(Clean(e.Document)).Append(" | ")
          .Append(Clean(e.Result)).Append(" | ")
          .Append(e.DurationMs?.ToString(CultureInfo.InvariantCulture) ?? "").Append(" | ")
          .Append(e.Message.Replace("\r", "").Replace("\n", " ⏎ "))
          .Append(Environment.NewLine);
        if (e.Exception is not null)
            sb.Append("    ").Append(e.Exception.ToString().Replace("\n", "\n    ")).Append(Environment.NewLine);
        return sb.ToString();
    }

    private static string Clean(string? s) => string.IsNullOrEmpty(s) ? "-" : s.Replace('|', '/').Replace('\n', ' ').Replace('\r', ' ');

    /// <summary>Arhivira datoteke, starejše od <paramref name="retentionDays"/> dni. Vrne imena arhiviranih datotek.</summary>
    public IReadOnlyList<string> Housekeep(int retentionDays)
    {
        var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
        var archived = new List<string>();
        foreach (var file in Directory.EnumerateFiles(LogsDirectory, FilePrefix + "*.log"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (!DateOnly.TryParseExact(name[FilePrefix.Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                continue;
            if (today.DayNumber - day.DayNumber <= retentionDays)
                continue;
            try
            {
                Directory.CreateDirectory(ArchiveDirectory);
                var zipPath = Path.Combine(ArchiveDirectory, $"{FilePrefix}{day:yyyy-MM}.zip");
                using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Update))
                {
                    var entryName = Path.GetFileName(file);
                    zip.GetEntry(entryName)?.Delete();
                    zip.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
                }
                File.Delete(file);
                archived.Add(Path.GetFileName(file));
            }
            catch (IOException)
            {
                // datoteka je zaklenjena – poskusi ob naslednjem zagonu
            }
        }
        return archived;
    }

    /// <summary>Zadnjih <paramref name="maxLines"/> vrstic današnjega loga (za pregled v aplikaciji).</summary>
    public IReadOnlyList<string> ReadTail(int maxLines)
    {
        var file = CurrentFile;
        if (!File.Exists(file)) return [];
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs, Utf8);
        var queue = new Queue<string>(maxLines);
        while (reader.ReadLine() is { } line)
        {
            if (queue.Count == maxLines) queue.Dequeue();
            queue.Enqueue(line);
        }
        return queue.ToList();
    }
}
