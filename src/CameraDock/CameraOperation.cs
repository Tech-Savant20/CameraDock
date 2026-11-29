namespace CameraDock;

// Attach context to the original exception so COM HRESULTs and stacks survive.
internal static class CameraOperation
{
    private const string Key = "CameraDock.FailedOperation";

    internal static void RecordFailure(Exception error, string operation)
    {
        if (!error.Data.Contains(Key)) error.Data[Key] = operation;
    }

    internal static string? FailedAt(Exception error) => error.Data[Key] as string;

    internal static T Run<T>(string operation, Func<T> action)
    {
        try { return action(); }
        catch (Exception error) { RecordFailure(error, operation); throw; }
    }
}
