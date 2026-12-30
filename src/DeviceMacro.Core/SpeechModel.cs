using System.Formats.Tar;
using ICSharpCode.SharpZipLib.BZip2;

namespace DeviceMacro.Core;

/// <summary>Finds the speech model on this computer, or downloads it.</summary>
/// <param name="folder">Where it is kept.</param>
/// <param name="other">Where the separate VoiceMacro app keeps the same model. Only read.</param>
public sealed class SpeechModel(HttpClient web, string folder, string? other = null) : ISpeechLoader
{
    const string Name = "sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8";
    internal string Address { get; init; } = $"https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/{Name}.tar.bz2";
    internal string Sha256 { get; init; } = "45894326b0394a80b928be7f80dad937e94275acd0ebbd8de356c95f4d539f9d";
    static readonly string[] Files = ["encoder.int8.onnx", "encoder.int8.weights", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt", "bpe.vocab"];

    static bool IsIn(string folder) => Files.All(f => File.Exists(Path.Combine(folder, f)));

    /// <summary>The folder with the whole model, or null when it has to be downloaded.</summary>
    public string? Find() => IsIn(folder) ? folder : other != null && IsIn(other) ? other : null;

    public ISpeechEngine Load(Action<string, double> progress, CancellationToken stop)
    {
        if (Find() == null) Download(progress, stop).GetAwaiter().GetResult();
        progress("Loading the speech model", 0);
        return new ParakeetEngine(Find()!);
    }

    internal async Task Download(Action<string, double> progress, CancellationToken stop)
    {
        Directory.CreateDirectory(folder);
        string archive = Path.Combine(folder, "model.tar.bz2.part");
        try
        {
            await ModelFile.Get(web, Address, Sha256, archive, "recognizing speech", part => progress("Downloading the speech model, 490 MB, only this once", part), stop);
            using var file = File.OpenRead(archive);
            using var tar = new TarReader(new BZip2InputStream(file));
            while (tar.GetNextEntry() is { } entry)
            {
                string name = Path.GetFileName(entry.Name);
                if (entry.DataStream == null || !Files.Contains(name)) continue;
                string part = Path.Combine(folder, name + ".part");
                using (var to = File.Create(part))
                {
                    var buffer = new byte[1 << 20];
                    for (int n; (n = entry.DataStream.Read(buffer)) > 0; progress("Unpacking the speech model", (double)file.Position / file.Length))
                    {
                        stop.ThrowIfCancellationRequested();
                        to.Write(buffer, 0, n);
                    }
                }
                File.Move(part, Path.Combine(folder, name), true);
            }
            if (!IsIn(folder)) throw new InvalidDataException("The speech model is not complete. Try again.");
        }
        finally
        {
            foreach (string f in Directory.GetFiles(folder, "*.part")) File.Delete(f);
        }
    }
}
