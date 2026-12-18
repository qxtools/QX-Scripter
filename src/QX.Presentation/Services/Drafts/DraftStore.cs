using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.Json;
using Qx.Diagnostics;
using Qx.Presentation.Platform;
using Qx.Presentation.Services.Files;
using Qx.Presentation.Services.Library;

namespace Qx.Presentation.Services.Drafts;

public sealed record Draft(string Name, string Code, string? Path = null, CommunityOrigin? Community = null);

public interface IDraftStore
{
    Task<IReadOnlyList<Draft>> LoadAsync(CancellationToken cancellationToken);

    Task SaveAsync(IReadOnlyList<Draft> drafts, CancellationToken cancellationToken);

    Task ClearAsync(CancellationToken cancellationToken);

    bool SaveNow(IReadOnlyList<Draft> drafts, TimeSpan budget);

    void Seal();
}

[JsonSourceGenerationOptions(
    WriteIndented = false,
    PropertyNameCaseInsensitive = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(List<Draft>))]
internal sealed partial class DraftJson : JsonSerializerContext;

public sealed class DraftStore : IDraftStore, IDisposable
{
    static readonly ConcurrentDictionary<string, byte> s_active_paths = new(PathComparison.Comparer);

    readonly string _legacy_path;
    readonly string _directory;
    readonly string _stem;
    readonly string _extension;
    readonly string _instance_id;
    readonly string _path;
    readonly SemaphoreSlim _gate = new(1, 1);
    List<Draft>? _saved;
    int _sealed;

    public DraftStore(IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _legacy_path = PathComparison.Full(paths.DraftsFile);
        _directory = Path.GetDirectoryName(_legacy_path)!;
        _stem = Path.GetFileNameWithoutExtension(_legacy_path);
        _extension = Path.GetExtension(_legacy_path);
        _instance_id = Guid.NewGuid().ToString("N")[..12];
        _path = Path.Combine(_directory, $"{_stem}-{Environment.ProcessId}-{_instance_id}{_extension}");
        s_active_paths.TryAdd(_path, 0);
    }

    public bool IsSealed => Volatile.Read(ref _sealed) != 0;

    public async Task<IReadOnlyList<Draft>> LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var claimed = new List<(string Original, string Claimed)>();
        try
        {
            if (!Directory.Exists(_directory))
                return [];
            var recovered = new List<Draft>();
            foreach (string candidate in FindRecoverableFiles())
            {
                cancellationToken.ThrowIfCancellationRequested();
                string claim = candidate + ".claiming-" + _instance_id;
                try
                {
                    File.Move(candidate, claim, overwrite: false);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
                claimed.Add((candidate, claim));
                try
                {
                    string json = await File.ReadAllTextAsync(claim, cancellationToken).ConfigureAwait(false);
                    List<Draft>? drafts = JsonSerializer.Deserialize(json, DraftJson.Default.ListDraft);
                    if (drafts is not null)
                        recovered.AddRange(drafts.Where(draft => draft.Code is not null && draft.Name is not null));
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
                {
                    Diag.Warn($"Could not read draft file {Path.GetFileName(candidate)}: {error.Message}", "drafts");
                }
            }
            if (claimed.Count == 0)
                return [];
            if (recovered.Count > 0)
            {
                try
                {
                    await Task.Run(() => WriteAsync(recovered, cancellationToken), cancellationToken).ConfigureAwait(false);
                    _saved = [.. recovered];
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Diag.Warn($"Could not claim recovered drafts: {error.Message}", "drafts");
                    RestoreClaimed(claimed);
                    return recovered;
                }
            }
            DeleteClaimed(claimed);
            return recovered;
        }
        catch (OperationCanceledException)
        {
            RestoreClaimed(claimed);
            throw;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            RestoreClaimed(claimed);
            return [];
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(IReadOnlyList<Draft> drafts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        if (IsSealed)
            return;
        if (drafts.Count == 0)
        {
            await ClearAsync(cancellationToken).ConfigureAwait(false);
            return;
        }
        List<Draft> snapshot = [.. drafts];
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsSealed || _saved is not null && snapshot.SequenceEqual(_saved) && File.Exists(_path))
                return;
            await Task.Run(() => WriteAsync(snapshot, cancellationToken), cancellationToken).ConfigureAwait(false);
            _saved = snapshot;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        if (IsSealed)
            return;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsSealed)
            {
                if (File.Exists(_path))
                    File.Delete(_path);
                _saved = null;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            _gate.Release();
        }
    }

    public bool SaveNow(IReadOnlyList<Draft> drafts, TimeSpan budget)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        if (IsSealed || !_gate.Wait(budget))
            return false;
        string staging = _path + ".tmp";
        try
        {
            if (IsSealed)
                return false;
            if (drafts.Count == 0)
            {
                if (File.Exists(_path))
                    File.Delete(_path);
                _saved = null;
                return true;
            }
            List<Draft> snapshot = [.. drafts];
            Directory.CreateDirectory(_directory);
            using (var stream = File.Create(staging))
                JsonSerializer.Serialize(stream, snapshot, DraftJson.Default.ListDraft);
            File.Move(staging, _path, overwrite: true);
            _saved = snapshot;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            TryDelete(staging);
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Seal() => Interlocked.Exchange(ref _sealed, 1);

    public void Dispose()
    {
        s_active_paths.TryRemove(_path, out _);
        _gate.Dispose();
    }

    async Task WriteAsync(List<Draft> snapshot, CancellationToken cancellation_token)
    {
        string staging = _path + ".tmp";
        try
        {
            Directory.CreateDirectory(_directory);
            await using (var stream = new FileStream(staging, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous))
                await JsonSerializer.SerializeAsync(stream, snapshot, DraftJson.Default.ListDraft, cancellation_token).ConfigureAwait(false);
            cancellation_token.ThrowIfCancellationRequested();
            File.Move(staging, _path, overwrite: true);
        }
        catch
        {
            TryDelete(staging);
            throw;
        }
    }

    List<string> FindRecoverableFiles()
    {
        var files = new List<string>();
        if (File.Exists(_legacy_path))
            files.Add(_legacy_path);
        try
        {
            string pattern = $"{_stem}-*{_extension}";
            foreach (string candidate in Directory.EnumerateFiles(_directory, pattern))
            {
                string full = PathComparison.Full(candidate);
                if (PathComparison.Same(full, _path))
                    continue;
                if (!string.Equals(Path.GetExtension(full), _extension, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!TryParseOwnerPid(Path.GetFileName(full), out int pid))
                    continue;
                if (IsLiveOwner(full, pid))
                    continue;
                files.Add(full);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
        return files;
    }

    bool TryParseOwnerPid(string file_name, out int pid)
    {
        pid = 0;
        string prefix = _stem + "-";
        if (!file_name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !file_name.EndsWith(_extension, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        ReadOnlySpan<char> body = file_name.AsSpan(prefix.Length, file_name.Length - prefix.Length - _extension.Length);
        int dash = body.IndexOf('-');
        if (dash <= 0 || dash == body.Length - 1)
            return false;
        return int.TryParse(body[..dash], NumberStyles.None, CultureInfo.InvariantCulture, out pid) && pid > 0;
    }

    static bool IsLiveOwner(string path, int pid)
    {
        if (s_active_paths.ContainsKey(path))
            return true;
        if (pid == Environment.ProcessId)
            return false;
        DateTime write_utc;
        try
        {
            write_utc = File.GetLastWriteTimeUtc(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return true;
        }
        try
        {
            using Process owner = Process.GetProcessById(pid);
            if (owner.HasExited)
                return false;
            try
            {
                if (owner.StartTime.ToUniversalTime() > write_utc.AddSeconds(2))
                    return false;
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException or NotSupportedException)
            {
            }
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (Win32Exception)
        {
            return true;
        }
    }

    static void RestoreClaimed(List<(string Original, string Claimed)> claimed)
    {
        foreach ((string original, string claim) in claimed)
        {
            try
            {
                if (File.Exists(claim) && !File.Exists(original))
                    File.Move(claim, original, overwrite: false);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    static void DeleteClaimed(List<(string Original, string Claimed)> claimed)
    {
        foreach ((_, string claim) in claimed)
            TryDelete(claim);
    }

    static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }
}
