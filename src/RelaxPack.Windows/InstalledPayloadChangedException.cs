namespace RelaxPack.Windows;

public sealed class InstalledPayloadChangedException(string path) : IOException($"File has changed: {path}")
{
    public string FilePath { get; } = path;
}
