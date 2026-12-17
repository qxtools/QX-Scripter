using System.Collections;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia.Controls.Primitives;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia;
using Qx.Presentation.Mvvm;

namespace Qx.Desktop.Behaviors;

public static class ListBehaviors
{
    public static readonly AttachedProperty<ISelectionTarget?> SelectionProperty =
        AvaloniaProperty.RegisterAttached<Control, ISelectionTarget?>("Selection", typeof(ListBehaviors));

    public static readonly AttachedProperty<bool> ClearOnDismissProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("ClearOnDismiss", typeof(ListBehaviors));

    public static readonly AttachedProperty<SortRefreshRequest?> SortRefreshProperty =
        AvaloniaProperty.RegisterAttached<Control, SortRefreshRequest?>("SortRefresh", typeof(ListBehaviors));

    public static readonly AttachedProperty<ScrollRequest?> ScrollProperty =
        AvaloniaProperty.RegisterAttached<Control, ScrollRequest?>("Scroll", typeof(ListBehaviors));

    public static readonly AttachedProperty<IVisibleItemsSink?> VisibleSinkProperty =
        AvaloniaProperty.RegisterAttached<Control, IVisibleItemsSink?>("VisibleSink", typeof(ListBehaviors));

    public static readonly AttachedProperty<ICommand?> CopyCommandProperty =
        AvaloniaProperty.RegisterAttached<Control, ICommand?>("CopyCommand", typeof(ListBehaviors));

    static readonly AttachedProperty<IDisposable?> SelectionLinkProperty =
        AvaloniaProperty.RegisterAttached<Control, IDisposable?>("SelectionLink", typeof(ListBehaviors));

    static readonly AttachedProperty<IDisposable?> SortLinkProperty =
        AvaloniaProperty.RegisterAttached<Control, IDisposable?>("SortLink", typeof(ListBehaviors));

    static readonly AttachedProperty<IDisposable?> ScrollLinkProperty =
        AvaloniaProperty.RegisterAttached<Control, IDisposable?>("ScrollLink", typeof(ListBehaviors));

    static readonly AttachedProperty<IDisposable?> VisibleLinkProperty =
        AvaloniaProperty.RegisterAttached<Control, IDisposable?>("VisibleLink", typeof(ListBehaviors));

    static readonly AttachedProperty<IDisposable?> CopyLinkProperty =
        AvaloniaProperty.RegisterAttached<Control, IDisposable?>("CopyLink", typeof(ListBehaviors));

    static ListBehaviors()
    {
        SelectionProperty.Changed.AddClassHandler<Control>(OnSelectionChanged);
        SortRefreshProperty.Changed.AddClassHandler<Control>(OnSortRefreshChanged);
        ScrollProperty.Changed.AddClassHandler<Control>(OnScrollChanged);
        VisibleSinkProperty.Changed.AddClassHandler<Control>(OnVisibleSinkChanged);
        CopyCommandProperty.Changed.AddClassHandler<Control>(OnCopyCommandChanged);
    }

    public static ISelectionTarget? GetSelection(Control control) => control.GetValue(SelectionProperty);

    public static void SetSelection(Control control, ISelectionTarget? value) => control.SetValue(SelectionProperty, value);

    public static bool GetClearOnDismiss(Control control) => control.GetValue(ClearOnDismissProperty);

    public static void SetClearOnDismiss(Control control, bool value) => control.SetValue(ClearOnDismissProperty, value);

    public static SortRefreshRequest? GetSortRefresh(Control control) => control.GetValue(SortRefreshProperty);

    public static void SetSortRefresh(Control control, SortRefreshRequest? value) => control.SetValue(SortRefreshProperty, value);

    public static ScrollRequest? GetScroll(Control control) => control.GetValue(ScrollProperty);

    public static void SetScroll(Control control, ScrollRequest? value) => control.SetValue(ScrollProperty, value);

    public static IVisibleItemsSink? GetVisibleSink(Control control) => control.GetValue(VisibleSinkProperty);

    public static void SetVisibleSink(Control control, IVisibleItemsSink? value) => control.SetValue(VisibleSinkProperty, value);

    public static ICommand? GetCopyCommand(Control control) => control.GetValue(CopyCommandProperty);

    public static void SetCopyCommand(Control control, ICommand? value) => control.SetValue(CopyCommandProperty, value);

    static void OnSelectionChanged(Control control, AvaloniaPropertyChangedEventArgs args)
    {
        control.GetValue(SelectionLinkProperty)?.Dispose();
        control.SetValue(SelectionLinkProperty, args.NewValue is ISelectionTarget target ? new SelectionLink(control, target) : null);
    }

    static void OnSortRefreshChanged(Control control, AvaloniaPropertyChangedEventArgs args)
    {
        control.GetValue(SortLinkProperty)?.Dispose();
        control.SetValue(SortLinkProperty, args.NewValue is SortRefreshRequest request ? CreateGridSortLink(control, request) : null);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static IDisposable? CreateGridSortLink(Control control, SortRefreshRequest request) =>
        DataGridBehaviors.TryCreateSortLink(control, request);

    static void OnScrollChanged(Control control, AvaloniaPropertyChangedEventArgs args)
    {
        control.GetValue(ScrollLinkProperty)?.Dispose();
        control.SetValue(ScrollLinkProperty, args.NewValue is ScrollRequest request ? new ScrollLink(control, request) : null);
    }

    static void OnVisibleSinkChanged(Control control, AvaloniaPropertyChangedEventArgs args)
    {
        control.GetValue(VisibleLinkProperty)?.Dispose();
        control.SetValue(VisibleLinkProperty, args.NewValue is IVisibleItemsSink sink ? new VisibleLink(control, sink) : null);
    }

    static void OnCopyCommandChanged(Control control, AvaloniaPropertyChangedEventArgs args)
    {
        control.GetValue(CopyLinkProperty)?.Dispose();
        control.SetValue(CopyLinkProperty, args.NewValue is ICommand command ? new CopyLink(control, command) : null);
    }

    sealed class SelectionLink : IDisposable
    {
        readonly Control _control;
        readonly ISelectionTarget _target;
        readonly bool _is_list_box;
        UserControl? _page;
        bool _applying;

        public SelectionLink(Control control, ISelectionTarget target)
        {
            _control = control;
            _target = target;
            _is_list_box = control is ListBox;
            _target.SelectRequested += Select;
            _control.AttachedToVisualTree += OnAttached;
            _control.DetachedFromVisualTree += OnDetached;
            AttachPage();
            if (_control is ListBox list)
                list.SelectionChanged += OnViewSelectionChanged;
            else
                HookGridSelection(_control, OnViewSelectionChanged);
        }

        public void Dispose()
        {
            _target.SelectRequested -= Select;
            _control.AttachedToVisualTree -= OnAttached;
            _control.DetachedFromVisualTree -= OnDetached;
            DetachPage();
            if (_control is ListBox list)
                list.SelectionChanged -= OnViewSelectionChanged;
            else
                UnhookGridSelection(_control, OnViewSelectionChanged);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void HookGridSelection(Control control, EventHandler<SelectionChangedEventArgs> handler) =>
            DataGridBehaviors.HookSelection(control, handler);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void UnhookGridSelection(Control control, EventHandler<SelectionChangedEventArgs> handler) =>
            DataGridBehaviors.UnhookSelection(control, handler);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool IsGridInteractiveElement(Visual visual) =>
            DataGridBehaviors.IsGridInteractiveElement(visual);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static IList GetGridSelected(Control control) =>
            DataGridBehaviors.SelectedItems(control);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ScrollGridIntoView(Control control, object item) =>
            DataGridBehaviors.ScrollIntoView(control, item);

        void OnAttached(object? sender, VisualTreeAttachmentEventArgs args) => AttachPage();

        void OnDetached(object? sender, VisualTreeAttachmentEventArgs args)
        {
            if (GetClearOnDismiss(_control))
                Select([]);
            DetachPage();
        }

        void AttachPage()
        {
            DetachPage();
            _page = _control.FindAncestorOfType<UserControl>();
            _page?.AddHandler(InputElement.PointerPressedEvent, OnPagePressed, RoutingStrategies.Tunnel);
        }

        void DetachPage()
        {
            _page?.RemoveHandler(InputElement.PointerPressedEvent, OnPagePressed);
            _page = null;
        }

        void OnPagePressed(object? sender, PointerPressedEventArgs args)
        {
            if (!GetClearOnDismiss(_control) || !args.GetCurrentPoint(_control).Properties.IsLeftButtonPressed ||
                args.Source is not Visual source)
                return;
            for (Visual? current = source; current is not null && current != _page; current = current.GetVisualParent())
            {
                if (current is ListBoxItem or Button or TextBox or ScrollBar or MenuItem)
                    return;
                if (!_is_list_box && IsGridInteractiveElement(current))
                    return;
            }
            Select([]);
        }

        void OnViewSelectionChanged(object? sender, SelectionChangedEventArgs args)
        {
            if (!_applying)
                _target.Replace(Selected().Cast<object>());
        }

        IList Selected() => _control is ListBox list
            ? list.SelectedItems ?? Array.Empty<object>()
            : GetGridSelected(_control);

        void Select(IReadOnlyList<object> items)
        {
            _applying = true;
            try
            {
                IList selected = Selected();
                selected.Clear();
                foreach (object item in items)
                    selected.Add(item);
            }
            finally
            {
                _applying = false;
            }
            _target.Replace(items);
            if (items.Count == 0)
                return;
            if (_control is ListBox list)
                list.ScrollIntoView(items[0]);
            else
                ScrollGridIntoView(_control, items[0]);
        }
    }

    sealed class ScrollLink : IDisposable
    {
        readonly Control _control;
        readonly ScrollRequest _request;

        public ScrollLink(Control control, ScrollRequest request)
        {
            _control = control;
            _request = request;
            _request.ResetRequested += Reset;
            _request.IntoViewRequested += IntoView;
            _request.EndRequested += End;
        }

        public void Dispose()
        {
            _request.ResetRequested -= Reset;
            _request.IntoViewRequested -= IntoView;
            _request.EndRequested -= End;
        }

        void Reset()
        {
            if (_control is ListBox { Scroll: ScrollViewer viewer })
                viewer.Offset = default;
            else if (_control is not ListBox)
                ResetGrid(_control);
        }

        void IntoView(object item)
        {
            if (_control is ListBox list)
                list.ScrollIntoView(item);
            else
                IntoViewGrid(_control, item);
        }

        void End()
        {
            if (_control is ListBox { Scroll: ScrollViewer viewer })
                viewer.ScrollToEnd();
            else if (_control is not ListBox)
                EndGrid(_control);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ResetGrid(Control control) => DataGridBehaviors.ScrollFirst(control);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void IntoViewGrid(Control control, object item) => DataGridBehaviors.ScrollIntoView(control, item);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void EndGrid(Control control) => DataGridBehaviors.ScrollLast(control);
    }

    sealed class VisibleLink : IDisposable
    {
        readonly Control _control;
        readonly IVisibleItemsSink _sink;
        readonly DispatcherTimer _timer;
        ScrollViewer? _scroller;
        object[] _reported = [];

        public VisibleLink(Control control, IVisibleItemsSink sink)
        {
            _control = control;
            _sink = sink;
            _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, Report);
            _timer.Stop();
            _control.LayoutUpdated += OnLayoutUpdated;
            _control.DetachedFromVisualTree += OnDetached;
        }

        public void Dispose()
        {
            _timer.Stop();
            _control.LayoutUpdated -= OnLayoutUpdated;
            _control.DetachedFromVisualTree -= OnDetached;
            _reported = [];
            Unhook();
        }

        void OnLayoutUpdated(object? sender, EventArgs args)
        {
            if (!_control.IsEffectivelyVisible)
            {
                if (_timer.IsEnabled)
                    _timer.Stop();
                if (_reported.Length > 0)
                    _reported = [];
                return;
            }
            if (_scroller is null)
                Hook();
            Schedule();
        }

        void OnDetached(object? sender, VisualTreeAttachmentEventArgs args)
        {
            _timer.Stop();
            _reported = [];
            Unhook();
        }

        void Hook()
        {
            _scroller = _control.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            if (_scroller is not null)
                _scroller.ScrollChanged += OnScrollChanged;
        }

        void Unhook()
        {
            if (_scroller is not null)
                _scroller.ScrollChanged -= OnScrollChanged;
            _scroller = null;
        }

        void OnScrollChanged(object? sender, ScrollChangedEventArgs args)
        {
            if (_control.IsEffectivelyVisible)
                Schedule();
        }

        void Schedule()
        {
            if (!_timer.IsEnabled)
                _timer.Start();
        }

        void Report(object? sender, EventArgs args)
        {
            _timer.Stop();
            if (!_control.IsEffectivelyVisible)
            {
                _reported = [];
                return;
            }
            object[] visible = Visible();
            if (visible.SequenceEqual(_reported, ReferenceEqualityComparer.Instance))
                return;
            _reported = visible;
            _sink.VisibleChanged(visible);
        }

        object[] Visible()
        {
            var viewport = new Rect(_control.Bounds.Size);
            var entries = new List<(object Item, Point Top)>();
            foreach ((Control container, object item) in Pairs())
            {
                if (container.TranslatePoint(new Point(0, 0), _control) is not { } top || !viewport.Intersects(new Rect(top, container.Bounds.Size)))
                    continue;
                entries.Add((item, top));
            }
            return entries.OrderBy(entry => entry.Top.Y).ThenBy(entry => entry.Top.X).Select(entry => entry.Item).ToArray();
        }

        IEnumerable<(Control Container, object Item)> Pairs()
        {
            if (_control is ItemsControl items)
            {
                foreach (Control container in items.GetRealizedContainers())
                {
                    if (items.ItemFromContainer(container) is { } item)
                        yield return (container, item);
                }
                yield break;
            }
            foreach ((Control container, object item) in GridPairs(_control))
                yield return (container, item);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static IEnumerable<(Control Container, object Item)> GridPairs(Control control) =>
            DataGridBehaviors.VisibleRowPairs(control);
    }

    sealed class CopyLink : IDisposable
    {
        readonly Control _control;
        readonly ICommand _command;

        public CopyLink(Control control, ICommand command)
        {
            _control = control;
            _command = command;
            _control.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble);
        }

        public void Dispose() => _control.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);

        void OnKeyDown(object? sender, KeyEventArgs args)
        {
            if (args.Handled)
                return;
            List<KeyGesture>? gestures = _control.GetPlatformSettings()?.HotkeyConfiguration.Copy;
            if (gestures is null || !gestures.Any(gesture => gesture.Matches(args)) || !_command.CanExecute(null))
                return;
            _command.Execute(null);
            args.Handled = true;
        }
    }
}
