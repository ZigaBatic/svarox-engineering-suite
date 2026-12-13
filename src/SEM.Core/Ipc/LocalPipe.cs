using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace SEM.Core.Ipc;

/// <summary>Zahteva med Engineering Managerjem in Add-Inom (D31). <see cref="Force"/> = potrjeno opozorilo.</summary>
public sealed record PipeRequest(string Command, string? ProjectId = null, bool Force = false, string? Path = null);

/// <summary>Odgovor: <see cref="Status"/> je eden od <see cref="PipeStatus"/>, <see cref="Message"/> besedilo za uporabnika.</summary>
public sealed record PipeResponse(string Status, string Message);

public static class PipeStatus
{
    public const string Ok = "OK";
    public const string NeedsConfirmation = "CONFIRM";
    public const string Blocked = "BLOCKED";
    public const string Error = "ERROR";
}

public static class PipeCommands
{
    /// <summary>Add-In: aktiviraj projekt (enako kot »Odpri projekt«).</summary>
    public const string ActivateProject = "ActivateProject";
    /// <summary>Aplikacija: prikaži okno in projekt (ProjectId neobvezen).</summary>
    public const string ShowProject = "ShowProject";
    /// <summary>Add-In: vstavi knjižnični kos (Path) v aktivni sestav – Place Component, kos na kurzorju (04d-2).</summary>
    public const string PlaceComponent = "PlaceComponent";
    /// <summary>Add-In: odpri knjižnični kos ali risbo (Path); datoteka je samo za branje (04d-2).</summary>
    public const string OpenLibraryDocument = "OpenLibraryDocument";
}

/// <summary>
/// Lokalni named pipe (D31): samo ta računalnik in samo trenutni uporabnik (PipeOptions.CurrentUserOnly),
/// ena zahteva in en odgovor (JSON v eni vrstici) na povezavo. Brez omrežja.
/// </summary>
public static class LocalPipe
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string InventorPipeName(string user) => $"SVAROX.SEM{ProfileSuffix}.Inventor.{Sanitize(user)}";
    public static string ApplicationPipeName(string user) => $"SVAROX.SEM{ProfileSuffix}.App.{Sanitize(user)}";

    /// <summary>Testni profil ima ločene pipe-e in mutex (D33), da se ne poveže s pravo aplikacijo.</summary>
    private static string ProfileSuffix => AppInfo.Profile is null ? "" : $".{AppInfo.Profile}";

    private static string Sanitize(string user) =>
        new(user.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_').ToArray());

    /// <summary>Pošlje zahtevo; null, če strežnik ne posluša (npr. Inventor ali aplikacija ne teče).</summary>
    public static async Task<PipeResponse?> SendAsync(string pipeName, PipeRequest request,
        TimeSpan connectTimeout, TimeSpan responseTimeout, CancellationToken ct = default)
    {
        await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await client.ConnectAsync(connectTimeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(responseTimeout);
        await WriteLineAsync(client, JsonSerializer.Serialize(request, Json), timeout.Token).ConfigureAwait(false);
        var line = await ReadLineAsync(client, timeout.Token).ConfigureAwait(false);
        return line is null ? null : JsonSerializer.Deserialize<PipeResponse>(line, Json);
    }

    /// <summary>
    /// Strežnik: sprejema povezave do preklica. Vsaka zahteva gre v <paramref name="handler"/> (klicatelj poskrbi
    /// za pravo nit, npr. UI); izjema v obdelavi postane odgovor ERROR – strežnik teče naprej.
    /// </summary>
    public static async Task ServeAsync(string pipeName, Func<PipeRequest, Task<PipeResponse>> handler, Action<Exception>? onError, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            try
            {
                server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            }
            catch (IOException ex)
            {
                // Ime je zasedeno (druga instanca) – ne poslušamo.
                onError?.Invoke(ex);
                return;
            }

            await using (server)
            {
                try
                {
                    await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    var line = await ReadLineAsync(server, ct).ConfigureAwait(false);
                    if (line is null) continue;

                    PipeResponse response;
                    try
                    {
                        var request = JsonSerializer.Deserialize<PipeRequest>(line, Json)
                                      ?? throw new InvalidDataException("Prazna zahteva.");
                        response = await handler(request).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        onError?.Invoke(ex);
                        response = new PipeResponse(PipeStatus.Error, ex.Message);
                    }
                    await WriteLineAsync(server, JsonSerializer.Serialize(response, Json), ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { return; }
                catch (IOException ex) { onError?.Invoke(ex); } // odjemalec je prekinil
            }
        }
    }

    private static async Task WriteLineAsync(PipeStream stream, string text, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(text + "\n");
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task<string?> ReadLineAsync(PipeStream stream, CancellationToken ct)
    {
        var buffer = new List<byte>();
        var one = new byte[1];
        while (true)
        {
            var n = await stream.ReadAsync(one, ct).ConfigureAwait(false);
            if (n == 0) return buffer.Count == 0 ? null : Encoding.UTF8.GetString(buffer.ToArray());
            if (one[0] == (byte)'\n') return Encoding.UTF8.GetString(buffer.ToArray());
            buffer.Add(one[0]);
            if (buffer.Count > 64 * 1024) throw new InvalidDataException("Zahteva je predolga.");
        }
    }
}
