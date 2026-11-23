using System.IO;
using System.Threading.Channels;

namespace ConsoleForge.Tui;

/// <summary>
/// Reads keys on a dedicated background thread and publishes them through a
/// channel. <see cref="Console.ReadKey(bool)"/> already decodes arrows and
/// function keys portably, so no platform input code is needed.
/// </summary>
public sealed class InputReader : IDisposable
{
    private readonly Channel<ConsoleKeyInfo> _keys = Channel.CreateUnbounded<ConsoleKeyInfo>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });

    private Thread? _thread;
    private volatile bool _stopping;

    public void Start()
    {
        if (_thread is not null)
        {
            return;
        }

        _thread = new Thread(Pump)
        {
            IsBackground = true,
            Name = "ConsoleForge.Input",
        };
        _thread.Start();
    }

    public bool TryRead(out ConsoleKeyInfo key) => _keys.Reader.TryRead(out key);

    public async Task<ConsoleKeyInfo?> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _keys.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _stopping = true;
        _keys.Writer.TryComplete();
    }

    private void Pump()
    {
        try
        {
            while (!_stopping)
            {
                var key = Console.ReadKey(intercept: true);
                if (!_keys.Writer.TryWrite(key))
                {
                    break;
                }
            }
        }
        catch (InvalidOperationException)
        {
            // Input is redirected or the console went away.
        }
        catch (IOException)
        {
            // Terminal closed.
        }
        finally
        {
            _keys.Writer.TryComplete();
        }
    }
}
