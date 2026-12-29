using System.Windows;
using Dreamine.Hybrid.Wpf.Hosting;
using Dreamine.Hybrid.Wpf.Interfaces;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Dreamine.Hybrid.Wpf.Tests;

/// <summary>Tests ownership transfer and exception ordering at the WPF boundary.</summary>
[Collection(nameof(HybridWindowsCollection))]
public sealed class WpfHostExitTests(HybridDispatcher windows)
{
    private static readonly string[] FailedStartCalls = { "start", "dispose" };
    private static readonly string[] FailedInjectionCalls = { "start", "inject", "stop", "dispose" };

    /// <summary>A null host fails before startup.</summary>
    [Fact]
    public void RequiresHost()
    {
        var error = Assert.Throws<ArgumentNullException>(() =>
            DreamineWpfHostExtensions.RunDreamineWpfApp<Application>(null!));
        Assert.Equal("host", error.ParamName);
    }

    /// <summary>A failed start never runs StopAsync, even if Dispose also fails.</summary>
    /// <param name="disposeFails">Whether a second exception is expected during cleanup.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedStartReleasesHostOnce(bool disposeFails)
    {
        var host = new TestHost { StartFails = true, DisposeFails = disposeFails };
        var error = Assert.Throws<InvalidOperationException>(() => host.RunDreamineWpfApp<Application>());
        Assert.Same(host.Failure, error);
        Assert.Equal(FailedStartCalls, host.Calls);
        if (disposeFails)
            Assert.Same(host.Disposal, error.Data["Dreamine.Wpf.Dispose"]);
    }

    /// <summary>Service-provider injection failure still stops and disposes the already started host.</summary>
    /// <returns>The STA test result.</returns>
    [Fact]
    public async Task InjectionFailurePreservesAllThreeExceptions()
    {
        await windows.RunAsync(() =>
        {
            var host = windows.Host;
            var error = Assert.IsType<InvalidOperationException>(windows.InjectionFailure);
            Assert.Same(host.Failure, error);
            Assert.Same(host.Stopping, error.Data["Dreamine.Wpf.Stop"]);
            Assert.Same(host.Disposal, error.Data["Dreamine.Wpf.Dispose"]);
            Assert.Equal(FailedInjectionCalls, host.Calls);
            return Task.CompletedTask;
        });
    }

    internal sealed class FailedApp : Application, IDreamineServiceProviderAware
    {
        public void SetServiceProvider(IServiceProvider serviceProvider)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var provider = (TestHost)serviceProvider;
            provider.Calls.Add("inject");
            throw provider.Failure;
        }
    }

    internal sealed class TestHost : IHost, IServiceProvider
    {
        internal bool StartFails { get; init; }
        internal bool DisposeFails { get; init; }
        internal InvalidOperationException Failure { get; } = new("primary");
        internal Exception Stopping { get; } = new InvalidOperationException("stop");
        internal Exception Disposal { get; } = new InvalidOperationException("dispose");
        internal List<string> Calls { get; } = new();
        public IServiceProvider Services => this;
        public object? GetService(Type serviceType) => throw new NotSupportedException();

        public Task StartAsync(CancellationToken cancellationToken)
        {
            Calls.Add("start");
            return StartFails ? Task.FromException(Failure) : Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            Calls.Add("stop");
            return Task.FromException(Stopping);
        }

        public void Dispose()
        {
            Calls.Add("dispose");
            if (DisposeFails) throw Disposal;
        }
    }
}
