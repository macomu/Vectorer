namespace Vectorer.App.Services;

public static class LicenseCatalog
{
    public static IReadOnlyDictionary<string, string[]> Load(string directory)
    {
        var packages = new SortedDictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden };
        try
        {
            foreach (var package in Directory.EnumerateDirectories(directory, "*", options))
            {
                var files = Directory.EnumerateFiles(package, "*", options)
                    .Select(path => Path.GetFileName(path))
                    .OrderBy(name => !name.StartsWith("license", StringComparison.OrdinalIgnoreCase))
                    .ThenBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (files.Length > 0) packages[Path.GetFileName(package)] = files;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The distribution directory may be missing or only partially readable.
        }
        return packages;
    }
}
