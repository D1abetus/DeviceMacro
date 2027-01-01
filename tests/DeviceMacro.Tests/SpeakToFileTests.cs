using System.IO.Compression;
using System.Xml.Linq;
using DeviceMacro.App;
using DeviceMacro.Core;

namespace DeviceMacro.Tests;

public partial class UiTests
{
    static MacroStep ToFile(string file, Action<MacroStep>? change = null)
    {
        var s = StepCatalog.Groups.SelectMany(g => g.Choices).Single(c => c.Name == "Speak to file").Make();
        (s.Ms, s.To) = (1000, file);
        change?.Invoke(s);
        return s;
    }

    static XDocument Part(string file, string name)
    {
        using var zip = ZipFile.OpenRead(file);
        using var part = zip.GetEntry(name)!.Open();
        return XDocument.Load(part);
    }

    static void Change(string file, string name, Func<string, string> change)
    {
        using var zip = ZipFile.Open(file, ZipArchiveMode.Update);
        string text;
        using (var from = new StreamReader(zip.GetEntry(name)!.Open())) text = from.ReadToEnd();
        string now = change(text);
        Assert.NotEqual(text, now);
        zip.GetEntry(name)!.Delete();
        using var to = new StreamWriter(zip.CreateEntry(name).Open());
        to.Write(now);
    }

    static string[] Paragraphs(string file) => [.. Part(file, "word/document.xml").Descendants().Where(e => e.Name.LocalName == "p").Select(p => p.Value)];
    static string[] Rows(string file) => [.. Part(file, "xl/worksheets/sheet1.xml").Descendants().Where(e => e.Name.LocalName == "c").Select(c => $"{c.Attribute("r")!.Value}={c.Value}")];

    [Fact]
    public async Task What_is_said_goes_to_the_end_of_a_text_a_Word_or_an_Excel_file()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            using var room = new Room();
            room.Player.Variables.Set("name", "notes");
            async Task Say(string file, string text, Action<MacroStep>? change = null)
            {
                room.Audio.Clear();
                room.Say(text);
                room.Audio.Play(Silence(1));
                Assert.Equal("text:next", await room.Play(ToFile(Path.Combine(folder, file), change), Typed("next")));
                Assert.Empty(room.Problems);
            }
            foreach (string kind in new[] { "txt", "docx", "xlsx" })
            {
                await Say($"new/{{name}}.{kind}", "=First & <one>.");
                await Say($"new/{{name}}.{kind}", "Second one.", s => s.Variable = "said");
            }
            string Made(string kind) => Path.Combine(folder, "new", "notes." + kind);
            Assert.Equal(["=First & <one>.", "Second one."], File.ReadAllLines(Made("txt")));
            Assert.Equal(["=First & <one>.", "Second one."], Paragraphs(Made("docx")));
            Assert.Equal(["A1==First & <one>.", "A2=Second one."], Rows(Made("xlsx")));
            Assert.Equal("Second one.", room.Player.Variables.Get("said"));
            await Say("new/notes.docx", "Alone.", s => s.Append = null);
            await Say("new/notes.xlsx", "Alone.", s => s.Append = null);
            Assert.Equal(["Alone."], Paragraphs(Made("docx")));
            Assert.Equal(["A1=Alone."], Rows(Made("xlsx")));
            Assert.Equal(3, Directory.GetFiles(Path.Combine(folder, "new")).Length);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task A_file_that_cannot_be_written_to_is_told_before_listening()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            using var room = new Room();
            string broken = Path.Combine(folder, "broken.docx"), open = Path.Combine(folder, "open.xlsx");
            File.WriteAllText(broken, "not a Word file");
            async Task Fails(MacroStep s, string why)
            {
                Assert.Equal("", await room.Play(s, Typed("next")));
                Assert.Contains(why, Assert.Single(room.Problems));
                Assert.Empty(room.Audio.Opened);
            }
            await Fails(ToFile(""), "Choose the file");
            await Fails(ToFile(Path.Combine(folder, "none.docx"), s => s.CreateMissing = null), "does not exist");
            await Fails(ToFile(broken), "could not be read as a Word file");
            Assert.Equal("not a Word file", File.ReadAllText(broken));
            File.WriteAllBytes(open, OfficeFiles.With(open, null, "there"));
            using (new FileStream(open, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) await Fails(ToFile(open), "If it is open in another program");
            Assert.Equal(["A1=there"], Rows(open));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void What_else_is_in_an_Office_file_stays()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            void Add(string file, string text) => File.WriteAllBytes(file, OfficeFiles.With(file, File.ReadAllBytes(file), text));
            string excel = Path.Combine(folder, "a.xlsx"), word = Path.Combine(folder, "a.docx");
            File.WriteAllBytes(excel, OfficeFiles.With(excel, null, "x"));
            // Other columns count as used, rows with only a style do not, and a style stays.
            Change(excel, "xl/worksheets/sheet1.xml", t => t.Replace("<sheetData>", "<dimension ref=\"A1\"/><sheetData>").Replace("</row>", "</row><row r=\"4\"><c r=\"B4\"><v>7</v></c></row><row r=\"5\" ht=\"30\"><c r=\"A5\" s=\"0\"/><c r=\"B5\" s=\"0\"/></row><row r=\"9\"><c r=\"A9\" s=\"0\"/></row>"));
            Add(excel, "one\r\ntwo\n");
            Assert.Equal(["A1=x", "B4=7", "A5=one", "B5=", "A6=two", "A9="], Rows(excel));
            var rows = Part(excel, "xl/worksheets/sheet1.xml").Descendants().Where(e => e.Name.LocalName == "row").ToList();
            Assert.Equal(["1", "4", "5", "6", "9"], rows.Select(r => r.Attribute("r")!.Value));
            Assert.Equal(("30", "0"), (rows[2].Attribute("ht")!.Value, rows[2].Elements().First().Attribute("s")!.Value));
            // A text that is too long for a cell, and a sign that XML can't have.
            Add(excel, string.Join(' ', Enumerable.Repeat("\u0001word", 8000)));
            var cells = Part(excel, "xl/worksheets/sheet1.xml").Descendants().Where(e => e.Name.LocalName == "t").Select(t => t.Value).ToList();
            Assert.Equal(8000, cells[^2].Split(' ').Concat(cells[^1].Split(' ')).Count(w => w == "word"));
            Assert.All(cells, c => Assert.True(c.Length <= 32_767));

            File.WriteAllBytes(word, OfficeFiles.With(word, null, "x"));
            Change(word, "word/document.xml", t => t.Replace("<w:sectPr>", "<w:tbl><w:tr><w:tc><w:p><w:r><w:t>cell</w:t></w:r></w:p></w:tc></w:tr></w:tbl><w:p/><w:sectPr>"));
            Add(word, "one\ntwo");
            Assert.Equal(["x", "cell", "", "one", "two"], Paragraphs(word));
            Assert.Equal("sectPr", Part(word, "word/document.xml").Root!.Elements().Single().Elements().Last().Name.LocalName);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void The_line_of_Speak_to_file()
    {
        Assert.Equal("Write what you say to a file (none chosen)", MacroText.Describe(ToFile("")));
        var s = ToFile(@"C:\Notes\Ideas.docx", s => s.Variable = "said");
        Assert.Equal("Write what you say to Ideas.docx → said", MacroText.Describe(s));
        Assert.Equal("ends after 1 s of silence, without a time limit, adds to the end", MacroText.Details(s));
        MacroVariables.GiveNames(s = ToFile("a.txt"), []);
        Assert.Equal("", s.Variable);
    }
}
