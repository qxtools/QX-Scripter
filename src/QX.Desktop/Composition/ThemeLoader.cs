using Avalonia.Markup.Xaml.Styling;
using Avalonia;

namespace Qx.Desktop.Composition;

internal static class ThemeLoader
{
    static readonly HashSet<string> s_loaded_resources = new(StringComparer.Ordinal);
    static readonly HashSet<string> s_loaded_styles = new(StringComparer.Ordinal);
    static bool s_data_grid;
    static bool s_editor;
    static bool s_media;
    static bool s_console;
    static bool s_run_button;

    public static void PrepareFor(Type viewModelType)
    {
        string? ns = viewModelType.Namespace;
        string name = viewModelType.Name;
        if (ns is null)
            return;

        if (ns.Contains(".Editor", StringComparison.Ordinal))
        {
            EnsureEditor();
            EnsureConsole();
            EnsureRunButton();
            return;
        }
        if (ns.Contains(".Library", StringComparison.Ordinal))
        {
            if (name.Contains("Community", StringComparison.Ordinal))
            {
                EnsureEditor();
                EnsureMedia();
            }
            return;
        }
        if (ns.Contains(".ScriptPanels", StringComparison.Ordinal))
        {
            EnsureDataGrid();
            EnsureEditor();
            EnsureArea("ScriptPanels");
            return;
        }
        if (ns.Contains(".Room", StringComparison.Ordinal))
        {
            EnsureDataGrid();
            EnsureMedia();
            EnsureArea("Room");
            return;
        }
        if (ns.Contains(".Friends", StringComparison.Ordinal))
        {
            EnsureDataGrid();
            EnsureMedia();
            EnsureArea("Friends");
            return;
        }
        if (ns.Contains(".Inventory", StringComparison.Ordinal))
        {
            EnsureDataGrid();
            EnsureMedia();
            EnsureArea("Inventory");
            return;
        }
        if (ns.Contains(".GameCatalog", StringComparison.Ordinal))
        {
            EnsureDataGrid();
            EnsureMedia();
            EnsureArea("GameCatalog");
            return;
        }
        if (ns.Contains(".Navigator", StringComparison.Ordinal))
        {
            EnsureDataGrid();
            EnsureArea("Navigator");
            return;
        }
        if (ns.Contains(".Wardrobe", StringComparison.Ordinal))
        {
            EnsureMedia();
            EnsureArea("Wardrobe");
            return;
        }
        if (ns.Contains(".Chat", StringComparison.Ordinal))
        {
            EnsureMedia();
            EnsureArea("Chat");
            return;
        }
        if (ns.Contains(".Log", StringComparison.Ordinal))
        {
            EnsureConsole();
            EnsureArea("Log");
            return;
        }
        if (ns.Contains(".ApiBrowser", StringComparison.Ordinal))
        {
            EnsureConsole();
            EnsureArea("ApiBrowser");
            return;
        }
        if (ns.Contains(".General", StringComparison.Ordinal))
        {
            EnsureArea("General");
            return;
        }
        if (ns.Contains(".Settings", StringComparison.Ordinal))
        {
            EnsureArea("Settings");
            return;
        }
        if (ns.Contains(".About", StringComparison.Ordinal))
        {
            EnsureArea("About");
            return;
        }
        if (ns.Contains(".BugReports", StringComparison.Ordinal))
        {
            EnsureArea("BugReports");
            return;
        }
        if (ns.Contains(".CommandPalette", StringComparison.Ordinal))
        {
            EnsureArea("CommandPalette");
        }
    }

    public static void EnsureDataGrid()
    {
        if (s_data_grid)
            return;
        s_data_grid = true;
        AddResource("avares://QX/Themes/DataGrid.axaml");
        AddStyle("avares://Avalonia.Controls.DataGrid/Themes/Fluent.xaml");
    }

    public static void EnsureEditor()
    {
        if (s_editor)
            return;
        s_editor = true;
        AddStyle("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml");
        AddStyle("avares://QX/Themes/Editor.axaml");
    }

    public static void EnsureMedia()
    {
        if (s_media)
            return;
        s_media = true;
        AddResource("avares://QX/Themes/Controls/Media.axaml");
    }

    public static void EnsureConsole()
    {
        if (s_console)
            return;
        s_console = true;
        AddResource("avares://QX/Themes/Controls/Console.axaml");
    }

    public static void EnsureRunButton()
    {
        if (s_run_button)
            return;
        s_run_button = true;
        AddResource("avares://QX/Themes/Controls/RunButton.axaml");
    }

    public static void EnsureArea(string area) =>
        AddResource($"avares://QX/Themes/Areas/{area}.axaml");

    static void AddResource(string uri)
    {
        Application? app = Application.Current;
        if (app is null || !s_loaded_resources.Add(uri))
            return;
        app.Resources.MergedDictionaries.Add(new ResourceInclude(new Uri("avares://QX/"))
        {
            Source = new Uri(uri)
        });
    }

    static void AddStyle(string uri)
    {
        Application? app = Application.Current;
        if (app is null || !s_loaded_styles.Add(uri))
            return;
        app.Styles.Add(new StyleInclude(new Uri("avares://QX/"))
        {
            Source = new Uri(uri)
        });
    }
}
