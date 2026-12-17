using Qx.Game.Api;
using Qx.Game.Data;
using Qx.Game;
using Qx.Interception.GEarth;
using Qx.Presentation.Mvvm;
using Qx.Presentation.Runtime;
using Qx.Presentation.Services.Images;
using Qx.Presentation.Threading;

namespace Qx.Presentation.Services.Game;

public sealed class GameGateway : IGameGateway, IAlwaysOn, IDisposable
{
    public const int StableReadAttempts = 3;

    readonly DesktopRuntime _runtime;
    readonly HotelContext _hotel;
    readonly CoalescingSignal _session;
    readonly IDisposable _runtime_hook;
    readonly Lock _sub_gate = new();
    readonly List<DeferredSubscription> _pending_subs = [];

    public GameGateway(DesktopRuntime runtime, HotelContext hotel, IUiDispatcher dispatcher)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _hotel = hotel ?? throw new ArgumentNullException(nameof(hotel));
        _session = new CoalescingSignal(dispatcher, () => SessionChanged?.Invoke());
        _runtime_hook = _runtime.WhenReady(
            host =>
            {
                host.Extension.Connected += OnConnected;
                host.Extension.Disconnected += OnDisconnected;
                host.Extension.InterceptorConnected += OnInterceptorChanged;
                host.Extension.InterceptorDisconnected += OnInterceptorChanged;
                FlushDeferredSubscriptions(host);
            },
            host =>
            {
                host.Extension.Connected -= OnConnected;
                host.Extension.Disconnected -= OnDisconnected;
                host.Extension.InterceptorConnected -= OnInterceptorChanged;
                host.Extension.InterceptorDisconnected -= OnInterceptorChanged;
            });
        _session.Raise();
    }

    internal IDisposable WhenReady(Action<GameState> attach, Action<GameState>? detach = null) =>
        _runtime.WhenReady(
            host => attach(host.Game),
            detach is null ? null : host => detach(host.Game));

    public GameState Game => _runtime.Game;

    public IGameApi Api => _runtime.Api;

    public GEarthExtension Extension => _runtime.Extension;

    public bool IsHotelConnected => _runtime.TryGetHost()?.Extension.IsConnected == true;

    public event Action? SessionChanged;

    public MemberGate Gate(string memberId)
    {
        ApiAvailability availability = _runtime.Api.Describe(memberId).Availability;
        return availability.Available ? MemberGate.Open : new MemberGate(false, Explain(availability));
    }

    public async ValueTask<TResult> QueryAsync<TRequest, TResult>(string memberId, TRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _runtime.Api.InvokeAsync<TRequest, TResult>(memberId, request, cancellationToken);
        }
        catch (GameNotReadyException error)
        {
            throw new GameUnavailableException(memberId, Explain(error.Availability), error);
        }
    }

    public async Task<TResult> ReadStableAsync<TResult>(Func<CancellationToken, ValueTask<TResult>> read, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(read);
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return await read(cancellationToken);
            }
            catch (InvalidOperationException error) when (error is not GameNotReadyException && attempt < StableReadAttempts)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
    }

    public async Task<TResult> InvokeAsync<TRequest, TResult>(string memberId, TRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _runtime.Api.InvokeAsync<TRequest, TResult>(memberId, request, cancellationToken);
        }
        catch (GameNotReadyException error)
        {
            throw new GameUnavailableException(memberId, Explain(error.Availability), error);
        }
    }

    public IDisposable Subscribe<TEvent>(string memberId, Action<TEvent> receiver)
    {
        if (_runtime.TryGetHost() is { } host)
            return host.Api.Subscribe(memberId, receiver);
        return DeferSubscription(host => host.Api.Subscribe(memberId, receiver));
    }

    public IDisposable SubscribeSignal(string memberId, CoalescingSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (_runtime.TryGetHost() is { } host)
            return host.Api.Subscribe(memberId, (object? _) => signal.Raise());
        return DeferSubscription(host => host.Api.Subscribe(memberId, (object? _) => signal.Raise()));
    }

    public void Dispose()
    {
        _runtime_hook.Dispose();
        lock (_sub_gate)
            _pending_subs.Clear();
    }

    IDisposable DeferSubscription(Func<Qx.Scripter.ScripterRuntime, IDisposable> create)
    {
        var sub = new DeferredSubscription(this, create);
        Qx.Scripter.ScripterRuntime? ready = null;
        lock (_sub_gate)
        {
            if (_runtime.TryGetHost() is { } host)
                ready = host;
            else
                _pending_subs.Add(sub);
        }
        if (ready is not null)
            sub.Activate(ready);
        return sub;
    }

    void FlushDeferredSubscriptions(Qx.Scripter.ScripterRuntime host)
    {
        DeferredSubscription[] pending;
        lock (_sub_gate)
        {
            pending = [.. _pending_subs];
            _pending_subs.Clear();
        }
        foreach (DeferredSubscription sub in pending)
            sub.Activate(host);
    }

    void RemovePending(DeferredSubscription sub)
    {
        lock (_sub_gate)
            _pending_subs.Remove(sub);
    }

    sealed class DeferredSubscription(GameGateway owner, Func<Qx.Scripter.ScripterRuntime, IDisposable> create) : IDisposable
    {
        readonly Lock _gate = new();
        IDisposable? _inner;
        bool _disposed;

        public void Activate(Qx.Scripter.ScripterRuntime host)
        {
            lock (_gate)
            {
                if (_disposed || _inner is not null)
                    return;
            }
            IDisposable inner = create(host);
            bool dispose_now = false;
            lock (_gate)
            {
                if (_disposed)
                    dispose_now = true;
                else
                    _inner = inner;
            }
            if (dispose_now)
                inner.Dispose();
        }

        public void Dispose()
        {
            IDisposable? inner;
            lock (_gate)
            {
                if (_disposed)
                    return;
                _disposed = true;
                inner = _inner;
                _inner = null;
            }
            owner.RemovePending(this);
            inner?.Dispose();
        }
    }

    void OnConnected(Qx.Interception.Session session)
    {
        _hotel.Use(GameData.WebHostFor(session.Host));
        _session.Raise();
    }

    void OnDisconnected()
    {
        _hotel.Use(null);
        _session.Raise();
    }

    void OnInterceptorChanged() => _session.Raise();

    internal static string Explain(ApiAvailability availability)
    {
        if (availability.MissingStates.Contains(GameRequirement.HotelConnected))
            return "Connect to the hotel through G-Earth first.";
        if (availability.MissingStates.Contains(GameRequirement.RoomReady) ||
            availability.MissingStates.Contains(GameRequirement.RoomActive))
            return "Enter a room first.";
        if (availability.MissingStates.Contains(GameRequirement.ProfileLoaded))
            return "Your profile has not arrived from the hotel yet.";
        if (availability.MissingStates.Count > 0)
            return "The hotel has not sent what this needs yet.";
        return availability.Connected
            ? "Not supported by the connected client build."
            : "Not available right now.";
    }
}
