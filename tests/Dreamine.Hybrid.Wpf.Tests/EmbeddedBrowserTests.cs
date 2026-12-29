using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using Dreamine.Hybrid.Wpf.Hosting;
using Dreamine.Hybrid.Wpf.Utility;
using Microsoft.Web.WebView2.Core;
using Xunit;

namespace Dreamine.Hybrid.Wpf.Tests;

/// <summary>Tests the public browser factory and offline content with the installed WebView2 runtime.</summary>
[Collection(nameof(HybridWindowsCollection))]
public sealed class EmbeddedBrowserTests(HybridDispatcher windows)
{
    private static readonly string[] CachePartitions = { "User", "Admin" };
    private const string LowResources = "DREAMINE_WEBVIEW2_LOW_RESOURCE_MODE";

    /// <summary>Checks the runtime cache location and opt-in browser switches without navigating.</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData("false", false)]
    [InlineData("true", true)]
    [InlineData("1", true)]
    public Task FactoryConfiguresTheCurrentProcess(string? setting, bool expected)
        => windows.RunAsync(() =>
        {
            var previous = Environment.GetEnvironmentVariable(LowResources);
            try
            {
                Environment.SetEnvironmentVariable(LowResources, setting);
                Assert.False(DesignTimeGuard.IsInDesignMode);
                using var view = HybridWebViewHost.CreateWebView();
                var settings = view.CreationProperties;
                Assert.NotNull(settings);
                using var process = Process.GetCurrentProcess();
                var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Dreamine", "WebView2Cache", process.ProcessName);
                var folder = settings.UserDataFolder;
                Assert.True(Directory.Exists(folder));
                Assert.Equal(root, Path.GetDirectoryName(folder));
                Assert.Contains(Path.GetFileName(folder), CachePartitions);
                if (expected)
                {
                    Assert.Contains("--disable-gpu", settings.AdditionalBrowserArguments);
                    Assert.Contains("--disable-accelerated-video-decode", settings.AdditionalBrowserArguments);
                }
                else
                    Assert.Equal(string.Empty, settings.AdditionalBrowserArguments);
                return Task.CompletedTask;
            }
            finally
            {
                Environment.SetEnvironmentVariable(LowResources, previous);
            }
        });

    /// <summary>Checks argument validation before any browser initialization takes place.</summary>
    [Fact]
    public async Task OfflineViewRequiresAControl()
    {
        var failure = await Assert.ThrowsAsync<ArgumentNullException>(
            () => HybridWebViewHost.ShowOfflineMessageAsync(null!, "local"));
        Assert.Equal("webView", failure.ParamName);
    }

    /// <summary>Navigation completing after a view closes must not bring a disposed browser back to life.</summary>
    [Fact]
    public Task DisposedControlRejectsAnOfflineNavigationWithoutReactivation() => windows.RunAsync(async () =>
    {
        var browser = HybridWebViewHost.CreateWebView();
        browser.Dispose();
        await HybridWebViewHost.ShowOfflineMessageAsync(browser, "about:blank");
        Assert.False(browser.IsLoaded);
        Assert.Null(browser.Parent);
    });

    /// <summary>Checks the offline document and encoded address in an isolated, invisible browser.</summary>
    [Fact]
    public Task OfflinePageDisplaysTheAddressAsText() => windows.RunAsync(async () =>
    {
        var profile = Directory.CreateTempSubdirectory("dreamine-view-");
        const string address = "https://offline.invalid/camera?name=<A>&channel=2";
        var window = new Window
        {
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
            Opacity = 0, Width = 280, Height = 160
        };
        var browser = HybridWebViewHost.CreateWebView();
        var navigation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void PageReady(object? sender, CoreWebView2NavigationCompletedEventArgs args)
            => navigation.TrySetResult(args.IsSuccess);
        void BrowserExited(object? sender, CoreWebView2BrowserProcessExitedEventArgs args)
            => exited.TrySetResult();
        CoreWebView2Environment? runtime = null;
        try
        {
            browser.CreationProperties.UserDataFolder = profile.FullName;
            window.Content = browser;
            window.Show();
            await browser.EnsureCoreWebView2Async().WaitAsync(TimeSpan.FromSeconds(20));
            runtime = browser.CoreWebView2.Environment;
            runtime.BrowserProcessExited += BrowserExited;
            browser.NavigationCompleted += PageReady;
            await HybridWebViewHost.ShowOfflineMessageAsync(browser, address);
            Assert.True(await navigation.Task.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Equal("Server Offline", browser.CoreWebView2.DocumentTitle);
            var value = await browser.ExecuteScriptAsync("document.querySelector('b').textContent");
            Assert.Equal(address, JsonSerializer.Deserialize<string>(value));
            Assert.Equal("0", await browser.ExecuteScriptAsync("document.querySelector('b').childElementCount"));
        }
        finally
        {
            browser.NavigationCompleted -= PageReady;
            window.Close();
            browser.Dispose();
            if (runtime != null)
            {
                await exited.Task.WaitAsync(TimeSpan.FromSeconds(10));
                runtime.BrowserProcessExited -= BrowserExited;
            }
            profile.Delete(recursive: true);
        }
    });
}
