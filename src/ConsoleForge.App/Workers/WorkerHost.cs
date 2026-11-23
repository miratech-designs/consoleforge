using ConsoleForge.Contracts.Output;
using ConsoleForge.Contracts.Workers;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ConsoleForge.App.Workers;

/// <summary>
/// Supervises plugin workers: start, stop, restart, crash backoff and status
/// reporting. Deliberately not built on IHostedService so the same host works in
/// one-shot CLI mode (where workers are usually not started at all).
/// </summary>
public sealed class WorkerHost : IWorkerMonitor, IAsyncDisposable
{
    private readonly IServiceProvider _services;
    private readonly IOutput _output;
    private readonly IConfiguration _configuration;
    private readonly ILogger<WorkerHost> _logger;
    private readonly object _gate = new();
    private readonly List<Runtime> _runtimes = [];
    private readonly int _maxRestarts;
    private CancellationTokenSource? _hostCts;
    private bool _started;
    private bool _disposed;

    public WorkerHost(
        IServiceProvider services,
        IOutput output,
        IConfiguration configuration,
        ILogger<WorkerHost> logger)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _maxRestarts = Math.Max(0, configuration.GetValue("ConsoleForge:Workers:MaxRestartAttempts", 3));
    }

    public bool IsStarted
    {
        get
        {
            lock (_gate)
            {
                return _started;
            }
        }
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        EnsureRuntimes();

        lock (_gate)
        {
            if (_started)
            {
                return Task.CompletedTask;
            }

            _hostCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _started = true;
        }

        foreach (var runtime in _runtimes)
        {
            StartRuntime(runtime);
        }

        return Task.CompletedTask;
    }

    public IReadOnlyList<WorkerSnapshot> Snapshot()
    {
        EnsureRuntimes();

        lock (_gate)
        {
            return _runtimes
                .Select(runtime => new WorkerSnapshot(
                    runtime.Worker.Name,
                    runtime.Worker.Description,
                    runtime.State,
                    runtime.StartedAt,
                    runtime.LastHeartbeat,
                    runtime.LastMessage,
                    runtime.RestartCount,
                    runtime.LastError))
                .OrderBy(snapshot => snapshot.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public bool Start(string name)
    {
        EnsureRuntimes();

        lock (_gate)
        {
            var runtime = FindRuntime(name);
            if (runtime is null || runtime.State is WorkerState.Running or WorkerState.Starting)
            {
                return false;
            }
        }

        StartNamed(name);
        return true;
    }

    public bool StopWorker(string name)
    {
        lock (_gate)
        {
            var runtime = FindRuntime(name);
            if (runtime is null)
            {
                return false;
            }

            runtime.RestartRequested = false;
            runtime.Cts?.Cancel();
            return true;
        }
    }

    public bool RestartWorker(string name)
    {
        lock (_gate)
        {
            var runtime = FindRuntime(name);
            if (runtime is null)
            {
                return false;
            }

            runtime.RestartRequested = true;
            runtime.Cts?.Cancel();
            return true;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        Task[] tasks;
        CancellationTokenSource? hostCts;

        lock (_gate)
        {
            _started = false;
            hostCts = _hostCts;
            tasks = _runtimes
                .Select(runtime => runtime.Task)
                .Where(task => task is not null)
                .Cast<Task>()
                .ToArray();
            hostCts?.Cancel();
        }

        try
        {
            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Workers are background work; shutdown never fails the process.
        }

        hostCts?.Dispose();

        lock (_gate)
        {
            foreach (var runtime in _runtimes)
            {
                runtime.Cts?.Dispose();
            }
        }
    }

    private void EnsureRuntimes()
    {
        lock (_gate)
        {
            if (_runtimes.Count > 0)
            {
                return;
            }

            foreach (var worker in _services.GetServices<IBackgroundWorker>())
            {
                _runtimes.Add(new Runtime(worker));
            }
        }
    }

    private void StartNamed(string name)
    {
        lock (_gate)
        {
            // Commands may start one worker without starting the host first
            // (for example from the interactive shell). Create the host token on
            // demand so manual start/restart always works.
            _hostCts ??= new CancellationTokenSource();
            _started = true;

            var runtime = FindRuntime(name);
            if (runtime is not null)
            {
                StartRuntime(runtime);
            }
        }
    }

    private void StartRuntime(Runtime runtime)
    {
        if (_hostCts is null || runtime.State is WorkerState.Running or WorkerState.Starting)
        {
            return;
        }

        runtime.Cts?.Dispose();
        runtime.Cts = CancellationTokenSource.CreateLinkedTokenSource(_hostCts.Token);
        runtime.State = WorkerState.Starting;
        runtime.StartedAt = DateTimeOffset.UtcNow;
        runtime.LastMessage = "Starting";
        runtime.LastError = null;
        runtime.Task = Task.Run(() => RunAsync(runtime, runtime.Cts.Token), CancellationToken.None);
    }

    private async Task RunAsync(Runtime runtime, CancellationToken cancellationToken)
    {
        var token = cancellationToken;

        while (!token.IsCancellationRequested)
        {
            try
            {
                Update(runtime, WorkerState.Running, "Running", heartbeat: true);
                _logger.LogInformation("Worker {Worker} starting.", runtime.Worker.Name);

                var context = new WorkerContext(this, runtime, _output, _logger, _configuration);
                await runtime.Worker.RunAsync(context, token).ConfigureAwait(false);

                Update(runtime, WorkerState.Stopped, "Completed");
                _logger.LogInformation("Worker {Worker} completed.", runtime.Worker.Name);
                return;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                if (runtime.RestartRequested && !(_hostCts?.IsCancellationRequested ?? true))
                {
                    runtime.RestartRequested = false;
                    runtime.RestartCount++;

                    lock (_gate)
                    {
                        runtime.Cts?.Dispose();
                        runtime.Cts = CancellationTokenSource.CreateLinkedTokenSource(_hostCts!.Token);
                        token = runtime.Cts.Token;
                        runtime.State = WorkerState.Starting;
                        runtime.LastMessage = "Restarting";
                    }

                    continue;
                }

                Update(runtime, WorkerState.Stopped, "Stopped");
                _logger.LogInformation("Worker {Worker} stopped.", runtime.Worker.Name);
                return;
            }
            catch (Exception exception)
            {
                Update(runtime, WorkerState.Faulted, "Faulted", error: exception.Message);

                var restarts = Interlocked.Increment(ref runtime.RestartAttempts);
                if (restarts > _maxRestarts)
                {
                    _logger.LogError(exception, "Worker {Worker} faulted; restart budget exhausted.", runtime.Worker.Name);
                    return;
                }

                Update(runtime, WorkerState.Starting, $"Restarting ({restarts}/{_maxRestarts})");
                _logger.LogWarning(exception, "Worker {Worker} faulted; restarting.", runtime.Worker.Name);

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 2 * restarts)), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    Update(runtime, WorkerState.Stopped, "Stopped");
                    return;
                }
            }
        }
    }

    private void Update(Runtime runtime, WorkerState state, string? message = null, bool heartbeat = false, string? error = null)
    {
        lock (_gate)
        {
            runtime.State = state;
            if (message is not null)
            {
                runtime.LastMessage = message;
            }

            if (heartbeat || state == WorkerState.Running)
            {
                runtime.LastHeartbeat = DateTimeOffset.UtcNow;
            }

            if (error is not null)
            {
                runtime.LastError = error;
                runtime.RestartCount++;
            }
        }
    }

    private void ReportProgress(Runtime runtime, string message)
    {
        lock (_gate)
        {
            runtime.LastMessage = message;
            runtime.LastHeartbeat = DateTimeOffset.UtcNow;
        }
    }

    private Runtime? FindRuntime(string name) =>
        _runtimes.FirstOrDefault(runtime =>
            string.Equals(runtime.Worker.Name, name, StringComparison.OrdinalIgnoreCase));

    private sealed class Runtime
    {
        public Runtime(IBackgroundWorker worker)
        {
            Worker = worker;
        }

        public IBackgroundWorker Worker { get; }

        public CancellationTokenSource? Cts { get; set; }

        public Task? Task { get; set; }

        public WorkerState State { get; set; } = WorkerState.Stopped;

        public DateTimeOffset? StartedAt { get; set; }

        public DateTimeOffset? LastHeartbeat { get; set; }

        public string? LastMessage { get; set; }

        public string? LastError { get; set; }

        public int RestartCount { get; set; }

        public bool RestartRequested { get; set; }

        public int RestartAttempts;
    }

    private sealed class WorkerContext : IWorkerContext
    {
        private readonly WorkerHost _host;
        private readonly Runtime _runtime;
        private readonly ILogger _logger;

        public WorkerContext(
            WorkerHost host,
            Runtime runtime,
            IOutput output,
            ILogger logger,
            IConfiguration configuration)
        {
            _host = host;
            _runtime = runtime;
            Output = output;
            _logger = logger;
            Configuration = configuration;
        }

        public IOutput Output { get; }

        public ILogger Logger => _logger;

        public IConfiguration Configuration { get; }

        public void ReportProgress(string message, double? fraction = null)
        {
            _host.ReportProgress(_runtime, message);
        }
    }
}
