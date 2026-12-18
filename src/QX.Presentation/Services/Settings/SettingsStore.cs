using System.Globalization;
using System.Text.Json;
using Qx.Diagnostics;
using Qx.Presentation.Platform;
using Qx.Presentation.Services.Files;
using Qx.Presentation.Threading;

namespace Qx.Presentation.Services.Settings;

public sealed class SettingsStore : ISettingsStore, IDisposable
{
    public const int MaxRememberedPanels = 200;
    public const double MinEditorFontSize = 8;
    public const double MaxEditorFontSize = 32;

    static readonly Lock s_preload_gate = new();
    static string? s_preload_path;
    static Task<LoadOutcome>? s_preload_task;

    readonly string _path;
    readonly AtomicJsonFile _file;
    bool _load_failed;

    public static void Preload(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        lock (s_preload_gate)
        {
            s_preload_path = path;
            s_preload_task = Task.Run(() => Load(path));
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSTHRD002")]
    public SettingsStore(IAppPaths paths, IUiDispatcher dispatcher, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _path = paths.SettingsFile;
        Task<LoadOutcome>? preloaded = null;
        lock (s_preload_gate)
        {
            if (string.Equals(s_preload_path, _path, StringComparison.OrdinalIgnoreCase))
            {
                preloaded = s_preload_task;
                s_preload_path = null;
                s_preload_task = null;
            }
        }
        LoadOutcome outcome = preloaded is not null ? preloaded.GetAwaiter().GetResult() : Load(_path);
        Current = outcome.Document;
        _load_failed = outcome.LoadFailed;
        _file = new AtomicJsonFile(_path, "settings", "Settings could not be saved", () => SettingsCodec.Write(Current), dispatcher, time);
    }

    public SettingsDocument Current { get; private set; }

    public event Action<SettingsDocument>? Changed;

    public void Update(Func<SettingsDocument, SettingsDocument> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        SettingsDocument previous = Current;
        SettingsDocument next = Normalize(change(previous));
        if (next == previous)
            return;
        if (_load_failed && UserPreferenceChanged(previous, next))
        {
            BackupFile(_path, "backup");
            _load_failed = false;
        }
        Current = next;
        Changed?.Invoke(next);
        if (!_load_failed)
            _file.Schedule();
    }

    public ScriptPanelMemory? PanelFor(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return Current.Panels?.TryGetValue(path, out ScriptPanelMemory? memory) == true ? memory : null;
    }

    public void RememberPanel(string path, bool panel, IReadOnlyDictionary<string, string>? values)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var memory = new ScriptPanelMemory
        {
            Panel = panel,
            Values = values is { Count: > 0 } ? new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase) : null
        };
        if (PanelFor(path) is { } current && SamePanel(current, memory))
            return;
        Dictionary<string, ScriptPanelMemory> panels = Keyed(Current.Panels);
        panels[path] = memory;
        if (panels.Count > MaxRememberedPanels)
        {
            foreach (string known in panels.Keys.ToArray())
            {
                if (!string.Equals(known, path, StringComparison.OrdinalIgnoreCase) && !File.Exists(known))
                    panels.Remove(known);
            }
        }
        Update(document => document with { Panels = panels });
    }

    public void ForgetPanel(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (PanelFor(path) is null)
            return;
        Dictionary<string, ScriptPanelMemory> panels = Keyed(Current.Panels);
        panels.Remove(path);
        Update(document => document with { Panels = panels });
    }

    public Task FlushAsync(CancellationToken cancellationToken) =>
        _load_failed ? Task.CompletedTask : _file.FlushAsync(cancellationToken);

    public bool FlushNow(TimeSpan budget) =>
        _load_failed || _file.FlushNow(budget);

    public void Dispose() => _file.Dispose();

    static LoadOutcome Load(string path)
    {
        if (!File.Exists(path))
            return new LoadOutcome(new SettingsDocument { Theme = ThemeMode.System }, false);

        string? text = null;
        Exception? read_error = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                text = File.ReadAllText(path);
                read_error = null;
                break;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                read_error = error;
                if (attempt < 2)
                    Thread.Sleep(50);
            }
        }

        if (read_error is not null || text is null)
        {
            Diag.Warn($"Settings could not be read and will not be overwritten automatically: {read_error?.Message}", "settings");
            return new LoadOutcome(new SettingsDocument(), true);
        }

        try
        {
            SettingsDocument loaded = SettingsCodec.Read(text);
            return new LoadOutcome(Normalize(loaded with { Panels = loaded.Panels is null ? null : Keyed(loaded.Panels) }), false);
        }
        catch (JsonException error)
        {
            string? backup = BackupFile(path, "corrupt");
            Diag.Warn(
                backup is not null
                    ? $"Settings file was corrupt and backed up to {Path.GetFileName(backup)}: {error.Message}"
                    : $"Settings file was corrupt and defaults were loaded: {error.Message}",
                "settings");
            return new LoadOutcome(new SettingsDocument(), false);
        }
    }

    static string? BackupFile(string path, string tag)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            string directory = Path.GetDirectoryName(path) ?? ".";
            string stem = Path.GetFileNameWithoutExtension(path);
            string extension = Path.GetExtension(path);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            for (int index = 0; index < 100; index++)
            {
                string suffix = index == 0 ? stamp : $"{stamp}-{index}";
                string candidate = Path.Combine(directory, $"{stem}.{tag}.{suffix}{extension}");
                if (File.Exists(candidate))
                    continue;
                File.Copy(path, candidate, overwrite: false);
                return candidate;
            }
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    static bool UserPreferenceChanged(SettingsDocument before, SettingsDocument after) =>
        before.Dark != after.Dark ||
        before.Theme != after.Theme ||
        before.Topmost != after.Topmost ||
        before.OutputWrap != after.OutputWrap ||
        before.EditorWrap != after.EditorWrap ||
        !before.EditorFontSize.Equals(after.EditorFontSize) ||
        before.RestoreSession != after.RestoreSession;

    static SettingsDocument Normalize(SettingsDocument document)
    {
        double size = Math.Clamp(document.EditorFontSize, MinEditorFontSize, MaxEditorFontSize);
        return size.Equals(document.EditorFontSize) ? document : document with { EditorFontSize = size };
    }

    static Dictionary<string, ScriptPanelMemory> Keyed(IReadOnlyDictionary<string, ScriptPanelMemory>? panels)
    {
        var keyed = new Dictionary<string, ScriptPanelMemory>(StringComparer.OrdinalIgnoreCase);
        if (panels is null)
            return keyed;
        foreach ((string path, ScriptPanelMemory memory) in panels)
            keyed[path] = memory;
        return keyed;
    }

    static bool SamePanel(ScriptPanelMemory left, ScriptPanelMemory right)
    {
        if (left.Panel != right.Panel)
            return false;
        int count = left.Values?.Count ?? 0;
        if (count != (right.Values?.Count ?? 0))
            return false;
        if (count == 0)
            return true;
        foreach ((string name, string value) in left.Values!)
        {
            if (!right.Values!.TryGetValue(name, out string? other) || !string.Equals(value, other, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    readonly record struct LoadOutcome(SettingsDocument Document, bool LoadFailed);
}
