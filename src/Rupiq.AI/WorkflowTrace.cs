using System.Diagnostics;

namespace Rupiq.AI.Workflows;

public static class WorkflowTrace
{
    public static readonly ActivitySource Source = new("Rupiq.Workflows");

    // Operation names come only from registered tools and application constants.
    public static async Task<T> Measure<T>(string operation, Func<Task<T>> execute)
    {
        using var span = Source.StartActivity(operation);
        try
        {
            return await execute();
        }
        catch (OperationCanceledException)
        {
            span?.SetTag("rupiq.cancelled", true);
            throw;
        }
        catch (Exception ex)
        {
            span?.SetStatus(ActivityStatusCode.Error);
            span?.SetTag("error.type", ex.GetType().Name);
            throw;
        }
    }
}
