namespace Qx.Presentation.Threading;

public sealed class CoalescingSignal
{
    readonly IUiDispatcher _dispatcher;
    readonly Action _apply;
    readonly Action _drain;
    readonly UiPriority _priority;
    int _pending;

    public CoalescingSignal(IUiDispatcher dispatcher, Action apply, UiPriority priority = UiPriority.Background)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _apply = apply ?? throw new ArgumentNullException(nameof(apply));
        _priority = priority;
        _drain = Drain;
    }

    public void Raise()
    {
        if (Interlocked.Exchange(ref _pending, 1) == 0)
            _dispatcher.Post(_drain, _priority);
    }

    void Drain()
    {
        Interlocked.Exchange(ref _pending, 0);
        _apply();
    }
}
