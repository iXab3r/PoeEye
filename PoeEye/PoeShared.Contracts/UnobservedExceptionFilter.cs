namespace PoeShared.Reporting;

public static class UnobservedExceptionFilter
{
    // gRPC and HTTP/2 can leave background tasks unobserved during cancellation and shutdown.
    public static bool IsKnown(Exception error) => error?.GetType().Name is
        "RpcException" or "Http2ConnectionException" or nameof(OperationCanceledException) or
        nameof(TaskCanceledException) or nameof(TimeoutException) or nameof(IOException);
}
