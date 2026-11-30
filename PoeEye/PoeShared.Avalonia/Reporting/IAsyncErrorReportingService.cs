using PoeShared.UI;

namespace PoeShared.Reporting;

/// <summary>Optional desktop support for waiting on the report dialog and handling background errors.</summary>
public interface IAsyncErrorReportingService : IErrorReportingService
{
    Task ShowAsync(ExceptionDialogConfig config);
    void HandleUnobservedException(UnobservedTaskExceptionEventArgs args);
}

public static class ErrorReportingServiceExtensions
{
    public static Task ShowAsync(this IErrorReportingService service, ExceptionDialogConfig config)
    {
        if (service is IAsyncErrorReportingService asyncService) return asyncService.ShowAsync(config);
        service.ReportProblem(config);
        return Task.CompletedTask;
    }

    public static void HandleUnobservedException(this IErrorReportingService service, UnobservedTaskExceptionEventArgs args)
    {
        if (service is IAsyncErrorReportingService asyncService)
        {
            asyncService.HandleUnobservedException(args);
            return;
        }
        if (args.Observed) return;
        if (UnobservedExceptionFilter.IsKnown(args.Exception.InnerException))
        {
            args.SetObserved();
            return;
        }
        service.ReportProblem(args.Exception);
    }
}
