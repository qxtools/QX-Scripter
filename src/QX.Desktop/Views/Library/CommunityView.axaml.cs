using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia;
using AvaloniaEdit.Search;
using Qx.Desktop.Editor;
using Qx.Presentation.Services.Library;
using Qx.Presentation.ViewModels.Library;

namespace Qx.Desktop.Views.Library;

public sealed partial class CommunityView : UserControl
{
    CommunityViewModel? _model;

    public CommunityView()
    {
        InitializeComponent();
        SearchPanel.Install(Source);
        ActualThemeVariantChanged += (_, _) => color_source();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        connect(DataContext as CommunityViewModel);
        color_source();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        connect(null);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        connect(DataContext as CommunityViewModel);
    }

    void connect(CommunityViewModel? model)
    {
        if (_model is not null)
            _model.PropertyChanged -= changed;
        _model = model;
        if (_model is not null)
            _model.PropertyChanged += changed;
        show_source();
    }

    void changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CommunityViewModel.Detail))
            show_source();
    }

    void show_source()
    {
        string code = _model?.Detail?.Code ?? "";
        if (Source.Text == code)
            return;
        Source.Text = code;
        Source.ScrollToHome();
    }

    void color_source()
    {
        Source.SyntaxHighlighting = QxEditorColors.CreateCSharpHighlighting(key =>
            this.TryFindResource(key, ActualThemeVariant, out object? found) && found is ISolidColorBrush brush ? brush.Color : null);
    }

    void open_script(object? sender, TappedEventArgs e)
    {
        if (DataContext is not CommunityViewModel model || e.Source is not Control source ||
            source.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is not CommunityScript script)
            return;
        model.OpenCommand.Execute(script);
        e.Handled = true;
    }
}
