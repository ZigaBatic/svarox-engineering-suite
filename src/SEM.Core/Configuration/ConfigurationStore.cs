using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SEM.Core.Configuration;

/// <summary>
/// Zapis lokalnih plasti (machine.json, user.json). Pred vsakim prepisom varnostna kopija,
/// zapis prek začasne datoteke (ob napaki ostane stara datoteka cela).
/// </summary>
public sealed class ConfigurationStore(SemLocations locations, TimeProvider? time = null)
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // šumniki berljivi
    };

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Nastavi en ključ v machine.json. Vrne pot varnostne kopije (null, če datoteke prej ni bilo).</summary>
    public string? SetMachineValue(string key, JsonNode? value) => SetValue(locations.MachineConfigFile, key, value);

    /// <summary>Nastavi en ključ v user.json.</summary>
    public string? SetUserValue(string key, JsonNode? value) => SetValue(locations.UserConfigFile, key, value);

    private string? SetValue(string file, string key, JsonNode? value)
    {
        var obj = ConfigurationLoader.ReadObject(file) ?? new JsonObject { ["SchemaVersion"] = 1 };
        SetPath(obj, key, value);
        var backup = Backup(file);
        WriteAtomic(file, obj);
        return backup;
    }

    private static void SetPath(JsonObject obj, string key, JsonNode? value)
    {
        var parts = key.Split('.');
        var current = obj;
        foreach (var part in parts[..^1])
        {
            if (current[part] is not JsonObject next)
            {
                next = new JsonObject();
                current[part] = next;
            }
            current = next;
        }
        current[parts[^1]] = value?.DeepClone();
    }

    /// <summary>Kopija v Configuration\Backup\&lt;ime&gt;_yyyyMMdd_HHmmss_fff.json.</summary>
    public string? Backup(string file)
    {
        if (!File.Exists(file)) return null;
        Directory.CreateDirectory(locations.ConfigBackupDir);
        var stamp = _time.GetLocalNow().ToString("yyyyMMdd_HHmmss_fff");
        var target = Path.Combine(locations.ConfigBackupDir, $"{Path.GetFileNameWithoutExtension(file)}_{stamp}.json");
        File.Copy(file, target, overwrite: false);
        return target;
    }

    public static void WriteAtomic(string file, JsonObject obj)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, obj.ToJsonString(WriteOptions), new UTF8Encoding(false));
        // Preverjanje: zapisano mora biti berljivo, preden zamenja obstoječo datoteko.
        _ = ConfigurationLoader.ReadObject(tmp) ?? throw new ConfigurationException($"Zapis ni uspel: {tmp}");
        File.Move(tmp, file, overwrite: true);
    }
}
