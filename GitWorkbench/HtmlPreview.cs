using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace GitWorkbench;

internal sealed class HtmlPreview(string browserDataPath) : IDisposable
{
    private const int Width = 960;
    private const int Height = 600;
    private const string Headers =
        "Content-Type: text/html; charset=utf-8\r\n" +
        "Content-Security-Policy: sandbox; default-src 'none'; style-src 'unsafe-inline'; " +
        "img-src data:; font-src data:; base-uri 'none'; form-action 'none'\r\n" +
        "X-DNS-Prefetch-Control: off\r\nCache-Control: no-store";

    private Window? host;
    private WebView2? browser;
    private Task<CoreWebView2>? initialization;
    private string? pageUri;
    private byte[]? document;
    private bool navigationAllowed;
    private bool disposed;

    public async Task<ImageSide> Render(byte[] html, CancellationToken token)
    {
        try
        {
            var core = await (initialization ??= Initialize()).WaitAsync(TimeSpan.FromSeconds(12), token);
            var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnLoaded(object? sender, CoreWebView2NavigationCompletedEventArgs args)
            {
                if (core.Source == pageUri) loaded.TrySetResult(args.IsSuccess);
            }

            using var png = new MemoryStream();
            document = html;
            pageUri = $"https://gitix-preview.invalid/{Guid.NewGuid():N}";
            navigationAllowed = true;
            core.NavigationCompleted += OnLoaded;
            try
            {
                core.Navigate(pageUri);
                if (!await loaded.Task.WaitAsync(TimeSpan.FromSeconds(8), token))
                    return new(null, "HTML 화면을 렌더링하지 못했습니다.");
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, png);
                token.ThrowIfCancellationRequested();
                png.Position = 0;
                var image = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                image.Freeze();
                return new(image, $"HTML 화면 · {image.PixelWidth} × {image.PixelHeight} px");
            }
            finally
            {
                core.NavigationCompleted -= OnLoaded;
                navigationAllowed = false;
                document = null;
            }
        }
        catch (WebView2RuntimeNotFoundException)
        {
            return new(null, "HTML 화면 미리보기에 Microsoft Edge WebView2 런타임이 필요합니다.");
        }
        catch (TimeoutException)
        {
            return new(null, "HTML 화면을 불러오는 시간이 초과되었습니다.");
        }
        catch (COMException)
        {
            return new(null, "HTML 화면을 렌더링하지 못했습니다.");
        }
    }

    private async Task<CoreWebView2> Initialize()
    {
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: browserDataPath);
        ObjectDisposedException.ThrowIf(disposed, this);
        browser = new WebView2();
        host = new Window
        {
            Content = browser, Width = Width, Height = Height, WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false,
            Left = SystemParameters.VirtualScreenLeft - Width - 32,
            Top = SystemParameters.VirtualScreenTop
        };
        host.Show();
        await browser.EnsureCoreWebView2Async(environment);
        ObjectDisposedException.ThrowIf(disposed, this);
        var core = browser.CoreWebView2;
        core.Settings.IsScriptEnabled = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.NavigationStarting += (_, args) =>
        {
            args.Cancel = !navigationAllowed || args.Uri != pageUri;
            if (!args.Cancel) navigationAllowed = false;
        };
        core.FrameNavigationStarting += (_, args) => args.Cancel = true;
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.DownloadStarting += (_, args) => args.Cancel = true;
        core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
        core.LaunchingExternalUriScheme += (_, args) => args.Cancel = true;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, args) =>
        {
            args.Response = args.ResourceContext == CoreWebView2WebResourceContext.Document &&
                args.Request.Uri == pageUri && document is { } bytes
                ? environment.CreateWebResourceResponse(new MemoryStream(bytes, writable: false), 200, "OK", Headers)
                : environment.CreateWebResourceResponse(null, 403, "Forbidden", "");
        };
        return core;
    }

    public void Dispose()
    {
        disposed = true;
        browser?.Dispose();
        host?.Close();
    }
}
