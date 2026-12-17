using Qx.Diagnostics;
using Qx.Presentation.Platform;
using Qx.Presentation.Runtime;
using Qx.Presentation.Services.Editor;
using Qx.Presentation.Threading;
using Qx.Protocol;

namespace Qx.Desktop.Editor;

public sealed class RoslynHostProvider : IEditorWarmup
{
    readonly AsyncOnce<object?> _host;
    readonly DesktopRuntime _runtime;

    public RoslynHostProvider(IAppPaths paths, DesktopRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        WorkingDirectory = paths.ScriptsDirectory;
        _host = new AsyncOnce<object?>(BuildAsync);
    }

    public string WorkingDirectory { get; }

    public async Task<QxRoslynHost?> GetAsync(CancellationToken cancellationToken) =>
        (QxRoslynHost?)await _host.GetAsync(cancellationToken).ConfigureAwait(false);

    public void WarmUp() => _host.GetAsync().Observe("editor");

    async Task<object?> BuildAsync()
    {
        try
        {
            Qx.Scripter.ScripterRuntime ready = await _runtime.WaitReadyAsync().ConfigureAwait(false);
            return CreateHost(ready.Messages);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Diag.Warn($"Editor code-intelligence unavailable ({error.Message}); scripts still run.", "editor");
            return null;
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static object CreateHost(IMessageResolver messages) => new QxRoslynHost(messages);
}
