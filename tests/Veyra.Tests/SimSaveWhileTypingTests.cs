using System;
using System.Threading;
using System.Threading.Tasks;
using Veyra.Labs.Simulated;
using Xunit;

namespace Veyra.Tests;

public sealed class SimSaveWhileTypingTests
{
    // The app saves and resets the machine from its own threads while the terminal may still be running a command.
    [Fact]
    public async Task The_machine_can_be_saved_and_put_back_while_commands_change_it()
    {
        SimMachine machine = new();
        SimState clean = machine.Export();
        using CancellationTokenSource stop = new();
        var typing = Task.Run(() =>
        {
            SimCommands shell = new(machine);
            for (int i = 0; !stop.IsCancellationRequested; i++)
            {
                shell.Run($"touch /tmp/file-{i % 500}");
            }
        }, TestContext.Current.CancellationToken);

        Exception? failure = Record.Exception(() =>
        {
            for (int i = 0; i < 3000; i++)
            {
                _ = machine.Export();
                if (i % 100 == 99)
                {
                    machine.Import(clean);
                }
            }
        });
        await stop.CancelAsync();
        await typing;

        Assert.Null(failure);
    }
}
