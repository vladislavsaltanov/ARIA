namespace Aria.App.Services;

using System.IO.Compression;

public static class ProjectFolder
{
    public const string FolderName = ".aria";

    public const string ProjectFileName = "project.json";

    public const string ScriptsDir = "scripts";

    public static string ProjectPath(string dir) => Path.Combine(dir, FolderName, ProjectFileName);

    public static string ScriptsPath(string dir) => Path.Combine(dir, FolderName, ScriptsDir);

    public static bool HasProject(string dir) => File.Exists(ProjectPath(dir));

    public const string ZipAudioDir = "audio";

    public static IReadOnlyDictionary<string, string> BuildPackagingMap(IEnumerable<string> absoluteFiles, IEnumerable<string>? reservedNames = null)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (reservedNames is not null)
        {
            foreach (var reserved in reservedNames)
            {
                used.Add(reserved);
            }
        }
        foreach (var file in absoluteFiles)
        {
            if (map.ContainsKey(file))
            {
                continue;
            }
            var name = Path.GetFileName(file);
            var candidate = ZipAudioDir + "/" + name;
            if (!used.Add(candidate))
            {
                var stem = Path.GetFileNameWithoutExtension(name);
                var extension = Path.GetExtension(name);
                var suffix = 2;
                do
                {
                    candidate = ZipAudioDir + "/" + stem + "_" + suffix + extension;
                    suffix++;
                }
                while (!used.Add(candidate));
            }
            map[file] = candidate;
        }
        return map;
    }

    public static void BuildZip(string zipPath, string projectJson, IEnumerable<string> audioFiles)
    {
        if (File.Exists(zipPath))
        {
            File.Delete(zipPath);
        }
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        var jsonEntry = archive.CreateEntry(FolderName + "/" + ProjectFileName);
        using (var writer = new StreamWriter(jsonEntry.Open()))
        {
            writer.Write(projectJson);
        }
        foreach (var (file, packaged) in BuildPackagingMap(audioFiles))
        {
            archive.CreateEntryFromFile(file, packaged);
        }
    }

    public static string ExtractProject(string zipPath, string destDir)
    {
        Directory.CreateDirectory(destDir);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destDir)) + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            var dest = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (entry.FullName.EndsWith('/') || !dest.StartsWith(root, StringComparison.Ordinal))
            {
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, overwrite: true);
        }
        return File.ReadAllText(ProjectPath(destDir));
    }

    public static string SafeFileName(string name)
    {
        var cleaned = string.Concat(name.Trim().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        return string.IsNullOrWhiteSpace(cleaned) ? "Без названия" : cleaned;
    }
}
