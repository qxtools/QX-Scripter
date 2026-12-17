using Qx.Diagnostics;
using Qx.Game.Api;
using Qx.Game;
using Qx.Interception.GEarth;
using Qx.Mcp;
using Qx.Platform;
using Qx.Presentation.Platform;
using Qx.Presentation.Services.Editor;
using Qx.Protocol;
using Qx.Scripter.Rules;
using Qx.Scripter;
using Qx.Scripting.Hosting;

namespace Qx.Presentation.Runtime;

public sealed class DesktopRuntime : IAsyncDisposable
{
    public static readonly TimeSpan DisposeBudget = TimeSpan.FromSeconds(3);

    readonly IAppPaths _paths;
    readonly RuntimeProfile _profile;
    readonly int? _mcp_port;
    readonly DeferredEditorBridge _editor;
    readonly Lock _gate = new();
    readonly List<ReadyHook> _hooks = [];
    Task<ScripterRuntime>? _init_task;
    ScripterRuntime? _ready_host;
    Task? _start_task;
    int _disposed;

    public DesktopRuntime(LaunchOptions launch, IAppPaths paths, RuntimeProfile profile, int? mcpPort, DeferredEditorBridge editor)
    {
        Launch = launch ?? throw new ArgumentNullException(nameof(launch));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _profile = profile;
        _mcp_port = mcpPort;
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        ConfiguredMcpPort = mcpPort ?? new ScripterRuntimeOptions().McpPort;
    }

    public LaunchOptions Launch { get; }

    public int ConfiguredMcpPort { get; }

    public bool IsReady => Volatile.Read(ref _ready_host) is not null;

    public ScripterRuntime? TryGetHost() => Volatile.Read(ref _ready_host);

    public void BeginInitialize()
    {
        lock (_gate)
        {
            if (_init_task is not null || Volatile.Read(ref _disposed) != 0)
                return;
            _init_task = Task.Run(CreateAndPublishHost);
        }
    }

    public Task<ScripterRuntime> WaitReadyAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _ready_host) is { } host)
            return Task.FromResult(host);
        BeginInitialize();
        Task<ScripterRuntime> init;
        lock (_gate)
            init = _init_task!;
        return cancellationToken.CanBeCanceled ? init.WaitAsync(cancellationToken) : init;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSTHRD002")]
    public ScripterRuntime EnsureReady()
    {
        if (Volatile.Read(ref _ready_host) is { } host)
            return host;
        return WaitReadyAsync().GetAwaiter().GetResult();
    }

    public IDisposable WhenReady(Action<ScripterRuntime> attach, Action<ScripterRuntime>? detach = null)
    {
        ArgumentNullException.ThrowIfNull(attach);
        ScripterRuntime? immediate = null;
        ReadyHook hook;
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return NoopDisposable.Instance;
            hook = new ReadyHook(this, attach, detach);
            if (_ready_host is not null)
            {
                hook.Attached = true;
                immediate = _ready_host;
            }
            else
            {
                _hooks.Add(hook);
            }
        }
        if (immediate is not null)
            attach(immediate);
        return hook;
    }

    public GEarthExtension Extension => EnsureReady().Extension;

    public GameState Game => EnsureReady().Game;

    public IGameApi Api => EnsureReady().Api;

    public SessionRules Rules => EnsureReady().Rules;

    public KeyboardReader Keyboard => EnsureReady().Keyboard;

    public ScriptExecutionService Scripts => EnsureReady().ScriptExecution;

    public McpServer Mcp => EnsureReady().Mcp;

    public HttpClient Http => EnsureReady().Http;

    public MessageManager Messages => EnsureReady().Messages;

    public ScripterRuntimeStatus Status => EnsureReady().Status;

    public Task TransportTask => _ready_host?.TransportTask ?? Task.CompletedTask;

    public void StopMcpIfReady() => Volatile.Read(ref _ready_host)?.Mcp.Stop();

    public Task StartAsync(CancellationToken cancellationToken)
    {
        BeginInitialize();
        lock (_gate)
        {
            _start_task ??= StartCoreAsync(cancellationToken);
            return _start_task;
        }
    }

    async Task StartCoreAsync(CancellationToken cancellationToken)
    {
        ScripterRuntime host = await WaitReadyAsync(cancellationToken).ConfigureAwait(false);
        if (Volatile.Read(ref _disposed) != 0)
            return;
        await host.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    ScripterRuntime CreateAndPublishHost()
    {
        bool live = _profile == RuntimeProfile.Live;
        var options = new ScripterRuntimeOptions
        {
            GEarth = Launch.GEarth,
            ScriptsDirectory = _paths.ScriptsDirectory,
            SessionRulesPath = _paths.RulesFile,
            HeaderCatalogCachePath = _paths.HeaderCatalogCache,
            ReconnectTransport = !Launch.HostedByGEarth,
            EnableTransport = live,
            EnableMcp = live,
            EnableFallbackCatalogs = live,
            EnableClientMonitoring = live,
            McpConfiguration = live ? McpConfig.Load(_paths.McpConfigFile) : McpConfig.CreateDefault(),
            Keyboard = live ? null : KeyboardReader.Unsupported("The keyboard is only read in a live session.")
        };
        if (_mcp_port is { } port)
            options = options with { McpPort = port };

        var host = new ScripterRuntime(options, _editor);
        host.Rules.AntiIdleSeconds = SessionRules.DefaultAntiIdleSeconds;

        ReadyHook[] pending;
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                host.Dispose();
                throw new ObjectDisposedException(nameof(DesktopRuntime));
            }
            Volatile.Write(ref _ready_host, host);
            pending = [.. _hooks];
            _hooks.Clear();
            foreach (ReadyHook h in pending)
                h.Attached = true;
        }

        foreach (ReadyHook h in pending)
        {
            if (h.Cancelled)
                continue;
            try
            {
                h.Attach(host);
            }
            catch (Exception error)
            {
                Diag.Error($"Runtime attach hook failed: {error}", "host");
            }
        }
        return host;
    }

    void RemoveHook(ReadyHook hook)
    {
        ScripterRuntime? host = null;
        bool should_detach = false;
        lock (_gate)
        {
            hook.Cancelled = true;
            _hooks.Remove(hook);
            if (hook.Attached && _ready_host is not null && hook.Detach is not null)
            {
                should_detach = true;
                host = _ready_host;
            }
        }
        if (should_detach && host is not null)
            hook.Detach!(host);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        ScripterRuntime? host = Volatile.Read(ref _ready_host);
        if (host is null)
        {
            Task<ScripterRuntime>? init;
            lock (_gate)
            {
                _hooks.Clear();
                init = _init_task;
            }
            if (init is not null)
            {
                try
                {
                    host = await init.WaitAsync(DisposeBudget).ConfigureAwait(false);
                }
                catch
                {
                    return;
                }
            }
        }

        if (host is null)
            return;

        try
        {
            await host.DisposeAsync().AsTask().WaitAsync(DisposeBudget).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Diag.Warn($"Runtime shutdown exceeded {DisposeBudget.TotalSeconds:0} s and was abandoned.", "host");
        }
    }

    sealed class ReadyHook(DesktopRuntime owner, Action<ScripterRuntime> attach, Action<ScripterRuntime>? detach) : IDisposable
    {
        public Action<ScripterRuntime> Attach { get; } = attach;
        public Action<ScripterRuntime>? Detach { get; } = detach;
        public bool Attached;
        public bool Cancelled;
        int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                owner.RemoveHook(this);
        }
    }

    sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();
        public void Dispose() { }
    }
}
