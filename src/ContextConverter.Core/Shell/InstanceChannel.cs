using System.IO.Pipes;

namespace ContextConverter.Core.Shell;

/// <summary>
/// Explorer can start one process per selected file. The first owns the channel; the rest send it their files and exit.
/// </summary>
public sealed class InstanceChannel : IDisposable
{
    private const int Listeners = 4;
    private static readonly TimeSpan ClientLimit = TimeSpan.FromSeconds(5);

    private readonly Mutex _ownership;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task[] _listeners;

    private InstanceChannel(Mutex ownership, string name, Action<Selection> received)
    {
        _ownership = ownership;
        _listeners = [.. Enumerable.Range(0, Listeners).Select(_ => Task.Run(() => ListenAsync(name, received)))];
    }

    /// <returns>Null if another instance is the owner.</returns>
    public static InstanceChannel? TryBecomeOwner(string name, Action<Selection> received)
    {
        // Ownership is the mutex existing, not being held, so it isn't tied to one thread.
        var mutex = new Mutex(initiallyOwned: false, name, out var createdNew);
        if (createdNew) return new InstanceChannel(mutex, name, received);
        mutex.Dispose();
        return null;
    }

    /// <returns>True once the owner has taken the files.</returns>
    public static bool Send(string name, Selection selection, TimeSpan timeout)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(timeout);
            using var writer = new BinaryWriter(new BufferedStream(pipe, 1 << 16), System.Text.Encoding.UTF8);
            writer.Write((int)selection.Action);
            writer.Write(selection.IsWhole);
            writer.Write(selection.Files.Count);
            foreach (var file in selection.Files) writer.Write(file);
            writer.Flush();
            return pipe.ReadByte() == 1;
        }
        catch (Exception e) when (e is TimeoutException or IOException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        Task.WaitAll(_listeners);
        _ownership.Dispose();
        _stop.Dispose();
    }

    private async Task ListenAsync(string name, Action<Selection> received)
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_stop.Token);

                // Closing the pipe frees this listener if a client connects and then hangs.
                using var limit = new CancellationTokenSource(ClientLimit);
                using var _ = limit.Token.Register(pipe.Dispose);
                using var reader = new BinaryReader(pipe, System.Text.Encoding.UTF8, leaveOpen: true);
                var action = (ActionId)reader.ReadInt32();
                var isWhole = reader.ReadBoolean();
                var files = new List<string>();
                for (var left = reader.ReadInt32(); left > 0; left--) files.Add(reader.ReadString());
                if (!Enum.IsDefined(action)) continue;
                received(new Selection(action, files, isWhole));
                pipe.WriteByte(1);
                pipe.WaitForPipeDrain();
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                // That client went away; keep listening for others.
            }
        }
    }
}
