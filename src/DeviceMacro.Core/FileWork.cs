using System.IO.Compression;
using System.Text;

namespace DeviceMacro.Core;

/// <summary>Reading files and folders, and zip files, for macros. The paths are full ones already.</summary>
static class FileWork
{
    static string Given(string path, string what) => path.Length > 0 ? path : throw new InvalidOperationException($"No {what} is chosen.");

    public static string Read(string path)
    {
        if (!File.Exists(Given(path, "file"))) throw new InvalidOperationException($"The file {path} was not found.");
        if (OfficeFiles.IsExcel(path)) return string.Join("\n", OfficeFiles.Rows(path, null).Select(OfficeFiles.Line));
        if (new FileInfo(path).Length > 4L * MacroVariables.MostLetters) throw new InvalidOperationException($"The file {path} is too big for a variable.");
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file, new UTF8Encoding(false), true);
        string text = reader.ReadToEnd();
        return text.Contains('\0') ? throw new InvalidOperationException($"{path} is not a text file.") : text;
    }

    /// <summary>What is in a folder, a name on each line.</summary>
    /// <param name="filter">Such as *.png. Many have ; between them.</param>
    public static string List(string folder, string? filter, bool whole, bool inside)
    {
        if (!Directory.Exists(Given(folder, "folder"))) throw new InvalidOperationException($"The folder {folder} was not found.");
        var how = new EnumerationOptions { RecurseSubdirectories = inside, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive };
        string[] kinds = (filter ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var all = (kinds.Length == 0 ? ["*"] : kinds).SelectMany(k => Directory.EnumerateFiles(folder, k, how)).Distinct(StringComparer.OrdinalIgnoreCase);
        return string.Join("\n", all.Select(f => whole ? Path.GetFullPath(f) : Path.GetRelativePath(folder, f)).Order(StringComparer.CurrentCultureIgnoreCase));
    }

    public static void Make(string folder) => Directory.CreateDirectory(Given(folder, "folder"));

    /// <summary>Puts a file, or all that is in a folder, in a zip file. One of the same name is replaced only when the new one is whole.</summary>
    public static void Zip(string from, string to, CancellationToken stop)
    {
        from = Given(from, "file or folder");
        if (!File.Exists(from) && !Directory.Exists(from)) throw new InvalidOperationException($"{from} was not found.");
        if (to.Length == 0) to = Path.TrimEndingDirectorySeparator(from) + ".zip";
        else if (Directory.Exists(to)) to = Path.Combine(to, Path.GetFileName(Path.TrimEndingDirectorySeparator(from)) + ".zip");
        else if (!to.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) to += ".zip";
        to = Path.GetFullPath(to);
        if (Path.GetDirectoryName(to) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
        string half = $"{to}.{Guid.NewGuid():N}.part";
        try
        {
            using (var zip = ZipFile.Open(half, ZipArchiveMode.Create))
            {
                if (File.Exists(from)) zip.CreateEntryFromFile(from, Path.GetFileName(from));
                else
                    foreach (string f in Directory.EnumerateFileSystemEntries(from, "*", SearchOption.AllDirectories))
                    {
                        stop.ThrowIfCancellationRequested();
                        // The zip file can be made in the same folder.
                        if (f.Equals(half, StringComparison.OrdinalIgnoreCase) || f.Equals(to, StringComparison.OrdinalIgnoreCase)) continue;
                        string name = Path.GetRelativePath(from, f).Replace('\\', '/');
                        if (!Directory.Exists(f)) zip.CreateEntryFromFile(f, name);
                        else if (!Directory.EnumerateFileSystemEntries(f).Any()) zip.CreateEntry(name + "/");
                    }
            }
            File.Move(half, to, true);
        }
        finally { File.Delete(half); }
    }

    /// <summary>Takes everything out of a zip file. .NET does not let it write outside the folder.</summary>
    /// <param name="to">Empty for a folder beside the zip file, with its name.</param>
    public static void Unzip(string zip, string to, bool replace)
    {
        if (!File.Exists(Given(zip, "zip file"))) throw new InvalidOperationException($"The file {zip} was not found.");
        if (to.Length == 0) to = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(zip)) ?? "", Path.GetFileNameWithoutExtension(zip));
        try { ZipFile.ExtractToDirectory(zip, to, replace); }
        catch (InvalidDataException e) { throw new InvalidOperationException($"{zip} could not be read as a zip file. It may be damaged or have a password.", e); }
        catch (IOException e) when (!replace && e.Message.Contains("exist")) { throw new InvalidOperationException($"A file of the zip file is already in {to}. Choose to replace the files, or another folder.", e); }
    }
}
