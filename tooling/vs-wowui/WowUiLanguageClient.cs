using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.LanguageServer.Client;
using Microsoft.VisualStudio.Threading;
using Microsoft.VisualStudio.Utilities;

namespace WowUI.VisualStudio
{
    internal static class WowUiContentTypeDefinitions
    {
        public const string ContentTypeName = "wowui";

        [Export]
        [Name(ContentTypeName)]
        [BaseDefinition(CodeRemoteContentDefinition.CodeRemoteContentTypeName)]
        internal static ContentTypeDefinition? WowUiContentType { get; set; }

        [Export]
        [FileExtension(".wowui")]
        [ContentType(ContentTypeName)]
        internal static FileExtensionToContentTypeDefinition? WowUiFileExtension { get; set; }
    }

    /// <summary>
    /// Visual Studio MEF ILanguageClient connecting directly to the shared Native AOT wowui-lsp server over stdio.
    /// </summary>
    [Export(typeof(ILanguageClient))]
    [ContentType(WowUiContentTypeDefinitions.ContentTypeName)]
    public sealed class WowUiLanguageClient : ILanguageClient, IDisposable
    {
        private static readonly string[] WatchedFileGlobs =
        {
            "**/*.wowui",
            "**/*.cs",
            "**/*.css",
            "**/*.less",
            "**/*.svg"
        };

        private readonly object _processLock = new object();
        private Process? _serverProcess;
        private bool _disposed;

        /// <summary>Custom LSP request method for retrieving a virtual projected C# document (<c>.g.cs</c>).</summary>
        public const string ProjectedDocumentMethod = "wowui/projectedDocument";

        /// <summary>Custom LSP server-to-client notification pushed when a projected C# document updates or is removed.</summary>
        public const string ProjectedDocumentChangedNotification = "wowui/projectedDocumentChanged";

        /// <summary>Custom LSP request method for bidirectional UTF-16 position mapping between <c>.wowui</c> and <c>.g.cs</c>.</summary>
        public const string MapPositionMethod = "wowui/mapPosition";

        public string Name => "WowUI Language Server";
        public IEnumerable<string>? ConfigurationSections => null;
        public object? InitializationOptions => null;
        public IEnumerable<string> FilesToWatch => WatchedFileGlobs;
        public bool ShowNotificationOnInitializeFailed => true;

        public event AsyncEventHandler<EventArgs>? StartAsync;
        public event AsyncEventHandler<EventArgs>? StopAsync;

        /// <summary>
        /// Raised when a <c>wowui/projectedDocumentChanged</c> notification JSON payload is forwarded
        /// from <c>wowui-lsp</c> for host Roslyn workspace synchronization and diagnostics inspection.
        /// </summary>
        public event EventHandler<string>? ProjectedDocumentChanged;

        /// <summary>
        /// Dispatches a raw <c>wowui/projectedDocumentChanged</c> JSON payload to subscribers of
        /// <see cref="ProjectedDocumentChanged"/>.
        /// </summary>
        /// <param name="projectedDocumentJson">Serialized JSON payload of the projected document notification.</param>
        public void OnProjectedDocumentChanged(string projectedDocumentJson)
        {
            if (string.IsNullOrEmpty(projectedDocumentJson))
            {
                return;
            }

            ProjectedDocumentChanged?.Invoke(this, projectedDocumentJson);
        }

        /// <summary>Resolves the bundled Native AOT wowui-lsp.exe path next to this extension assembly.</summary>
        public static string ResolveBundledServerPath()
        {
            var asmDir = Path.GetDirectoryName(typeof(WowUiLanguageClient).Assembly.Location) ?? string.Empty;
            return Path.Combine(asmDir, "server", "wowui-lsp.exe");
        }

        public async Task<Connection?> ActivateAsync(CancellationToken token)
        {
            await Task.Yield();
            token.ThrowIfCancellationRequested();

            var bundledServer = ResolveBundledServerPath();
            var psi = File.Exists(bundledServer)
                ? new ProcessStartInfo(bundledServer, "--stdio")
                : new ProcessStartInfo("dotnet", "wowui-lsp.dll --stdio");

            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = false;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;

            Process? proc;
            try
            {
                proc = Process.Start(psi);
            }
            catch
            {
                return null;
            }

            if (proc == null)
            {
                return null;
            }

            lock (_processLock)
            {
                if (_disposed)
                {
                    TryTerminateProcess(proc);
                    return null;
                }

                if (_serverProcess != null && !ReferenceEquals(_serverProcess, proc))
                {
                    TryTerminateProcess(_serverProcess);
                }

                _serverProcess = proc;
            }

            return new Connection(proc.StandardOutput.BaseStream, proc.StandardInput.BaseStream);
        }

        public async Task OnLoadedAsync()
        {
            var handler = StartAsync;
            if (handler != null)
            {
                await handler.InvokeAsync(this, EventArgs.Empty).ConfigureAwait(false);
            }
        }

        public async Task StopServerAsync()
        {
            var handler = StopAsync;
            if (handler != null)
            {
                await handler.InvokeAsync(this, EventArgs.Empty).ConfigureAwait(false);
            }

            StopActiveProcess();
        }

        public Task OnServerInitializedAsync() => Task.CompletedTask;

        public Task<InitializationFailureContext?> OnServerInitializeFailedAsync(ILanguageClientInitializationInfo initializationState)
            => Task.FromResult<InitializationFailureContext?>(new InitializationFailureContext
            {
                FailureMessage = $"Failed to initialize WowUI Language Server: {initializationState?.InitializationException?.Message}"
            });

        public void Dispose()
        {
            lock (_processLock)
            {
                if (_disposed) return;
                _disposed = true;
            }

            StopActiveProcess();
        }

        private void StopActiveProcess()
        {
            Process? proc;
            lock (_processLock)
            {
                proc = _serverProcess;
                _serverProcess = null;
            }

            if (proc != null)
            {
                TryTerminateProcess(proc);
            }
        }

        private static void TryTerminateProcess(Process proc)
        {
            try
            {
                if (!proc.HasExited)
                {
                    try { proc.StandardInput.Close(); } catch { }
                    if (!proc.WaitForExit(1000))
                    {
                        proc.Kill();
                    }
                }
            }
            catch
            {
                // Best-effort cleanup on shutdown.
            }
            finally
            {
                proc.Dispose();
            }
        }
    }
}
