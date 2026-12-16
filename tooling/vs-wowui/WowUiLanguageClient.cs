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
        internal static ContentTypeDefinition WowUiContentType { get; set; }

        [Export]
        [FileExtension(".wowui")]
        [ContentType(ContentTypeName)]
        internal static FileExtensionToContentTypeDefinition WowUiFileExtension { get; set; }
    }

    /// <summary>
    /// Visual Studio MEF ILanguageClient connecting directly to the shared Native AOT wowui-lsp server over stdio.
    /// </summary>
    [Export(typeof(ILanguageClient))]
    [ContentType(WowUiContentTypeDefinitions.ContentTypeName)]
    public sealed class WowUiLanguageClient : ILanguageClient
    {
        public string Name => "WowUI Language Server";
        public IEnumerable<string> ConfigurationSections => null;
        public object InitializationOptions => null;
        public IEnumerable<string> FilesToWatch => new[] { "**/*.wowui" };
        public bool ShowNotificationOnInitializeFailed => true;

        public event AsyncEventHandler<EventArgs> StartAsync;
        public event AsyncEventHandler<EventArgs> StopAsync;

        public async Task<Connection> ActivateAsync(CancellationToken token)
        {
            await Task.Yield();
            var asmDir = Path.GetDirectoryName(typeof(WowUiLanguageClient).Assembly.Location) ?? string.Empty;
            var bundledServer = Path.Combine(asmDir, "server", "wowui-lsp.exe");

            var psi = File.Exists(bundledServer)
                ? new ProcessStartInfo(bundledServer, "--stdio")
                : new ProcessStartInfo("dotnet", "wowui-lsp.dll --stdio");

            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;

            var proc = Process.Start(psi);
            if (proc == null) return null;
            return new Connection(proc.StandardOutput.BaseStream, proc.StandardInput.BaseStream);
        }

        public async Task OnLoadedAsync()
        {
            if (StartAsync != null)
            {
                await StartAsync.InvokeAsync(this, EventArgs.Empty);
            }
        }

        public Task OnServerInitializedAsync() => Task.CompletedTask;

        public Task<InitializationFailureContext> OnServerInitializeFailedAsync(ILanguageClientInitializationInfo initializationState)
            => Task.FromResult(new InitializationFailureContext
            {
                FailureMessage = $"Failed to initialize WowUI Language Server: {initializationState.InitializationException?.Message}"
            });
    }
}
