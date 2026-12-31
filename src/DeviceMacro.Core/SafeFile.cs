using System.Text;

namespace DeviceMacro.Core;

/// <summary>Writes small files of the app so that there is always a whole one: the old or the new.</summary>
static class SafeFile
{
    public static void Write(string file, string text) => Write(file, new UTF8Encoding(false).GetBytes(text));
    public static void Write(string file, IEnumerable<string> lines) => Write(file, string.Concat(lines.Select(l => l + Environment.NewLine)));

    public static void Write(string file, byte[] content)
    {
        file = Path.GetFullPath(file);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + ".tmp";
        using (var to = File.Create(temp))
        {
            to.Write(content);
            // All the way to the disk. Without this a power cut or a blue screen soon after can leave a file of the right size with only zeros in it.
            to.Flush(true);
        }
        File.Move(temp, file, true);
    }
}
