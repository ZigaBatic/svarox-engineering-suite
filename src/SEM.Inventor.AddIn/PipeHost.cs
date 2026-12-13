using System.Windows.Forms;
using SEM.Core.Ipc;
using SEM.Logging;

namespace SEM.Inventor.AddIn;

/// <summary>
/// Strežnik zahtev iz Engineering Managerja (03e, D31). Pipe posluša v ozadju, Inventor API pa se kliče
/// samo na glavni niti Inventorja (skrit Control na tej niti → Invoke).
/// </summary>
internal sealed class PipeHost : IDisposable
{
    private const string Module = AddInContext.Module;
    private readonly AddInContext _context;
    private readonly Control _ui;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;

    public PipeHost(AddInContext context)
    {
        _context = context;
        _ui = new Control();
        _ui.CreateControl(); // ročaj na niti Inventorja
        var name = LocalPipe.InventorPipeName(context.User.Account);
        _loop = Task.Run(() => LocalPipe.ServeAsync(name, Handle,
            ex => context.Logger.Warning(Module, "Pipe", ex.Message), _cts.Token));
        context.Logger.Info(Module, "Pipe", $"Posluša: {name}");
    }

    private Task<PipeResponse> Handle(PipeRequest request)
    {
        Func<PipeResponse>? action = request switch
        {
            { Command: PipeCommands.ActivateProject, ProjectId: { Length: > 0 } id } =>
                () => Commands.ActivateProject(_context, id, request.Force, "Engineering Manager"),
            { Command: PipeCommands.PlaceComponent, Path: { Length: > 0 } path } =>
                () => LibraryCommands.PlaceComponent(_context, path),
            { Command: PipeCommands.OpenLibraryDocument, Path: { Length: > 0 } path } =>
                () => LibraryCommands.Open(_context, path),
            _ => null,
        };
        if (action is null)
            return Task.FromResult(new PipeResponse(PipeStatus.Error, $"Neznan ukaz: {request.Command}"));
        var response = (PipeResponse)_ui.Invoke(action);
        // D36: po aktivaciji ponudi sestav projekta – asinhrono, da Engineering Manager dobi odgovor takoj.
        if (request.Command == PipeCommands.ActivateProject && response.Status == PipeStatus.Ok && request.ProjectId is { } activated)
            _ui.BeginInvoke(() => ProjectAssemblyCommands.OfferIfMissing(_context, activated));
        return Task.FromResult(response);
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _loop.Wait(TimeSpan.FromSeconds(2)); }
        catch (AggregateException) { }
        _ui.Dispose();
        _cts.Dispose();
    }
}
