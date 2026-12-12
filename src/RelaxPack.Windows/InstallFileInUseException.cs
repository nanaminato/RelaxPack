namespace RelaxPack.Windows;

public sealed class InstallFileInUseException(string relativePath, IOException innerException, string[]? lockingProcesses = null)
    : IOException(FormatMessage(relativePath, innerException, lockingProcesses), innerException)
{
    public string RelativePath { get; } = relativePath;
    public string[] LockingProcesses { get; } = lockingProcesses ?? [];

    private static string FormatMessage(string relativePath, IOException innerException, string[]? lockingProcesses) =>
        lockingProcesses is { Length: > 0 }
            ? $"Cannot replace {relativePath}. Close the application and retry. Locked by: {string.Join(", ", lockingProcesses)}. {innerException.Message}"
            : $"Cannot replace {relativePath}. Close the application and retry. {innerException.Message}";
}
