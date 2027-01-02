using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace DeviceMacro.Core;

/// <summary>Writes text to Word and Excel files without Word or Excel. Both are packages of XML files. What else is in a file that is added to stays as it was.</summary>
public static partial class OfficeFiles
{
    const string Rels = "http://schemas.openxmlformats.org/package/2006/relationships", Types = "http://schemas.openxmlformats.org/package/2006/content-types",
        Office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships", Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main", Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    /// <summary>The limits of Excel.</summary>
    const int MostInCell = 32_767, MostRows = 1_048_576;

    public static bool IsWord(string path) => path.EndsWith(".docx", StringComparison.OrdinalIgnoreCase);
    public static bool IsExcel(string path) => path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase);

    /// <summary>The contents of the file with the text in it: each line is a paragraph of its own in Word, and a row in the first column of the first sheet in Excel.</summary>
    /// <param name="old">The file that is added to, or null for a new one.</param>
    public static byte[] With(string path, byte[]? old, string text)
    {
        List<string> lines = [.. Clean(text).ReplaceLineEndings("\n").Split('\n')];
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        bool word = IsWord(path);
        using var file = new MemoryStream();
        file.Write(old is { Length: > 0 } ? old : word ? NewWord() : NewExcel());
        try
        {
            using var zip = new ZipArchive(file, ZipArchiveMode.Update, true);
            if (word) AddToWord(zip, lines);
            else AddToExcel(zip, lines);
        }
        catch (Exception e) when (e is InvalidDataException or XmlException)
        {
            throw new InvalidOperationException($"{path} could not be read as {(word ? "a Word" : "an Excel")} file. It may be damaged or have a password.", e);
        }
        return file.ToArray();
    }

    /// <summary>Without the signs that XML can't have.</summary>
    static string Clean(string text)
    {
        var all = new StringBuilder(text.Length);
        foreach (var r in text.EnumerateRunes())
            if (!r.IsBmp || XmlConvert.IsXmlChar((char)r.Value)) all.Append(r);
        return all.ToString();
    }

    // --- Word --------------------------------------------------------------------------

    static void AddToWord(ZipArchive zip, List<string> lines)
    {
        string part = MainPart(zip);
        var xml = Read(zip, part);
        // Files that were saved as Strict Open XML have another namespace.
        var w = xml.Root!.Name.Namespace;
        var body = xml.Root.Element(w + "body") ?? throw new InvalidDataException("There is no body.");
        XElement Run(string line) => new(w + "r", new XElement(w + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), line));
        var content = body.Elements().Where(e => e.Name != w + "sectPr").ToList();
        int from = 0;
        // An empty document has one empty paragraph, where the cursor would be.
        if (lines.Count > 0 && content is [var only] && only.Name == w + "p" && only.Elements().All(e => e.Name == w + "pPr"))
        {
            only.Add(Run(lines[0]));
            from = 1;
        }
        var end = body.Elements(w + "sectPr").LastOrDefault();
        foreach (string line in lines.Skip(from))
        {
            var p = new XElement(w + "p", Run(line));
            if (end != null) end.AddBeforeSelf(p);
            else body.Add(p);
        }
        Write(zip, part, xml);
    }

    static byte[] NewWord() => Package("word/document.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml",
        $"""<w:document xmlns:w="{Word}"><w:body><w:p/><w:sectPr><w:pgSz w:w="11906" w:h="16838"/><w:pgMar w:top="1440" w:right="1440" w:bottom="1440" w:left="1440" w:header="708" w:footer="708" w:gutter="0"/></w:sectPr></w:body></w:document>""",
        "word/styles.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml", "styles",
        $"""<w:styles xmlns:w="{Word}"><w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii="Calibri" w:hAnsi="Calibri" w:eastAsia="Calibri" w:cs="Calibri"/><w:sz w:val="22"/><w:szCs w:val="22"/></w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:spacing w:after="160" w:line="259" w:lineRule="auto"/></w:pPr></w:pPrDefault></w:docDefaults><w:style w:type="paragraph" w:default="1" w:styleId="Normal"><w:name w:val="Normal"/></w:style></w:styles>""");

    // --- Excel -------------------------------------------------------------------------

    static void AddToExcel(ZipArchive zip, List<string> lines)
    {
        string book = MainPart(zip), part = FirstSheet(zip, book);
        var xml = Read(zip, part);
        var x = xml.Root!.Name.Namespace;
        var data = xml.Root.Element(x + "sheetData") ?? throw new InvalidDataException("There are no cells.");
        // A row without a number comes after the one before it.
        Dictionary<int, XElement> rows = [];
        int at = 0, last = 0;
        foreach (var row in data.Elements(x + "row"))
        {
            at = (int?)row.Attribute("r") ?? at + 1;
            rows[at] = row;
            // Rows that only have a color or a border are still empty.
            if (row.Elements(x + "c").Any(c => c.HasElements)) last = at;
        }
        foreach (string line in lines.SelectMany(Cells))
        {
            if (++last > MostRows) throw new InvalidOperationException("The first sheet of the Excel file is full.");
            string name = "A" + last.ToString(CultureInfo.InvariantCulture);
            if (!rows.TryGetValue(last, out var row))
            {
                row = rows[last] = new(x + "row", new XAttribute("r", last));
                // The rows must be in order, and empty ones can come after this.
                if (rows.Where(r => r.Key > last).OrderBy(r => r.Key).Select(r => r.Value).FirstOrDefault() is { } next) next.AddBeforeSelf(row);
                else data.Add(row);
            }
            var cell = row.Elements(x + "c").FirstOrDefault(c => (string?)c.Attribute("r") == name);
            if (cell == null) row.AddFirst(cell = new(x + "c", new XAttribute("r", name)));
            // Kept as text, so that what begins with = does not become a formula.
            cell.SetAttributeValue("t", "inlineStr");
            cell.ReplaceNodes(new XElement(x + "is", new XElement(x + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), line)));
        }
        // It tells which cells are in use, and is not needed.
        xml.Root.Element(x + "dimension")?.Remove();
        Write(zip, part, xml);
    }

    /// <summary>A line that is too long for one cell goes on in the next ones.</summary>
    static IEnumerable<string> Cells(string line)
    {
        while (line.Length > MostInCell)
        {
            int cut = line.LastIndexOf(' ', MostInCell - 1) is > 0 and var space ? space : char.IsHighSurrogate(line[MostInCell - 1]) ? MostInCell - 1 : MostInCell;
            yield return line[..cut];
            line = line[cut..].TrimStart(' ');
        }
        yield return line;
    }

    static string FirstSheet(ZipArchive zip, string book)
    {
        var sheets = Read(zip, book).Root!.Elements().FirstOrDefault(e => e.Name.LocalName == "sheets")?.Elements() ?? [];
        var parts = Related(zip, book);
        foreach (var s in sheets)
            // A sheet can also be only a chart.
            if (s.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.NamespaceName.Length > 0)?.Value is { } id && parts.FirstOrDefault(p => p.Id == id) is { Type: { } type, Part: var part } && type.EndsWith("/worksheet")) return part;
        throw new InvalidDataException("There are no sheets.");
    }

    static byte[] NewExcel() => Package("xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml",
        $"""<workbook xmlns="{Sheet}" xmlns:r="{Office}"><sheets><sheet name="Sheet1" sheetId="1" r:id="rId1"/></sheets></workbook>""",
        "xl/worksheets/sheet1.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml", "worksheet",
        $"""<worksheet xmlns="{Sheet}"><cols><col min="1" max="1" width="100" customWidth="1"/></cols><sheetData/></worksheet>""");

    // --- packages ----------------------------------------------------------------------

    /// <summary>A new package with a main part and one other that it uses.</summary>
    static byte[] Package(string main, string mainType, string mainXml, string other, string otherType, string relation, string otherXml)
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
        {
            void Add(string name, string xml) => Write(zip, name, XDocument.Parse(xml));
            string folder = main[..(main.LastIndexOf('/') + 1)];
            Add("[Content_Types].xml", $"""<Types xmlns="{Types}"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/{main}" ContentType="{mainType}"/><Override PartName="/{other}" ContentType="{otherType}"/></Types>""");
            Add("_rels/.rels", $"""<Relationships xmlns="{Rels}"><Relationship Id="rId1" Type="{Office}/officeDocument" Target="{main}"/></Relationships>""");
            Add(main, mainXml);
            Add(RelsOf(main), $"""<Relationships xmlns="{Rels}"><Relationship Id="rId1" Type="{Office}/{relation}" Target="{other[folder.Length..]}"/></Relationships>""");
            Add(other, otherXml);
        }
        return file.ToArray();
    }

    static string MainPart(ZipArchive zip) => Related(zip, "").FirstOrDefault(r => r.Type?.EndsWith("/officeDocument") == true).Part ?? throw new InvalidDataException("There is no main part.");

    static string RelsOf(string part) => part.LastIndexOf('/') + 1 is var at ? $"{part[..at]}_rels/{part[at..]}.rels" : "";

    /// <summary>The parts that a part uses, by their full names in the package.</summary>
    static List<(string? Id, string? Type, string Part)> Related(ZipArchive zip, string part) =>
        [.. Read(zip, RelsOf(part)).Root!.Elements().Where(r => (string?)r.Attribute("TargetMode") != "External")
            .Select(r => ((string?)r.Attribute("Id"), (string?)r.Attribute("Type"), new Uri(new Uri("http://package/" + part), (string?)r.Attribute("Target") ?? "").AbsolutePath.TrimStart('/')))];

    static ZipArchiveEntry Entry(ZipArchive zip, string name) =>
        zip.Entries.FirstOrDefault(e => e.FullName.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException($"There is no {name}.");

    static XDocument Read(ZipArchive zip, string name)
    {
        using var from = Entry(zip, name).Open();
        return XDocument.Load(from, LoadOptions.PreserveWhitespace);
    }

    static void Write(ZipArchive zip, string name, XDocument xml)
    {
        if (zip.Mode == ZipArchiveMode.Update)
        {
            var old = Entry(zip, name);
            name = old.FullName;
            old.Delete();
        }
        xml.Declaration = new("1.0", "UTF-8", "yes");
        using var to = zip.CreateEntry(name).Open();
        using var writer = XmlWriter.Create(to, new() { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize });
        xml.Save(writer);
    }
}
