namespace DicomToVideo.Core;

public static class FileDiscovery
{
    public static IEnumerable<string> Expand(IEnumerable<string> paths, bool recursive)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths)
        {
            if (Directory.Exists(path))
            {
                var options = new EnumerationOptions { RecurseSubdirectories = recursive, IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
                foreach (string file in Directory.EnumerateFiles(path, "*", options)) if (seen.Add(Path.GetFullPath(file))) yield return file;
            }
            else if (File.Exists(path) && seen.Add(Path.GetFullPath(path))) yield return Path.GetFullPath(path);
        }
    }
}
