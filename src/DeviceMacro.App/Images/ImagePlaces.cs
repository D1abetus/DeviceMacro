using DeviceMacro.Core;

namespace DeviceMacro.App.Images;

/// <summary>Where images are saved and as what, when the person has not said it for the image itself.</summary>
public static class ImagePlaces
{
    public static string Folder(Config c) => c.ImageFolder ?? Paths.Images;
    public static string Ending(Config c) => Known(c.ImageEnding) ?? ".png";
    /// <summary>Screenshots go to the same place as the others until they are given one of their own.</summary>
    public static string ShotFolder(Config c) => c.ShotFolder ?? Folder(c);
    public static string ShotEnding(Config c) => Known(c.ShotEnding) ?? Ending(c);

    /// <summary>Settings can come from elsewhere.</summary>
    static string? Known(string? ending) => ImageFiles.Writes.Any(w => w.Ending == ending) ? ending : null;

    /// <summary>A place where no file is yet. The folder is made when it is missing.</summary>
    public static string Free(string folder, string name, string ending)
    {
        Directory.CreateDirectory(folder);
        name = Screenshots.Clean(name) is { Length: > 0 } clean ? clean : "Image";
        string file = Path.Combine(folder, name + ending);
        for (int i = 2; File.Exists(file); i++) file = Path.Combine(folder, $"{name} ({i}){ending}");
        return file;
    }

    public static string ShotName() => $"Screenshot {DateTime.Now:yyyy-MM-dd HH.mm.ss}";

    /// <summary>Saves a screenshot as the settings tell.</summary>
    public static string SaveShot(Config c, Picture picture)
    {
        string file = Free(ShotFolder(c), ShotName(), ShotEnding(c));
        ImageFiles.Save(ImageDoc.Of(ImagePart.FromScreen(picture)), file);
        return file;
    }
}
