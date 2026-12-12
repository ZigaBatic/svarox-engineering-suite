using System.Diagnostics;

namespace SEM.Logging;

public enum LogLevel { Trace, Debug, Info, Warning, Error, Critical }

/// <summary>Ena vrstica tehničnega loga (format: ARCHITECTURE.md, točka 7).</summary>
public sealed record LogEntry(DateTimeOffset Time, LogLevel Level, string Module, string Operation, string Message)
{
    public string? Project { get; init; }
    public string? Document { get; init; }
    public string? Result { get; init; }
    public long? DurationMs { get; init; }
    public Exception? Exception { get; init; }
}

public interface ISemLogger
{
    void Write(LogEntry entry);
}

/// <summary>Logger, ki ne zapiše ničesar (testi, zgodnji zagon).</summary>
public sealed class NullLogger : ISemLogger
{
    public static readonly NullLogger Instance = new();
    public void Write(LogEntry entry) { }
}

public static class LoggerExtensions
{
    public static void Info(this ISemLogger log, string module, string operation, string message) =>
        log.Write(new LogEntry(DateTimeOffset.Now, LogLevel.Info, module, operation, message));

    public static void Warning(this ISemLogger log, string module, string operation, string message) =>
        log.Write(new LogEntry(DateTimeOffset.Now, LogLevel.Warning, module, operation, message) { Result = "WARN" });

    public static void Error(this ISemLogger log, string module, string operation, string message, Exception? ex = null) =>
        log.Write(new LogEntry(DateTimeOffset.Now, LogLevel.Error, module, operation, message) { Result = "ERROR", Exception = ex });

    /// <summary>
    /// Časovno merjena operacija: ob Dispose zapiše rezultat in trajanje.
    /// Brez klica Complete() ali Fail() se zapiše kot napaka (operacija ni bila zaključena).
    /// </summary>
    public static OperationScope BeginOperation(this ISemLogger log, string module, string operation,
        string? project = null, string? document = null) => new(log, module, operation, project, document);
}

public sealed class OperationScope : IDisposable
{
    private readonly ISemLogger _log;
    private readonly string _module, _operation;
    private readonly string? _project, _document;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private string _result = "INCOMPLETE";
    private string _message = "Operacija ni bila zaključena.";
    private LogLevel _level = LogLevel.Error;
    private Exception? _exception;
    private bool _disposed;

    internal OperationScope(ISemLogger log, string module, string operation, string? project, string? document)
    {
        (_log, _module, _operation, _project, _document) = (log, module, operation, project, document);
    }

    public void Complete(string message = "") => (_result, _message, _level) = ("OK", message, LogLevel.Info);

    public void Fail(string message, Exception? ex = null) =>
        (_result, _message, _level, _exception) = ("ERROR", message, LogLevel.Error, ex);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _watch.Stop();
        _log.Write(new LogEntry(DateTimeOffset.Now, _level, _module, _operation, _message)
        {
            Project = _project,
            Document = _document,
            Result = _result,
            DurationMs = _watch.ElapsedMilliseconds,
            Exception = _exception,
        });
    }
}

/// <summary>Poslovni dogodek za Audit Trail (trajen zapis v bazi, ne rotira).</summary>
public sealed record AuditEvent(string Module, string Operation, string Result)
{
    public string? EntityType { get; init; }
    public string? EntityId { get; init; }
    public string? ProjectId { get; init; }
    public string? DocumentId { get; init; }
    /// <summary>Poljubni podatki – shranijo se kot JSON.</summary>
    public object? Details { get; init; }
}

public interface IAuditTrail
{
    void Record(AuditEvent auditEvent);
}
