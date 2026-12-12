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
        if (request.Command != PipeCommands.ActivateProject || string.IsNullOrEmpty(request.ProjectId))
            return Task.FromResult(new PipeResponse(PipeStatus.Error, $"Neznan ukaz: {request.Command}"));

        var response = (PipeResponse)_ui.Invoke(() =>
            Commands.ActivateProject(_context, request.ProjectId, request.Force, "Engineering Manager"));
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
