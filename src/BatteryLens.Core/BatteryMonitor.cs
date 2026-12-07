namespace BatteryLens.Core;

/// <summary>
/// Polls a data source, remembers which batteries exist, and reports what changed.
/// Raises <see cref="Updated"/> on a thread-pool thread; the UI marshals it.
/// </summary>
public sealed class BatteryMonitor : IDisposable
{
    private readonly IBatteryDataSource _source;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private readonly Dictionary<string, int> _numbers = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, BatteryState> _current = new(StringComparer.OrdinalIgnoreCase);

    private Task<MonitorUpdate>? _inFlight;
    private Task<MonitorUpdate>? _queued;
    private Task<BatterySnapshot>? _hardwareRead;
    private CancellationTokenSource? _loopCts;
    private CancellationTokenSource _wake = new();
    private TimeSpan _interval = TimeSpan.FromSeconds(5);
    private bool _first = true;
    private volatile bool _disposed;

    public BatteryMonitor(IBatteryDataSource source, TimeProvider? timeProvider = null)
    {
        _source = source;
        _time = timeProvider ?? TimeProvider.System;
    }

    public event EventHandler<MonitorUpdate>? Updated;

    public IBatteryDataSource Source => _source;

    /// <summary>How long one read of all batteries may take before it counts as failed.</summary>
    public TimeSpan ReadTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Time between automatic refreshes. A change takes effect at once.</summary>
    public TimeSpan Interval
    {
        get => _interval;
        set
        {
            _interval = value < TimeSpan.FromMilliseconds(100) ? TimeSpan.FromMilliseconds(100) : value;
            CancellationTokenSource old;
            lock (_gate)
            {
                old = _wake;
                _wake = new CancellationTokenSource();
            }
            old.Cancel();
            old.Dispose();
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_loopCts is not null || _disposed) return;
            _loopCts = new CancellationTokenSource();
            _ = LoopAsync(_loopCts.Token);
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _loopCts;
            _loopCts = null;
        }
        cts?.Cancel();
        cts?.Dispose();
    }

    /// <summary>
    /// Refreshes now. If a refresh is already running, one more is queued behind it, so a change
    /// that happened during the running read is always picked up. Never throws for read errors.
    /// </summary>
    public Task<MonitorUpdate> RefreshNowAsync()
    {
        lock (_gate)
        {
            if (_inFlight is { IsCompleted: false } running)
            {
                // Task.Run keeps the queued work off the caller's thread and outside this lock,
                // so _queued is always assigned before the queued refresh can clear it.
                return _queued ??= Task.Run(() => QueueAfterAsync(running));
            }
            return _inFlight = Task.Run(RefreshCoreAsync);
        }
    }

    private async Task<MonitorUpdate> QueueAfterAsync(Task running)
    {
        try { await running.ConfigureAwait(false); } catch { /* reported by that refresh */ }
        Task<MonitorUpdate> next;
        lock (_gate)
        {
            _queued = null;
            next = _inFlight = Task.Run(RefreshCoreAsync);
        }
        return await next.ConfigureAwait(false);
    }

    private async Task LoopAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try { await RefreshNowAsync().ConfigureAwait(false); } catch { /* keep polling */ }

            CancellationToken wake;
            lock (_gate) wake = _wake.Token;
            try
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, wake);
                await Task.Delay(_interval, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Either stopping, or the interval changed and the wait restarts.
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private async Task<MonitorUpdate> RefreshCoreAsync()
    {
        await _oneAtATime.WaitAsync().ConfigureAwait(false);
        try
        {
            BatterySnapshot? snapshot = null;
            string? error = null;
            try
            {
                // Battery queries cannot be cancelled once a driver hangs. While an earlier read is
                // still stuck, wait on that same read again instead of starting another thread.
                var read = _hardwareRead;
                if (read is null || read.IsCompleted)
                {
                    var cts = new CancellationTokenSource(ReadTimeout);
                    read = _hardwareRead = _source.ReadAsync(cts.Token);
                    _ = read.ContinueWith(_ => cts.Dispose(), TaskScheduler.Default);
                }
                snapshot = await read.WaitAsync(ReadTimeout).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
                error = "The batteries did not answer in time.";
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }

            MonitorUpdate update;
            lock (_gate)
            {
                update = Apply(snapshot, error, _time.GetLocalNow());
            }

            if (!_disposed) Updated?.Invoke(this, update);
            return update;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    private MonitorUpdate Apply(BatterySnapshot? snapshot, string? error, DateTimeOffset now)
    {
        // "First" stays true until a read succeeds, so batteries found after a failed start are
        // not announced as newly connected.
        var first = _first;
        if (snapshot is not null) _first = false;

        if (snapshot is null)
        {
            // The whole read failed: keep what we had, marked stale.
            var kept = new Dictionary<string, BatteryState>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, state) in _current)
                kept[id] = state with { IsStale = true, LastError = error };
            _current = kept;
            return new MonitorUpdate(Ordered(kept), null, now, [], [], error, first);
        }

        var next = new Dictionary<string, BatteryState>(StringComparer.OrdinalIgnoreCase);
        var added = new List<BatteryState>();

        foreach (var result in snapshot.Batteries.OrderBy(b => b.DeviceId, StringComparer.OrdinalIgnoreCase))
        {
            if (next.ContainsKey(result.DeviceId)) continue;

            if (!_numbers.TryGetValue(result.DeviceId, out var number))
            {
                number = _numbers.Count + 1;
                _numbers[result.DeviceId] = number;
            }

            _current.TryGetValue(result.DeviceId, out var previous);

            BatteryState state = result.Reading is not null
                ? new BatteryState(result.DeviceId, number, result.Reading, now, false, null)
                : new BatteryState(result.DeviceId, number, previous?.Reading, previous?.ReadingTime, true,
                    result.Error ?? "The battery did not respond.");

            next[result.DeviceId] = state;
            if (previous is null) added.Add(state);
        }

        var removed = _current.Values.Where(s => !next.ContainsKey(s.DeviceId)).OrderBy(s => s.Number).ToList();
        _current = next;
        return new MonitorUpdate(Ordered(next), snapshot.System, now, added, removed, null, first);
    }

    private static IReadOnlyList<BatteryState> Ordered(Dictionary<string, BatteryState> states) =>
        states.Values.OrderBy(s => s.Number).ToList();

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }
}
