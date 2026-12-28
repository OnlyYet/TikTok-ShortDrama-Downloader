namespace ShortDramaCN.Services;

public sealed record CacheCleanupResult(long DeletedBytes, int DeletedFiles, int SkippedFiles, IReadOnlyList<string> Errors);

/// <summary>Only owns preview clips and the application's central cache/log directories.</summary>
public sealed class MaintenanceService(SettingsStore store, string? previewRoot = null)
{
    public string PreviewRoot { get; } = Path.GetFullPath(previewRoot ?? Path.Combine(Path.GetTempPath(), "ShortDramaCN-preview"));
    public string LogsRoot => Path.GetFullPath(Path.Combine(store.Root, "logs"));
    public string CacheRoot => Path.GetFullPath(Path.Combine(store.Root, "cache"));
    private IEnumerable<string> Roots => new[] { PreviewRoot, LogsRoot, CacheRoot }.Distinct(StringComparer.OrdinalIgnoreCase);

    public long CacheBytes(IEnumerable<string>? protectedFolders = null)
    {
        var folders = Normalize(protectedFolders);
        long bytes = 0;
        foreach (var root in Roots)
        {
            if (OverlapsProtected(root, folders) || HasLinkedAncestor(root)) continue;
            Visit(root, path => { try { bytes += new FileInfo(path).Length; } catch (Exception ex) when (IsFileError(ex)) { } }, _ => { });
        }
        return bytes;
    }

    public CacheCleanupResult ClearCache(IEnumerable<string>? protectedFiles = null, IEnumerable<string>? protectedFolders = null)
    {
        var files = Normalize(protectedFiles);
        var folders = Normalize(protectedFolders);
        var errors = new List<string>();
        long bytes = 0; var deleted = 0; var skipped = 0;
        foreach (var root in Roots)
        {
            // Refuse a complete managed root if it contains, or lives inside, a user's library.
            if (OverlapsProtected(root, folders) || HasLinkedAncestor(root)) { if (Directory.Exists(root)) skipped++; continue; }
            Visit(root, path =>
            {
                if (files.Contains(path, StringComparer.OrdinalIgnoreCase)) { skipped++; return; }
                try
                {
                    long length;
                    // Refuse in-use files even if another reader granted delete sharing.
                    using (var lease = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) length = lease.Length;
                    File.Delete(path); bytes += length; deleted++;
                }
                catch (Exception ex) when (IsFileError(ex)) { skipped++; errors.Add($"{path}：{ex.Message}"); }
            }, message => { skipped++; errors.Add(message); }, removeEmptyDirectories: true);
        }
        return new(bytes, deleted, skipped, errors);
    }

    private static string[] Normalize(IEnumerable<string>? paths) => (paths ?? [])
        .Where(path => !string.IsNullOrWhiteSpace(path)).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static bool Within(string candidate, string root)
    {
        var boundary = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return candidate.Equals(boundary, StringComparison.OrdinalIgnoreCase) || candidate.StartsWith(boundary + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static bool OverlapsProtected(string root, IEnumerable<string> folders) => folders.Any(folder => Within(root, folder) || Within(folder, root));

    private static bool HasLinkedAncestor(string path)
    {
        try
        {
            for (var directory = new DirectoryInfo(path); directory is not null; directory = directory.Parent)
                if (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0) return true;
            return false;
        }
        catch (Exception ex) when (IsFileError(ex)) { return true; }
    }

    private static bool IsFileError(Exception ex) => ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    private static void Visit(string root, Action<string> file, Action<string> skipped, bool removeEmptyDirectories = false)
    {
        if (!Directory.Exists(root)) return;
        try
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(root))
            {
                try
                {
                    var attributes = File.GetAttributes(path);
                    if ((attributes & FileAttributes.ReparsePoint) != 0) { skipped($"跳过链接：{path}"); continue; }
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        Visit(path, file, skipped, removeEmptyDirectories);
                        if (removeEmptyDirectories && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
                    }
                    else file(path);
                }
                catch (Exception ex) when (IsFileError(ex)) { skipped($"{path}：{ex.Message}"); }
            }
        }
        catch (Exception ex) when (IsFileError(ex)) { skipped($"{root}：{ex.Message}"); }
    }
}
