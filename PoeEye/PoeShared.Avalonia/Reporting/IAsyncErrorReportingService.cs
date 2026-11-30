using PoeShared.UI;

namespace PoeShared.Reporting;

/// <summary>Optional desktop support for waiting on the report dialog and handling background errors.</summary>
public interface IAsyncErrorReportingService : IErrorReportingService
{
    Task ShowAsync(ExceptionDialogConfig config);
    void HandleUnobservedException(UnobservedTaskExceptionEventArgs args);
}

/// <summary>Filters task errors before a host decides how to report them.</summary>
public interface IUnobservedExceptionPolicy
{
    bool ShouldReportUnobservedException(UnobservedTaskExceptionEventArgs args);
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
        if (service.ShouldReportUnobservedException(args)) service.ReportProblem(args.Exception);
    }

    public static bool ShouldReportUnobservedException(this IErrorReportingService service, UnobservedTaskExceptionEventArgs args)
    {
        if (service is IUnobservedExceptionPolicy policy)
            return IsUnexpected(args) && policy.ShouldReportUnobservedException(args);
        if (service is IAsyncErrorReportingService asyncService)
        {
            // Older async overrides own the entire notification, including their own dialog when applicable.
            asyncService.HandleUnobservedException(args);
            return false;
        }
        return IsUnexpected(args);
    }

    internal static bool IsUnexpected(UnobservedTaskExceptionEventArgs args)
    {
        if (args.Observed) return false;
        if (!UnobservedExceptionFilter.IsKnown(args.Exception.InnerException)) return true;
        args.SetObserved();
        return false;
    }
}
