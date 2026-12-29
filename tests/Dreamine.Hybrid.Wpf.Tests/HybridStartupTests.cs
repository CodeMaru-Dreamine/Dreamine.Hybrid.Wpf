using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using Dreamine.Hybrid.Messaging;
using Dreamine.Hybrid.Wpf.Controls;
using Dreamine.Hybrid.Wpf.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebView.Wpf;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Xunit;

namespace Dreamine.Hybrid.Wpf.Tests;

/// <summary>Checks the ownership boundary after a partially configured host fails to start.</summary>
[Collection(nameof(HybridWindowsCollection))]
public sealed class HybridStartupTests(HybridDispatcher windows)
{
    /// <summary>Checks both pipeline hooks before a listener is opened.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedPipelineReleasesOnlyTheOwnedProvider(bool afterRouting)
    {
        var failure = new InvalidOperationException("Pipeline configuration failed.");
        using var borrowed = new Resource();
        using var root = new ServiceCollection().AddSingleton(borrowed).BuildServiceProvider();
        Resource? owned = null;
        WebApplication? captured = null;
        void Abort(WebApplication app)
        {
            captured = app;
            owned = app.Services.GetRequiredService<OwnedResource>();
            Assert.Same(borrowed, app.Services.GetRequiredService<Resource>());
            throw failure;
        }

        var options = new DreamineBlazorServerHostOptions
        {
            Host = "127.0.0.1",
            Port = 0,
            AutoRegisterViewModels = false,
            AllowDisposableSharedServices = true,
            ConfigureServices = services => services.AddSingleton(_ => new OwnedResource())
        };
        options.SharedServiceTypes.Add(typeof(Resource));
        if (afterRouting)
            options.ConfigurePipelineAfterRouting = Abort;
        else
            options.ConfigurePipeline = Abort;

        var service = new DreamineBlazorServerHostedService<Root>(root, new InMemoryHybridMessageBus(), options);
        try
        {
            var actual = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.StartAsync(CancellationToken.None));
            Assert.Same(failure, actual);
            Assert.NotNull(owned);
            Assert.Equal(1, owned.Disposals);
            await service.StopAsync(CancellationToken.None);
            Assert.Equal(1, owned.Disposals);
            Assert.Equal(0, borrowed.Disposals);
        }
        finally
        {
            if (captured != null && owned?.Disposals != 1)
                await captured.DisposeAsync();
        }
    }

    /// <summary>A corrected data context can load once after a missing component or services error.</summary>
    [Fact]
    public Task LoadedCanRetryValidationAndThenIsIdempotent() => windows.RunAsync(async () =>
    {
        var registrations = new ServiceCollection();
        registrations.AddWpfBlazorWebView();
        using var services = registrations.BuildServiceProvider();
        var control = new HybridHostControl();
        var view = Assert.IsType<BlazorWebView>(control.FindName("BlazorView"));
        void Load() => control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        var first = Assert.Throws<InvalidOperationException>(Load);
        Assert.Contains(nameof(control.RootComponentType), first.Message);
        control.RootComponentType = typeof(Root);
        var second = Assert.Throws<InvalidOperationException>(Load);
        Assert.Contains(nameof(control.Services), second.Message);
        control.Services = services;
        control.RootSelector = "#test-root";
        Load();
        var component = Assert.Single(view.RootComponents);
        Assert.Equal(control.RootSelector, component.Selector);
        Assert.Equal(typeof(Root), component.ComponentType);
        Assert.Same(services, view.Services);
        Assert.Equal(control.HostPage, view.HostPage);
        Load();
        Assert.Same(component, Assert.Single(view.RootComponents));
        await view.DisposeAsync();
    });

    /// <summary>Confirms a real loopback host serves the instance, static index and configured services.</summary>
    [Fact]
    public async Task LoopbackHostSupportsScopedViewModelsFilesAndRepeatedStop()
    {
        var directory = Directory.CreateTempSubdirectory("hybrid-web-");
        var published = directory.CreateSubdirectory(Path.Combine("wwwroot", "guide", "intro"));
        var index = Path.Combine(published.FullName, "index.html");
        var shared = new SharedStatus();
        using var root = new ServiceCollection().AddSingleton(shared).BuildServiceProvider();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
        var options = new DreamineBlazorServerHostOptions
        {
            Host = IPAddress.Loopback.ToString(),
            Port = 0,
            ContentRootPath = directory.FullName,
            ConfigureServices = services => services.AddSingleton(_ => new OwnedResource())
        };
        options.SharedServiceTypes.Add(typeof(SharedStatus));
        WebApplication? active = null;
        options.ConfigurePipeline = app => active = app;
        options.ConfigurePipelineAfterRouting = app => app.MapGet("/hello", () => "ok");
        var service = new DreamineBlazorServerHostedService<Root>(root, new InMemoryHybridMessageBus(), options);
        try
        {
            await File.WriteAllTextAsync(index, "<main>Guide</main>", timeout.Token);
            await service.StopAsync(timeout.Token);
            await service.StartAsync(timeout.Token);
            Assert.NotNull(active);
            var services = active.Services;
            var server = services.GetRequiredService<IServer>();
            var endpoints = server.Features.Get<IServerAddressesFeature>();
            Assert.NotNull(endpoints);
            client.BaseAddress = new Uri(Assert.Single(endpoints.Addresses));
            Assert.True(client.BaseAddress.IsLoopback);
            Assert.Same(shared, services.GetRequiredService<SharedStatus>());
            var owned = services.GetRequiredService<OwnedResource>();
            using (var left = services.CreateScope())
            using (var right = services.CreateScope())
            {
                var vm = left.ServiceProvider.GetRequiredService<BrowserViewModel>();
                Assert.Same(vm, left.ServiceProvider.GetRequiredService<BrowserViewModel>());
                Assert.NotSame(vm, right.ServiceProvider.GetRequiredService<BrowserViewModel>());
            }

            Assert.Equal(options.InstanceId, await client.GetStringAsync("/_dreamine/instance", timeout.Token));
            Assert.Equal("ok", await client.GetStringAsync("/hello", timeout.Token));
            Assert.Equal("<main>Guide</main>", await client.GetStringAsync("/guide/intro/", timeout.Token));
            using var head = new HttpRequestMessage(HttpMethod.Head, "/guide/intro/");
            using var response = await client.SendAsync(head, timeout.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
            Assert.Empty(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            using var missing = await client.GetAsync("/guide/unpublished/", timeout.Token);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            using var post = await client.PostAsync("/guide/intro/", null, timeout.Token);
            Assert.False(post.IsSuccessStatusCode);
            await service.StopAsync(timeout.Token);
            await service.StopAsync(timeout.Token);
            Assert.Equal(1, owned.Disposals);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Missing or externally disposable dependencies fail before a listener is created.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidBorrowedDependencyIsRejected(bool registered)
    {
        using var borrowed = new Resource();
        var services = new ServiceCollection();
        if (registered)
            services.AddSingleton(borrowed);
        using var root = services.BuildServiceProvider();
        var options = new DreamineBlazorServerHostOptions { Host = "127.0.0.1", Port = 0 };
        options.SharedServiceTypes.Add(typeof(Resource));
        var service = new DreamineBlazorServerHostedService<Root>(root, new InMemoryHybridMessageBus(), options);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartAsync(CancellationToken.None));
        Assert.Contains(registered ? "IDisposable" : "not found", error.Message);
        Assert.Equal(0, borrowed.Disposals);
        await service.StopAsync(CancellationToken.None);
    }

    /// <summary>Starts with an invalid injected dependency and checks the parameter identity.</summary>
    [Fact]
    public void ConstructorChecksAllInputs()
    {
        using var root = new ServiceCollection().BuildServiceProvider();
        var bus = new InMemoryHybridMessageBus();
        var options = new DreamineBlazorServerHostOptions();
        Assert.Equal("rootServiceProvider", Assert.Throws<ArgumentNullException>(
            () => new DreamineBlazorServerHostedService<Root>(null!, bus, options)).ParamName);
        Assert.Equal("messageBus", Assert.Throws<ArgumentNullException>(
            () => new DreamineBlazorServerHostedService<Root>(root, null!, options)).ParamName);
        Assert.Equal("options", Assert.Throws<ArgumentNullException>(
            () => new DreamineBlazorServerHostedService<Root>(root, bus, null!)).ParamName);
    }

    /// <summary>When server cleanup also fails the startup failure must remain available.</summary>
    [Fact]
    public async Task StartupFailureIsPrimaryWhenDisposalFails()
    {
        using var root = new ServiceCollection().BuildServiceProvider();
        var original = new InvalidOperationException("Configuration failed.");
        var disposal = new ArgumentException("Cleanup failed.");
        var options = new DreamineBlazorServerHostOptions
        {
            Host = "127.0.0.1",
            Port = 0,
            ConfigureServices = s => s.AddSingleton(_ => new FailingResource(disposal)),
            ConfigurePipeline = app =>
            {
                app.Services.GetRequiredService<FailingResource>();
                throw original;
            }
        };
        var service = new DreamineBlazorServerHostedService<Root>(root, new InMemoryHybridMessageBus(), options);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartAsync(CancellationToken.None));
        Assert.Same(original, error);
        Assert.Same(disposal, error.Data["Dreamine.Blazor.Dispose"]);
        await service.StopAsync(CancellationToken.None);
    }

    /// <summary>Duplicate starts keep one server alive. A completed stop permits a fresh start.</summary>
    [Fact]
    public async Task RepeatedStartDoesNotOrphanTheFirstServer()
    {
        using var root = new ServiceCollection().BuildServiceProvider();
        using var time = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var instances = new List<(WebApplication App, OwnedResource Probe)>();
        var options = new DreamineBlazorServerHostOptions
        {
            Host = "127.0.0.1",
            Port = 0,
            ConfigureServices = s => s.AddSingleton(_ => new OwnedResource()),
            ConfigurePipeline = app => instances.Add((app, app.Services.GetRequiredService<OwnedResource>()))
        };
        var host = new DreamineBlazorServerHostedService<Root>(root, new InMemoryHybridMessageBus(), options);
        try
        {
            await host.StartAsync(time.Token);
            await host.StartAsync(time.Token);
            await host.StopAsync(time.Token);
            var first = Assert.Single(instances);
            Assert.Equal(1, first.Probe.Disposals);
            await host.StartAsync(time.Token);
            Assert.Equal(2, instances.Count);
            Assert.NotSame(first.App, instances[1].App);
            Assert.Equal(0, instances[1].Probe.Disposals);
            await host.StopAsync(time.Token);
            Assert.All(instances, item => Assert.Equal(1, item.Probe.Disposals));
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
            foreach (var item in instances.Where(i => i.Probe.Disposals == 0))
            {
                await item.App.StopAsync();
                await item.App.DisposeAsync();
            }
        }
    }

    private sealed class StartupBarrier : IHostedService
    {
        internal readonly TaskCompletionSource Began = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Continue = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc/>
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            Began.TrySetResult();
            await Continue.Task.WaitAsync(cancellationToken);
        }

        /// <inheritdoc/>
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>A stop requested during startup must drain the server that is being created.</summary>
    [Fact]
    public async Task StopDuringStartupDoesNotLoseTheOwner()
    {
        using var root = new ServiceCollection().BuildServiceProvider();
        using var time = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var signal = new StartupBarrier();
        OwnedResource? probe = null;
        var options = new DreamineBlazorServerHostOptions
        {
            Host = "127.0.0.1",
            Port = 0,
            ConfigureServices = s => s.AddSingleton<IHostedService>(signal).AddSingleton(_ => new OwnedResource()),
            ConfigurePipeline = app => probe = app.Services.GetRequiredService<OwnedResource>()
        };
        var host = new DreamineBlazorServerHostedService<Root>(root, new InMemoryHybridMessageBus(), options);
        var starting = host.StartAsync(time.Token);
        try
        {
            await signal.Began.Task.WaitAsync(time.Token);
            var stopping = host.StopAsync(time.Token);
            signal.Continue.TrySetResult();
            await Task.WhenAll(starting, stopping).WaitAsync(time.Token);
            Assert.NotNull(probe);
            Assert.Equal(1, probe.Disposals);
        }
        finally
        {
            signal.Continue.TrySetResult();
            try { await starting; }
            finally { await host.StopAsync(CancellationToken.None); }
        }
    }

    /// <summary>A cancelled attempt frees its provider, leaves borrowed objects alone, and permits another start.</summary>
    [Fact]
    public async Task CancelledStartupCanRetryWithANewProvider()
    {
        using var root = new ServiceCollection().BuildServiceProvider();
        using var time = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(time.Token);
        var signal = new StartupBarrier();
        var resources = new List<OwnedResource>();
        var options = new DreamineBlazorServerHostOptions
        {
            Host = "127.0.0.1",
            Port = 0,
            ConfigureServices = s => s.AddSingleton<IHostedService>(signal).AddSingleton(_ => new OwnedResource()),
            ConfigurePipeline = app => resources.Add(app.Services.GetRequiredService<OwnedResource>())
        };
        var host = new DreamineBlazorServerHostedService<Root>(root, new InMemoryHybridMessageBus(), options);
        try
        {
            var first = host.StartAsync(cancel.Token);
            await signal.Began.Task.WaitAsync(time.Token);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(time.Token));
            Assert.Equal(1, Assert.Single(resources).Disposals);
            signal.Continue.TrySetResult();
            await host.StartAsync(time.Token);
            Assert.Equal(2, resources.Count);
            Assert.Equal(0, resources[1].Disposals);
        }
        finally
        {
            signal.Continue.TrySetResult();
            await host.StopAsync(CancellationToken.None);
        }
        Assert.All(resources, resource => Assert.Equal(1, resource.Disposals));
    }

    /// <summary>Concurrent operations cannot use a cancelled wait to retire a server another caller is starting.</summary>
    [Fact]
    public async Task CancellingAQueuedStopLeavesTheStartedServerWithItsOwner()
    {
        using var root = new ServiceCollection().BuildServiceProvider();
        using var time = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(time.Token);
        var signal = new StartupBarrier();
        OwnedResource? owned = null;
        var options = new DreamineBlazorServerHostOptions
        {
            Host = "127.0.0.1",
            Port = 0,
            ConfigureServices = s => s.AddSingleton<IHostedService>(signal).AddSingleton(_ => new OwnedResource()),
            ConfigurePipeline = app => owned = app.Services.GetRequiredService<OwnedResource>()
        };
        var host = new DreamineBlazorServerHostedService<Root>(root, new InMemoryHybridMessageBus(), options);
        var start = host.StartAsync(time.Token);
        try
        {
            await signal.Began.Task.WaitAsync(time.Token);
            var stop = host.StopAsync(cancel.Token);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stop.WaitAsync(time.Token));
            signal.Continue.TrySetResult();
            await start.WaitAsync(time.Token);
            Assert.NotNull(owned);
            Assert.Equal(0, owned.Disposals);
        }
        finally
        {
            signal.Continue.TrySetResult();
            try { await start; }
            finally { await host.StopAsync(CancellationToken.None); }
        }
        Assert.Equal(1, owned.Disposals);
    }

    private sealed class StopError(Exception error) : IHostedService
    {
        /// <inheritdoc/>
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        /// <inheritdoc/>
        public Task StopAsync(CancellationToken cancellationToken) => Task.FromException(error);
    }

    /// <summary>Stop failures remain observable and do not skip disposal or cause a second teardown.</summary>
    [Fact]
    public async Task FailedShutdownStillReleasesOwnedResourcesOnce()
    {
        using var root = new ServiceCollection().BuildServiceProvider();
        using var time = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var original = new InvalidOperationException("Hosted service could not shut down.");
        OwnedResource? probe = null;
        var options = new DreamineBlazorServerHostOptions
        {
            Host = "127.0.0.1",
            Port = 0,
            ConfigureServices = s => s.AddSingleton<IHostedService>(new StopError(original)).AddSingleton(_ => new OwnedResource()),
            ConfigurePipeline = app => probe = app.Services.GetRequiredService<OwnedResource>()
        };
        var host = new DreamineBlazorServerHostedService<Root>(root, new InMemoryHybridMessageBus(), options);
        await host.StartAsync(time.Token);
        var error = await Record.ExceptionAsync(() => host.StopAsync(time.Token));
        Assert.NotNull(error);
        Assert.Same(original, error.GetBaseException());
        Assert.NotNull(probe);
        Assert.Equal(1, probe.Disposals);
        await host.StopAsync(time.Token);
        Assert.Equal(1, probe.Disposals);
    }

    /// <summary>Once acquired, an expired graceful shutdown deadline cannot leave the server owned.</summary>
    [Fact]
    public async Task ExpiredShutdownStillDisposesTheAcquiredServer()
    {
        using var root = new ServiceCollection().BuildServiceProvider();
        using var time = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        OwnedResource? probe = null;
        var options = new DreamineBlazorServerHostOptions
        {
            Host = IPAddress.Loopback.ToString(),
            Port = 0,
            ConfigureServices = s => s.AddSingleton(_ => new OwnedResource()),
            ConfigurePipeline = app => probe = app.Services.GetRequiredService<OwnedResource>()
        };
        var host = new DreamineBlazorServerHostedService<Root>(root, new InMemoryHybridMessageBus(), options);
        try
        {
            await host.StartAsync(time.Token);
            Assert.NotNull(probe);
            var expired = new CancellationToken(canceled: true);
            var result = await Record.ExceptionAsync(() => host.StopAsync(expired).WaitAsync(time.Token));
            Assert.Equal(1, probe.Disposals);
            if (result is not null)
                Assert.IsType<OperationCanceledException>(result.GetBaseException(), exactMatch: false);
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
        Assert.Equal(1, probe.Disposals);
    }

    private sealed class FailingResource(Exception failure) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.FromException(failure);
    }

    private sealed class SharedStatus;

    private sealed class Root : ComponentBase;

    private class Resource : IDisposable
    {
        internal int Disposals { get; private set; }
        public void Dispose() => Disposals++;
    }

    private sealed class OwnedResource : Resource;
}

/// <summary>Public model discovered by the real assembly-based registration path.</summary>
public sealed class BrowserViewModel;
