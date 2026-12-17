using System.Collections;
using Avalonia.Collections;
using Avalonia.Controls.Primitives;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia;
using Qx.Presentation.Mvvm;

namespace Qx.Desktop.Behaviors;

internal static class DataGridBehaviors
{
    public static IDisposable? TryCreateSortLink(Control control, SortRefreshRequest request) =>
        control is DataGrid grid ? new SortLink(grid, request) : null;

    public static void HookSelection(Control control, EventHandler<SelectionChangedEventArgs> handler)
    {
        if (control is DataGrid grid)
            grid.SelectionChanged += handler;
    }

    public static void UnhookSelection(Control control, EventHandler<SelectionChangedEventArgs> handler)
    {
        if (control is DataGrid grid)
            grid.SelectionChanged -= handler;
    }

    public static bool IsGridInteractiveElement(Visual visual) =>
        visual is DataGridRow or DataGridColumnHeader;

    public static IList SelectedItems(Control control) =>
        control is DataGrid grid ? grid.SelectedItems : Array.Empty<object>();

    public static void ScrollIntoView(Control control, object item)
    {
        if (control is DataGrid grid)
            grid.ScrollIntoView(item, null);
    }

    public static void ScrollFirst(Control control)
    {
        if (control is DataGrid grid && grid.CollectionView?.Cast<object>().FirstOrDefault() is { } first)
            grid.ScrollIntoView(first, null);
    }

    public static void ScrollLast(Control control)
    {
        if (control is DataGrid grid && grid.CollectionView?.Cast<object>().LastOrDefault() is { } last)
            grid.ScrollIntoView(last, null);
    }

    public static IEnumerable<(Control Container, object Item)> VisibleRowPairs(Control control)
    {
        if (control is not DataGrid grid)
            yield break;
        foreach (DataGridRow row in grid.GetVisualDescendants().OfType<DataGridRow>())
        {
            if (row.DataContext is { } item)
                yield return (row, item);
        }
    }

    sealed class SortLink : IDisposable
    {
        readonly DataGrid _grid;
        readonly SortRefreshRequest _request;
        readonly DispatcherTimer _timer;

        public SortLink(DataGrid grid, SortRefreshRequest request)
        {
            _grid = grid;
            _request = request;
            _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, Refresh);
            _timer.Stop();
            _request.Requested += Schedule;
        }

        public void Dispose()
        {
            _request.Requested -= Schedule;
            _timer.Stop();
        }

        void Schedule()
        {
            if (!_timer.IsEnabled)
                _timer.Start();
        }

        void Refresh(object? sender, EventArgs args)
        {
            _timer.Stop();
            if (_grid.CollectionView is DataGridCollectionView { SortDescriptions.Count: > 0 } view)
                view.Refresh();
        }
    }
}
