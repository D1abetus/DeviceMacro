using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace DeviceMacro.Core;

/// <summary>What a step reads from or writes to an Excel file.</summary>
public enum ExcelPart { Cell, Row, LastRow, NewRow }

/// <summary>Reads and changes single cells of Excel files without Excel. The other cells, colors and formulas stay as they were.</summary>
public static partial class OfficeFiles
{
    const int MostColumns = 16_384;

    /// <summary>The column and row of a place such as B2, from 1.</summary>
    public static (int Column, int Row) CellAt(string? place)
    {
        string p = (place ?? "").Trim().Replace("$", "").ToUpperInvariant();
        int letters = p.TakeWhile(char.IsAsciiLetterUpper).Count(), column = p[..letters].Aggregate(0, (n, c) => Math.Min(MostColumns + 1, n * 26 + c - 'A' + 1));
        return letters is > 0 and < 4 && column <= MostColumns && int.TryParse(p[letters..], NumberStyles.None, CultureInfo.InvariantCulture, out int row) && row is > 0 and <= MostRows ? (column, row)
            : throw new InvalidOperationException(p.Length == 0 ? "No cell is given. It is written like B2." : $"\"{place!.Trim()}\" is not a cell. It is written like B2.");
    }

    static int RowAt(string? row) => int.TryParse((row ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is > 0 and <= MostRows ? n
        : throw new InvalidOperationException(string.IsNullOrWhiteSpace(row) ? "No row is given. It is a number, such as 2." : $"\"{row.Trim()}\" is not the number of a row.");

    /// <summary>The names of the sheets, in their order.</summary>
    public static List<string> Sheets(string path) => With(path, (zip, _) => SheetList(zip).Select(s => s.Name).ToList());

    /// <summary>The cells of every row of a sheet as texts, down to the last row that has something.</summary>
    /// <param name="sheet">Empty for the first one.</param>
    public static List<List<string>> Rows(string path, string? sheet) => With(path, (zip, _) =>
    {
        var (_, xml, _) = SheetOf(zip, sheet);
        var x = xml.Root!.Name.Namespace;
        var (shared, dates, old) = Texts(zip);
        List<List<string>> all = [];
        int row = 0, last = 0;
        foreach (var r in xml.Root.Element(x + "sheetData")?.Elements(x + "row") ?? [])
        {
            row = (int?)r.Attribute("r") ?? row + 1;
            var cells = new List<string>();
            int column = 0;
            foreach (var c in r.Elements(x + "c"))
            {
                column = (string?)c.Attribute("r") is { } place ? CellAt(place).Column : column + 1;
                string text = TextOf(c, shared, dates, old);
                if (text.Length == 0) continue;
                while (cells.Count < column) cells.Add("");
                cells[column - 1] = text;
            }
            if (cells.Count == 0) continue;
            while (all.Count < row) all.Add([]);
            all[row - 1] = cells;
            last = row;
        }
        return all[..last];
    });

    /// <summary>The cells of a row as one line. Lines and tabs inside a cell would mix it up.</summary>
    public static string Line(IEnumerable<string> cells) => string.Join('\t', cells.Select(c => c.ReplaceLineEndings(" ").Replace('\t', ' ')));

    /// <summary>What a step reads: a cell, the cells of a row, or the number of the last row.</summary>
    public static List<string> Read(string path, MacroStep s)
    {
        var (column, row) = s.Cells switch { ExcelPart.Row => (0, RowAt(s.Arguments)), ExcelPart.LastRow => (0, 0), _ => CellAt(s.Arguments) };
        var rows = Rows(path, s.Title);
        if (s.Cells == ExcelPart.LastRow) return [rows.Count.ToString(CultureInfo.InvariantCulture)];
        var cells = row <= rows.Count ? rows[row - 1] : [];
        return s.Cells == ExcelPart.Row ? cells : [column <= cells.Count ? cells[column - 1] : ""];
    }

    /// <summary>The contents of the file after a step has written to it.</summary>
    /// <param name="old">Null for a new file.</param>
    public static byte[] Write(string path, byte[]? old, MacroStep s)
    {
        // Each line goes to a cell of its own, and a tab too, so that a row that was read can be written as it is.
        string[] values = s.Cells is ExcelPart.Row or ExcelPart.NewRow ? Clean(s.Text ?? "").ReplaceLineEndings("\n").TrimEnd('\n').Split('\n', '\t') : [Clean(s.Text ?? "").ReplaceLineEndings("\n")];
        var (column, row) = s.Cells switch { ExcelPart.Row => (1, RowAt(s.Arguments)), ExcelPart.NewRow => (1, 0), _ => CellAt(s.Arguments) };
        if (column - 1 + values.Length > MostColumns) throw new InvalidOperationException("There are more cells than fit on a row of Excel.");
        if (values.Any(v => v.Length > MostInCell)) throw new InvalidOperationException($"The text is too long for a cell. Excel takes {MostInCell:N0} letters.");
        return With(path, old is { Length: > 0 } ? old : NewExcel(), (zip, _) =>
        {
            var (part, xml, _) = SheetOf(zip, s.Title);
            var x = xml.Root!.Name.Namespace;
            var data = xml.Root.Element(x + "sheetData") ?? throw new InvalidDataException("There are no cells.");
            SortedDictionary<int, XElement> rows = [];
            int at = 0, last = 0;
            foreach (var r in data.Elements(x + "row"))
            {
                rows[at = (int?)r.Attribute("r") ?? at + 1] = r;
                if (r.Elements(x + "c").Any(c => c.HasElements)) last = at;
            }
            if (s.Cells == ExcelPart.NewRow && (row = last + 1) > MostRows) throw new InvalidOperationException("The sheet is full.");
            if (!rows.TryGetValue(row, out var into))
            {
                into = new(x + "row", new XAttribute("r", row));
                if (rows.FirstOrDefault(r => r.Key > row).Value is { } next) next.AddBeforeSelf(into);
                else data.Add(into);
            }
            bool formula = false;
            for (int i = 0; i < values.Length; i++) formula |= Put(into, x, column + i, row, values[i]);
            xml.Root.Element(x + "dimension")?.Remove();
            Write(zip, part, xml);
            Recalculate(zip, formula);
            return 0;
        }, true).Item2;
    }

    /// <summary>Writes one cell and keeps its looks. True when it had a formula.</summary>
    static bool Put(XElement row, XNamespace x, int column, int number, string value)
    {
        string name = Screenshots.Letters(column) + number.ToString(CultureInfo.InvariantCulture);
        XElement? cell = null, after = null;
        int at = 0;
        foreach (var c in row.Elements(x + "c"))
        {
            at = (string?)c.Attribute("r") is { } place ? CellAt(place).Column : at + 1;
            if (at == column) cell = c;
            if (at <= column) continue;
            after = c;
            break;
        }
        if (cell == null)
        {
            cell = new(x + "c", new XAttribute("r", name));
            if (after != null) after.AddBeforeSelf(cell);
            else row.Add(cell);
        }
        var formula = cell.Element(x + "f");
        if (formula?.Attribute("ref") != null) throw new InvalidOperationException($"The formula in the cell {name} is used by other cells too. Change it in Excel.");
        cell.Attribute("t")?.Remove();
        if (value.Length == 0) cell.RemoveNodes();
        else if (IsNumber(value)) cell.ReplaceNodes(new XElement(x + "v", value));
        else
        {
            // Kept as text, so that what begins with = does not become a formula.
            cell.SetAttributeValue("t", "inlineStr");
            cell.ReplaceNodes(new XElement(x + "is", new XElement(x + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), value)));
        }
        return formula != null;
    }

    /// <summary>A number as Excel keeps it. A phone number or a code with zeros in front stays as it was written.</summary>
    static bool IsNumber(string v)
    {
        string n = v.StartsWith('-') ? v[1..] : v, whole = n.Split('.')[0];
        return n.Count(char.IsAsciiDigit) is > 0 and <= 15 && n.All(c => char.IsAsciiDigit(c) || c == '.') && n.Count(c => c == '.') <= 1 && !n.EndsWith('.') && whole.Length > 0 && (whole == "0" || whole[0] != '0');
    }

    /// <summary>The answers of formulas in the file are old now, so Excel works them out when it opens the file.</summary>
    static void Recalculate(ZipArchive zip, bool removed)
    {
        string book = MainPart(zip);
        var xml = Read(zip, book);
        var x = xml.Root!.Name.Namespace;
        var calc = xml.Root.Element(x + "calcPr");
        if (calc == null)
        {
            calc = new XElement(x + "calcPr");
            // The parts of a workbook must be in the order that Excel has for them.
            string[] before = ["fileVersion", "fileSharing", "workbookPr", "workbookProtection", "bookViews", "sheets", "functionGroups", "externalReferences", "definedNames"];
            xml.Root.Elements().Last(e => before.Contains(e.Name.LocalName)).AddAfterSelf(calc);
        }
        calc.SetAttributeValue("fullCalcOnLoad", "1");
        Write(zip, book, xml);
        if (!removed || Related(zip, book).FirstOrDefault(r => r.Type?.EndsWith("/calcChain") == true) is not { Id: { } id, Part: var chain }) return;
        // It lists the cells with formulas. Excel makes a new one.
        var links = Read(zip, RelsOf(book));
        links.Root!.Elements().First(r => (string?)r.Attribute("Id") == id).Remove();
        Write(zip, RelsOf(book), links);
        var types = Read(zip, "[Content_Types].xml");
        types.Root!.Elements().Where(t => string.Equals((string?)t.Attribute("PartName"), "/" + chain, StringComparison.OrdinalIgnoreCase)).Remove();
        Write(zip, "[Content_Types].xml", types);
        Entry(zip, chain).Delete();
    }

    // --- reading -----------------------------------------------------------------------

    static T With<T>(string path, Func<ZipArchive, int, T> work)
    {
        if (!File.Exists(path)) throw new InvalidOperationException($"The file {path} was not found.");
        if (!IsExcel(path)) throw new InvalidOperationException($"{path} is not an Excel file that can be read here. Its name must end in .xlsx.");
        // Excel keeps a file that it has open, but lets others read it.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var all = new byte[file.Length];
        file.ReadExactly(all);
        return With(path, all, work, false).Item1;
    }

    static (T, byte[]) With<T>(string path, byte[] content, Func<ZipArchive, int, T> work, bool change)
    {
        using var file = new MemoryStream();
        file.Write(content);
        file.Position = 0;
        try
        {
            T answer;
            using (var zip = new ZipArchive(file, change ? ZipArchiveMode.Update : ZipArchiveMode.Read, true)) answer = work(zip, 0);
            return (answer, change ? file.ToArray() : content);
        }
        catch (Exception e) when (e is InvalidDataException or XmlException) { throw new InvalidOperationException($"{path} could not be read as an Excel file. It may be damaged or have a password.", e); }
    }

    static List<(string Name, string Part)> SheetList(ZipArchive zip)
    {
        string book = MainPart(zip);
        var parts = Related(zip, book);
        return [.. (Read(zip, book).Root!.Elements().FirstOrDefault(e => e.Name.LocalName == "sheets")?.Elements() ?? [])
            .Select(s => ((string?)s.Attribute("name") ?? "", Id: s.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.NamespaceName.Length > 0)?.Value))
            .Select(s => (s.Item1, parts.FirstOrDefault(p => p.Id == s.Id && p.Type?.EndsWith("/worksheet") == true).Part)).Where(s => s.Part != null)];
    }

    static (string Part, XDocument Xml, string Name) SheetOf(ZipArchive zip, string? wanted)
    {
        var all = SheetList(zip);
        if (all.Count == 0) throw new InvalidDataException("There are no sheets.");
        string name = (wanted ?? "").Trim();
        var (found, part) = name.Length == 0 ? all[0] : all.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (part == null) throw new InvalidOperationException($"The Excel file has no sheet called \"{name}\". It has {string.Join(", ", all.Take(10).Select(s => $"\"{s.Name}\""))}.");
        return (part, Read(zip, part), found);
    }

    /// <summary>The texts that cells share, which of the looks of cells are dates, and whether the days are counted from 1904, as in old files of a Mac.</summary>
    static (List<string> Shared, HashSet<int> Dates, bool Old) Texts(ZipArchive zip)
    {
        string book = MainPart(zip);
        var parts = Related(zip, book);
        List<string> shared = [];
        if (parts.FirstOrDefault(p => p.Type?.EndsWith("/sharedStrings") == true).Part is { } texts)
            shared = [.. Read(zip, texts).Root!.Elements().Where(e => e.Name.LocalName == "si").Select(Written)];
        HashSet<int> dates = [];
        if (parts.FirstOrDefault(p => p.Type?.EndsWith("/styles") == true).Part is { } styles)
        {
            var root = Read(zip, styles).Root!;
            var own = root.Descendants().Where(e => e.Name.LocalName == "numFmt" && e.Parent!.Name.LocalName == "numFmts" && e.Attribute("numFmtId") != null)
                .GroupBy(e => (int)e.Attribute("numFmtId")!).ToDictionary(g => g.Key, g => (string?)g.First().Attribute("formatCode") ?? "");
            int i = 0;
            foreach (var look in root.Elements().FirstOrDefault(e => e.Name.LocalName == "cellXfs")?.Elements() ?? [])
            {
                int format = (int?)look.Attribute("numFmtId") ?? 0;
                if (own.TryGetValue(format, out string? code) ? IsDate(code) : format is >= 14 and <= 22 or >= 45 and <= 47) dates.Add(i);
                i++;
            }
        }
        string? from1904 = Read(zip, book).Root!.Elements().FirstOrDefault(e => e.Name.LocalName == "workbookPr")?.Attribute("date1904")?.Value;
        return (shared, dates, from1904 is "1" or "true");
    }

    static bool IsDate(string code)
    {
        bool quoted = false, inside = false;
        for (int i = 0; i < code.Length; i++)
        {
            char c = char.ToLowerInvariant(code[i]);
            if (c == '\\') i++;
            else if (c == '"') quoted = !quoted;
            else if (quoted) continue;
            else if (c == '[') inside = true;
            else if (c == ']') inside = false;
            else if (!inside && c is 'y' or 'm' or 'd' or 'h' or 's') return true;
        }
        return false;
    }

    /// <summary>The text of a cell in its parts, without the reading help of Asian languages.</summary>
    static string Written(XElement e) => string.Concat(e.Elements().Where(t => t.Name.LocalName is "t" or "r").Select(t => t.Name.LocalName == "t" ? t.Value : Written(t)));

    static string TextOf(XElement cell, List<string> shared, HashSet<int> dates, bool old)
    {
        string? value = cell.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value;
        switch ((string?)cell.Attribute("t"))
        {
            case "s": return int.TryParse(value, out int i) && i >= 0 && i < shared.Count ? shared[i] : "";
            case "inlineStr": return cell.Elements().FirstOrDefault(e => e.Name.LocalName == "is") is { } text ? Written(text) : "";
            case "b": return value == "1" ? "TRUE" : "FALSE";
            case "str" or "e" or "d": return value ?? "";
        }
        if (value == null || !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return value ?? "";
        if (!dates.Contains((int?)cell.Attribute("s") ?? 0) || number is < 0 or > 2_950_000) return number is > -1e15 and < 1e15 ? ((decimal)number).ToString("0.###############", CultureInfo.InvariantCulture) : number.ToString(CultureInfo.InvariantCulture);
        if (number < 1) return DateTime.MinValue.AddSeconds(Math.Round(number * 86_400)).ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        // Excel thinks that 1900 was a leap year, so the days before March of it are one off.
        var day = old ? new DateTime(1904, 1, 1) : new DateTime(1899, 12, number < 60 ? 31 : 30);
        var time = day.AddDays(Math.Floor(number)).AddSeconds(Math.Round(number % 1 * 86_400));
        return time.ToString(time.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    }
}
