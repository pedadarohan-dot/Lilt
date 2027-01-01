namespace GlassNest.Core;

// One owned directory per native panel, with an in-memory map for launch targets.
// Never serialize target paths or remove an arbitrary temp directory at startup.
public sealed class NativePanelAssets : IDisposable
{
    readonly Dictionary<string,Entry> keys = new(StringComparer.Ordinal);
    readonly List<string> createdFiles = new();
    bool disposed;
    public string DirectoryPath { get; }
    public NativePanelAssets(string parent)
    {
        Directory.CreateDirectory(parent);
        DirectoryPath = Path.Combine(parent, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DirectoryPath);
    }
    public string Register(Entry entry)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var key = Guid.NewGuid().ToString("N");
        keys.Add(key, entry);
        return key;
    }
    public Entry? Resolve(string? key) =>
        !disposed && key != null && keys.TryGetValue(key, out var entry) ? entry : null;
    public string CreatePath(string basename)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (basename != "panel.json" &&
            !System.Text.RegularExpressions.Regex.IsMatch(basename, @"^icon-[0-9]{3}\.bgra$"))
            throw new ArgumentException("Invalid panel asset filename.", nameof(basename));
        var path = Path.Combine(DirectoryPath, basename);
        createdFiles.Add(path);
        return path;
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        keys.Clear();
        // Only delete our own explicitly tracked files; never recursively remove
        // a directory or follow unknown paths, even if an unexpected file exists.
        foreach (var p in createdFiles)
        {
            try { File.Delete(p); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        try { Directory.Delete(DirectoryPath, false); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
