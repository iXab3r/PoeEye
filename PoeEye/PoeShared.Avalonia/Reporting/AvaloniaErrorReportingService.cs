using Avalonia.Controls;
using Avalonia.Threading;
using PoeShared.UI;

namespace PoeShared.Reporting;

public sealed class AvaloniaErrorReportingService(ProblemReportService presenter,
    Func<(Window Owner, ProblemReportRequest Request)> host, Action<Exception> onFailure) : IAsyncErrorReportingService, IUnobservedExceptionPolicy
{
    private readonly object gate = new();
    private readonly List<IErrorReportItemProvider> providers = [];
    private readonly List<IExceptionInterceptor> interceptors = [];
    private IErrorReportHandler? consumer;
    private int unobservedReportPending;

    public void SetReportConsumer(IErrorReportHandler reportHandler)
    {
        lock (gate)
        {
            if (consumer != null) throw new InvalidOperationException("A report consumer is already configured.");
            consumer = reportHandler;
        }
    }

    public IDisposable AddReportItemProvider(IErrorReportItemProvider provider) => Add(providers, provider);
    public IDisposable AddExceptionInterceptor(IExceptionInterceptor interceptor) => Add(interceptors, interceptor);

    private IDisposable Add<T>(List<T> list, T value) where T : class
    {
        ArgumentNullException.ThrowIfNull(value);
        lock (gate) list.Add(value);
        return new Registration(() => { lock (gate) list.Remove(value); });
    }

    public bool ShouldReportUnobservedException(UnobservedTaskExceptionEventArgs e)
    {
        if (!ErrorReportingServiceExtensions.IsUnexpected(e)) return false;
        IExceptionInterceptor[] current;
        lock (gate) current = interceptors.ToArray();
        foreach (var interceptor in current)
        {
            try { interceptor.Handle(e); }
            catch (Exception ex) { onFailure(ex); }
            if (e.Observed) return false;
        }
        return true;
    }

    public void HandleUnobservedException(UnobservedTaskExceptionEventArgs e)
    {
        if (!ShouldReportUnobservedException(e) || Interlocked.Exchange(ref unobservedReportPending, 1) != 0) return;
        Dispatcher.UIThread.Post(async () =>
        {
            try { await ShowAsync(new ExceptionDialogConfig { Exception = e.Exception }); }
            catch (Exception ex) { onFailure(ex); }
            finally { Volatile.Write(ref unobservedReportPending, 0); }
        });
    }

    public void ReportProblem(Exception? error = null) => ReportProblem(new ExceptionDialogConfig { Exception = error });
    public void ReportProblem(ExceptionDialogConfig config) => Dispatcher.UIThread.Post(async () =>
    {
        try { await ShowAsync(config); }
        catch (Exception ex) { onFailure(ex); }
    });

    public Task ShowAsync(ExceptionDialogConfig config)
    {
        Dispatcher.UIThread.VerifyAccess();
        var (owner, request) = host();
        lock (gate)
        {
            config = config with
            {
                ReportHandler = config.ReportHandler ?? consumer,
                ItemProviders = [.. providers, .. config.ItemProviders ?? []]
            };
        }
        return presenter.ShowAsync(owner, request with
        {
            ApplicationName = config.AppName ?? request.ApplicationName, Dialog = config
        }, config.Exception);
    }

    private sealed class Registration(Action remove) : IDisposable
    {
        private Action? release = remove;
        public void Dispose() => Interlocked.Exchange(ref release, null)?.Invoke();
    }
}
