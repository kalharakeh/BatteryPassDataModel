// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Threading.Channels;

namespace BatteryPassWeb.Services;

/// <summary>
/// "Forgot password" mails go out after the page has answered: the post to the flow takes time only for an address that
/// has an account, so posting it before answering would tell a stranger which addresses have one (G5 review, timing).
/// A small bounded queue in the app, read by one background reader in order. The reader starts with the first mail and
/// is drained when the app stops. (The app's <c>Program.cs</c> is not this package's to change, so <see cref="AuthService"/>,
/// a singleton, owns the queue instead of a registered hosted service.)
/// </summary>
internal sealed class OneTimePasswordMailQueue : IDisposable, IAsyncDisposable
{
    // Author: Kassem Al-Harakeh.
    /// <summary>Mails waiting at most; a request that finds the queue full is recorded as a failed send.</summary>
    public const int Capacity = 256;

    private static readonly TimeSpan DrainTime = TimeSpan.FromSeconds(10);

    private readonly Channel<Func<CancellationToken, Task>> _channel = Channel.CreateBounded<Func<CancellationToken, Task>>(
        new BoundedChannelOptions(Capacity) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });

    private readonly CancellationTokenSource _stopping = new();
    private readonly object _gate = new();
    private Task? _reader;
    private int _waiting;

    /// <summary>Queues one delivery; false when the queue is full or closed (nothing was queued).</summary>
    public bool TryEnqueue(Func<CancellationToken, Task> deliver)
    {
        Interlocked.Increment(ref _waiting);
        if (!_channel.Writer.TryWrite(deliver))
        {
            Interlocked.Decrement(ref _waiting);
            return false;
        }

        if (_reader is null)
        {
            lock (_gate)
            {
                _reader ??= Task.Run(ReadAsync);
            }
        }

        return true;
    }

    /// <summary>Waits until every queued mail has been handled (the tests read the mails after it).</summary>
    public async Task IdleAsync(TimeSpan? timeout = null)
    {
        var until = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        while (Volatile.Read(ref _waiting) > 0 && DateTime.UtcNow < until)
        {
            await Task.Delay(10);
        }
    }

    private async Task ReadAsync()
    {
        await foreach (var deliver in _channel.Reader.ReadAllAsync())
        {
            try
            {
                await deliver(_stopping.Token);
            }
            catch (Exception)
            {
                // each delivery records its own failure; one that can't is never allowed to stop the others
            }
            finally
            {
                Interlocked.Decrement(ref _waiting);
            }
        }
    }

    public void Dispose()
    {
        _channel.Writer.TryComplete();
        try
        {
            _reader?.Wait(DrainTime);
        }
        catch (AggregateException)
        {
            // the reader never throws; a stop is not held up by it
        }

        _stopping.Cancel();
    }

    public async ValueTask DisposeAsync()
    {
        _channel.Writer.TryComplete();
        if (_reader is { } reader)
        {
            await Task.WhenAny(reader, Task.Delay(DrainTime));
        }

        _stopping.Cancel();
    }
}
