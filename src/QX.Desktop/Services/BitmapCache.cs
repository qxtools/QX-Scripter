using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using Qx.Presentation.Services.Images;
using Qx.Presentation.Threading;

namespace Qx.Desktop.Services;

public sealed class BitmapCache(IImageService images, TimeProvider? time = null)
{
    public const int Capacity = 1024;
    const long MaxMemoryBytes = 96L * 1024 * 1024;
    const int MaxUndecodable = 2048;

    readonly ConcurrentDictionary<string, Task<Bitmap?>> _loading = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, byte> _undecodable = new(StringComparer.Ordinal);
    readonly LinkedList<string> _recent = new();
    readonly Dictionary<string, (Bitmap Image, LinkedListNode<string> Node, long Created, long Bytes)> _memory = new(StringComparer.Ordinal);
    readonly Lock _memory_gate = new();
    readonly TimeProvider _time = time ?? TimeProvider.System;
    long _memory_bytes;

    public Bitmap? Cached(string url)
    {
        lock (_memory_gate)
        {
            if (!_memory.TryGetValue(url, out var entry))
                return null;
            if (HabboUrls.IsUserAvatar(url) && _time.GetElapsedTime(entry.Created) >= HabboUrls.UserAvatarCacheLifetime)
            {
                _recent.Remove(entry.Node);
                _memory.Remove(url);
                _memory_bytes -= entry.Bytes;
                GC.RemoveMemoryPressure(entry.Bytes);
                return null;
            }
            _recent.Remove(entry.Node);
            _recent.AddFirst(entry.Node);
            return entry.Image;
        }
    }

    public async Task<Bitmap?> LoadAsync(string url, bool exactPixels, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        if (Cached(url) is { } image)
            return image;
        if (_undecodable.ContainsKey(url))
            return null;
        var created = new TaskCompletionSource<Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<Bitmap?> loading = _loading.GetOrAdd(url, created.Task);
        if (ReferenceEquals(loading, created.Task))
            FillAsync(url, exactPixels, created).Observe("images");
        return await loading.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    async Task FillAsync(string url, bool exact_pixels, TaskCompletionSource<Bitmap?> loading)
    {
        try
        {
            byte[]? raw = await images.LoadBytesAsync(url, CancellationToken.None).ConfigureAwait(false);
            Bitmap? decoded = raw is null ? null : await Task.Run(() => AvaloniaImageDecoder.Decode(raw, exact_pixels)).ConfigureAwait(false);
            if (raw is not null && decoded is null && !HabboUrls.IsUserAvatar(url))
            {
                if (_undecodable.Count >= MaxUndecodable)
                    _undecodable.Clear();
                _undecodable.TryAdd(url, 0);
            }
            loading.TrySetResult(decoded is null ? null : Remember(url, decoded));
        }
        catch (Exception error)
        {
            loading.TrySetException(error);
        }
        finally
        {
            _loading.TryRemove(url, out _);
        }
    }

    Bitmap Remember(string url, Bitmap image)
    {
        long bytes = EstimateBytes(image);
        lock (_memory_gate)
        {
            if (_memory.TryGetValue(url, out var existing))
            {
                _recent.Remove(existing.Node);
                _recent.AddFirst(existing.Node);
                if (!ReferenceEquals(existing.Image, image))
                    image.Dispose();
                return existing.Image;
            }
            _memory[url] = (image, _recent.AddFirst(url), _time.GetTimestamp(), bytes);
            _memory_bytes += bytes;
            GC.AddMemoryPressure(bytes);
            while ((_memory.Count > Capacity || _memory_bytes > MaxMemoryBytes) && _recent.Last is { } oldest)
            {
                _recent.RemoveLast();
                if (_memory.Remove(oldest.Value, out var evicted))
                {
                    _memory_bytes -= evicted.Bytes;
                    GC.RemoveMemoryPressure(evicted.Bytes);
                }
            }
        }
        return image;
    }

    static long EstimateBytes(Bitmap image)
    {
        var size = image.PixelSize;
        return Math.Max(4096L, (long)size.Width * size.Height * 4L);
    }
}
