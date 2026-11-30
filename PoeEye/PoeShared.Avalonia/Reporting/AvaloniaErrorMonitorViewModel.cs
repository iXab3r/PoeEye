using System.Reactive.Concurrency;
using System.Reactive.Subjects;
using PoeShared.Modularity;
using PoeShared.Scaffolding;

namespace PoeShared.Reporting;

public interface IErrorMonitorViewModel
{
    ICommandWrapper ReportProblemCommand { get; }
    ICommandWrapper? ThrowExceptionCommand { get; }
}

public sealed class AvaloniaErrorMonitorViewModel : ReactiveComponent, IErrorMonitorViewModel
{
    public AvaloniaErrorMonitorViewModel(IAppArguments arguments, IErrorReportingService reports, IScheduler uiScheduler)
    {
        var report = new MonitorCommand("Report a problem", () => Task.Run(() => reports.ReportProblem()));
        Anchors.Add(report);
        ReportProblemCommand = report;
        if (arguments.IsDebugMode)
        {
            var debug = new MonitorCommand("Throw", () =>
            {
                uiScheduler.Schedule(() => throw new ApplicationException("Exception thrown on UI scheduler"));
                return Task.CompletedTask;
            });
            Anchors.Add(debug);
            ThrowExceptionCommand = debug;
        }
    }

    public ICommandWrapper ReportProblemCommand { get; }
    public ICommandWrapper? ThrowExceptionCommand { get; }

    private sealed class MonitorCommand(string description, Func<Task> execute) : ICommandWrapper, IDisposable
    {
        private readonly Subject<object> executed = new();
        private int busy;
        private volatile bool disposed;

        public bool IsBusy => Volatile.Read(ref busy) != 0;
        public string Error { get; private set; } = "";
        public string Description { get; } = description;
        public IObservable<object> WhenExecuted => executed;
        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => !disposed && !IsBusy;
        public async void Execute(object? parameter) => await ExecuteAsync(parameter);

        public async Task ExecuteAsync(object? parameter = null)
        {
            if (disposed || Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
            Error = "";
            try
            {
                await execute();
                if (!disposed) executed.OnNext(parameter!);
            }
            catch (Exception ex)
            {
                Error = ex.ToString();
                System.Diagnostics.Trace.TraceError(Error);
            }
            finally
            {
                Volatile.Write(ref busy, 0);
                if (!disposed) CanExecuteChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public void Dispose()
        {
            disposed = true;
            executed.OnCompleted();
            executed.Dispose();
        }
    }
}
