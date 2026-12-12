using SEM.Core.Ipc;
using Xunit;

namespace SEM.UnitTests;

/// <summary>Lokalni pipe (D31): zahteva/odgovor, strežnik ne teče, napaka v obdelavi.</summary>
public class LocalPipeTests
{
    private static string Name() => $"SVAROX.SEM.Test.{Guid.NewGuid():N}";
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(2);

    [Fact]
    public async Task Request_and_response_round_trip()
    {
        var name = Name();
        using var cts = new CancellationTokenSource();
        var server = LocalPipe.ServeAsync(name,
            r => Task.FromResult(new PipeResponse(PipeStatus.Ok, $"{r.Command}:{r.ProjectId}:{r.Force}")), null, cts.Token);

        var a = await LocalPipe.SendAsync(name, new PipeRequest(PipeCommands.ActivateProject, "abc", true), Short, Short);
        var b = await LocalPipe.SendAsync(name, new PipeRequest(PipeCommands.ShowProject), Short, Short);

        Assert.Equal(new PipeResponse(PipeStatus.Ok, "ActivateProject:abc:True"), a);
        Assert.Equal(PipeStatus.Ok, b!.Status);
        cts.Cancel();
        await server;
    }

    [Fact]
    public async Task No_server_returns_null()
    {
        Assert.Null(await LocalPipe.SendAsync(Name(), new PipeRequest(PipeCommands.ShowProject), TimeSpan.FromMilliseconds(200), Short));
    }

    [Fact]
    public async Task Handler_exception_becomes_error_response_and_server_keeps_running()
    {
        var name = Name();
        using var cts = new CancellationTokenSource();
        var server = LocalPipe.ServeAsync(name,
            r => r.ProjectId == "x" ? throw new InvalidOperationException("Napaka") : Task.FromResult(new PipeResponse(PipeStatus.Ok, "ok")),
            null, cts.Token);

        Assert.Equal(new PipeResponse(PipeStatus.Error, "Napaka"), await LocalPipe.SendAsync(name, new PipeRequest("X", "x"), Short, Short));
        Assert.Equal(PipeStatus.Ok, (await LocalPipe.SendAsync(name, new PipeRequest("X", "y"), Short, Short))!.Status);
        cts.Cancel();
        await server;
    }

    [Fact]
    public void Pipe_names_are_per_user_and_safe()
    {
        Assert.Equal("SVAROX.SEM.App.DOMENA_Ziga", LocalPipe.ApplicationPipeName(@"DOMENA\Ziga"));
        Assert.NotEqual(LocalPipe.ApplicationPipeName("a"), LocalPipe.InventorPipeName("a"));
    }
}
