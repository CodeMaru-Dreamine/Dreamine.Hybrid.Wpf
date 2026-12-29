using System.Windows;
using System.Windows.Threading;
using Dreamine.Hybrid.Wpf.Hosting;
using Xunit;

namespace Dreamine.Hybrid.Wpf.Tests;

/// <summary>Keeps the process-wide WPF application alive for all browser and host checks.</summary>
[CollectionDefinition(nameof(HybridWindowsCollection), DisableParallelization = true)]
public sealed class HybridWindowsCollection : ICollectionFixture<HybridDispatcher>;

/// <summary>Owns one STA dispatcher and shuts it down after the last control has been released.</summary>
public sealed class HybridDispatcher : IAsyncLifetime
{
    private readonly TaskCompletionSource<Dispatcher> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal WpfHostExitTests.TestHost Host { get; } = new() { DisposeFails = true };
    internal Exception? InjectionFailure { get; private set; }

    /// <summary>Starts the shared application on its own dispatcher.</summary>
    public async Task InitializeAsync()
    {
        var thread = new Thread(RunDispatcher) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await _started.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    private void RunDispatcher()
    {
        try
        {
            // WPF allows only one Application per process, even after Shutdown.
            // The failed host owns no controls and has already stopped and disposed.
            InjectionFailure = Record.Exception(() => Host.RunDreamineWpfApp<WpfHostExitTests.FailedApp>());
            var app = Application.Current ?? throw new InvalidOperationException("WPF application was not created.");
            _started.SetResult(app.Dispatcher);
            app.Run();
            _stopped.SetResult();
        }
        catch (Exception error)
        {
            if (!_started.TrySetException(error))
                _stopped.SetException(error);
        }
    }

    internal async Task RunAsync(Func<Task> action)
    {
        var dispatcher = await _started.Task;
        await dispatcher.InvokeAsync(action).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(50));
    }

    /// <summary>Ends WPF after all tests, independently of test order.</summary>
    public async Task DisposeAsync()
    {
        if (!_started.Task.IsCompletedSuccessfully) return;
        var dispatcher = await _started.Task;
        await dispatcher.InvokeAsync(() => Application.Current.Shutdown());
        await _stopped.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }
}
