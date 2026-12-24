// SPDX-License-Identifier: MIT
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using Lupe.Core.Model;

namespace Lupe.Core.History;

/// <summary>Texte der exportierten Arbeitsmappe in der Sprache der Oberfläche: Spaltenköpfe und Bezeichnungen.</summary>
public sealed record HistoryXlsxTexts(string Time, string Format, string Source, string Content,
    Func<string, string> FormatLabel, Func<ScanSource, string> SourceLabel);

/// <summary>
/// Der Verlauf als Excel-Arbeitsmappe (Office Open XML, ISO/IEC 29500): ein Blatt mit fester Kopfzeile und Filter, Spalten
/// Zeit, Format, Quelle, Inhalt. Die Zeit ist eine echte Datumszelle in Ortszeit. Der Inhalt ist immer Text – aus der CSV-Datei
/// macht Excel Zahlen, dabei fallen die führende Null einer GTIN und die letzten Stellen einer SSCC weg. Eine Formel kann daraus
/// nicht werden, deshalb steht hier kein Apostroph davor.
/// </summary>
internal static class HistoryXlsx
{
    /// <summary>
    /// In jeder Sprache gleich: „History“ und seine Übersetzung nimmt Excel nicht als Blattnamen, sie sind für die
    /// Änderungsverfolgung reserviert.
    /// </summary>
    internal const string SheetName = "Lupe";
    internal const string TimeFormat = "yyyy-mm-dd hh:mm:ss";
    /// <summary>So viel passt in eine Zelle (UTF-16-Einheiten); mehr meldet Excel als beschädigte Datei.</summary>
    internal const int MaxCellLength = 32_767;

    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRelations = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string Spreadsheet = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
    private const char ReplacementCharacter = (char)0xFFFD;

    /// <summary>Zellformate in der Reihenfolge von <see cref="WriteStyles"/>.</summary>
    private enum Style { Default, Header, Time, Text }

    // Umbrüche im Inhalt unverändert lassen (der Standard machte unter Windows aus \n ein \r\n)
    private static readonly XmlWriterSettings Xml = new() { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.None };

    public static byte[] Build(IReadOnlyList<HistoryEntry> entries, HistoryXlsxTexts texts)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            Part(zip, "[Content_Types].xml", WriteContentTypes);
            Part(zip, "_rels/.rels", xml => WriteRelations(xml, ("rId1", "officeDocument", "xl/workbook.xml")));
            Part(zip, "xl/workbook.xml", xml => WriteWorkbook(xml, entries.Count));
            Part(zip, "xl/_rels/workbook.xml.rels", xml => WriteRelations(xml,
                ("rId1", "worksheet", "worksheets/sheet1.xml"), ("rId2", "styles", "styles.xml")));
            Part(zip, "xl/styles.xml", WriteStyles);
            Part(zip, "xl/worksheets/sheet1.xml", xml => WriteSheet(xml, entries, texts));
        }
        return buffer.ToArray();
    }

    private static void Part(ZipArchive zip, string name, Action<XmlWriter> write)
    {
        using var stream = zip.CreateEntry(name).Open();
        using var xml = XmlWriter.Create(stream, Xml);
        xml.WriteStartDocument(standalone: true);
        write(xml);
        xml.WriteEndDocument();
    }

    private static void WriteContentTypes(XmlWriter xml)
    {
        xml.WriteStartElement("Types", ContentTypes);
        Element(xml, "Default", ("Extension", "rels"), ("ContentType", "application/vnd.openxmlformats-package.relationships+xml"));
        Element(xml, "Default", ("Extension", "xml"), ("ContentType", "application/xml"));
        Element(xml, "Override", ("PartName", "/xl/workbook.xml"), ("ContentType", Spreadsheet + "sheet.main+xml"));
        Element(xml, "Override", ("PartName", "/xl/styles.xml"), ("ContentType", Spreadsheet + "styles+xml"));
        Element(xml, "Override", ("PartName", "/xl/worksheets/sheet1.xml"), ("ContentType", Spreadsheet + "worksheet+xml"));
        xml.WriteEndElement();
    }

    private static void WriteRelations(XmlWriter xml, params ReadOnlySpan<(string Id, string Type, string Target)> relations)
    {
        xml.WriteStartElement("Relationships", PackageRelations);
        foreach (var (id, type, target) in relations)
            Element(xml, "Relationship", ("Id", id), ("Type", $"{Relations}/{type}"), ("Target", target));
        xml.WriteEndElement();
    }

    private static void WriteWorkbook(XmlWriter xml, int count)
    {
        xml.WriteStartElement("workbook", Main);
        xml.WriteAttributeString("xmlns", "r", null, Relations);
        xml.WriteStartElement("bookViews");
        Element(xml, "workbookView");
        xml.WriteEndElement();
        xml.WriteStartElement("sheets");
        xml.WriteStartElement("sheet");
        xml.WriteAttributeString("name", SheetName);
        xml.WriteAttributeString("sheetId", "1");
        xml.WriteAttributeString("id", Relations, "rId1");
        xml.WriteEndElement();
        xml.WriteEndElement();
        // Zum Filter gehört in Excel ein versteckter Name mit demselben Bereich
        xml.WriteStartElement("definedNames");
        xml.WriteStartElement("definedName");
        xml.WriteAttributeString("name", "_xlnm._FilterDatabase");
        xml.WriteAttributeString("localSheetId", "0");
        xml.WriteAttributeString("hidden", "1");
        xml.WriteString($"{SheetName}!$A$1:$D${count + 1}");
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void WriteStyles(XmlWriter xml)
    {
        xml.WriteStartElement("styleSheet", Main);
        List(xml, "numFmts", 1, () => Element(xml, "numFmt", ("numFmtId", "164"), ("formatCode", TimeFormat)));
        List(xml, "fonts", 2, () =>
        {
            foreach (bool bold in new[] { false, true })
            {
                xml.WriteStartElement("font");
                if (bold) Element(xml, "b");
                Element(xml, "sz", ("val", "11"));
                Element(xml, "name", ("val", "Calibri"));
                Element(xml, "family", ("val", "2"));
                xml.WriteEndElement();
            }
        });
        // Die ersten beiden Füllungen sind vorgegeben
        List(xml, "fills", 2, () =>
        {
            foreach (var pattern in new[] { "none", "gray125" })
            {
                xml.WriteStartElement("fill");
                Element(xml, "patternFill", ("patternType", pattern));
                xml.WriteEndElement();
            }
        });
        List(xml, "borders", 1, () =>
        {
            xml.WriteStartElement("border");
            foreach (var side in new[] { "left", "right", "top", "bottom", "diagonal" }) Element(xml, side);
            xml.WriteEndElement();
        });
        List(xml, "cellStyleXfs", 1, () => Element(xml, "xf", ("numFmtId", "0"), ("fontId", "0"), ("fillId", "0"), ("borderId", "0")));
        List(xml, "cellXfs", 4, () =>
        {
            CellFormat("0", "0");                             // Style.Default
            CellFormat("0", "1", ("applyFont", "1"));         // Style.Header
            CellFormat("164", "0", ("applyNumberFormat", "1")); // Style.Time
            CellFormat("49", "0", ("applyNumberFormat", "1"));  // Style.Text: „@“, bleibt auch beim Bearbeiten in Excel Text
        });
        List(xml, "cellStyles", 1, () => Element(xml, "cellStyle", ("name", "Normal"), ("xfId", "0"), ("builtinId", "0")));
        xml.WriteEndElement();

        void CellFormat(string numberFormat, string font, params ReadOnlySpan<(string, string)> more) =>
            Element(xml, "xf", [("numFmtId", numberFormat), ("fontId", font), ("fillId", "0"), ("borderId", "0"), ("xfId", "0"), .. more]);
    }

    private static void WriteSheet(XmlWriter xml, IReadOnlyList<HistoryEntry> entries, HistoryXlsxTexts texts)
    {
        var range = $"A1:D{entries.Count + 1}";
        xml.WriteStartElement("worksheet", Main);
        Element(xml, "dimension", ("ref", range));

        xml.WriteStartElement("sheetViews");
        xml.WriteStartElement("sheetView");
        xml.WriteAttributeString("tabSelected", "1");
        xml.WriteAttributeString("workbookViewId", "0");
        Element(xml, "pane", ("ySplit", "1"), ("topLeftCell", "A2"), ("activePane", "bottomLeft"), ("state", "frozen"));
        Element(xml, "selection", ("pane", "bottomLeft"), ("activeCell", "A2"), ("sqref", "A2"));
        xml.WriteEndElement();
        xml.WriteEndElement();

        xml.WriteStartElement("cols");
        int column = 0;
        foreach (var width in new[] { "20", "22", "16", "70" })
        {
            column++;
            var number = column.ToString(CultureInfo.InvariantCulture);
            Element(xml, "col", ("min", number), ("max", number), ("width", width), ("customWidth", "1"));
        }
        xml.WriteEndElement();

        xml.WriteStartElement("sheetData");
        Row(1, () =>
        {
            TextCell("A1", Style.Header, texts.Time);
            TextCell("B1", Style.Header, texts.Format);
            TextCell("C1", Style.Header, texts.Source);
            TextCell("D1", Style.Header, texts.Content);
        });
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            int row = i + 2;
            Row(row, () =>
            {
                if (SerialTime(entry.Time) is { } serial) NumberCell($"A{row}", Style.Time, serial);
                else TextCell($"A{row}", Style.Text, HistoryCsv.FormatTime(entry.Time));
                TextCell($"B{row}", Style.Text, texts.FormatLabel(entry.Format));
                TextCell($"C{row}", Style.Text, texts.SourceLabel(entry.Source));
                TextCell($"D{row}", Style.Text, entry.Text);
            });
        }
        xml.WriteEndElement();

        Element(xml, "autoFilter", ("ref", range));
        if (entries.Count > 0)
        {
            // Kein grünes Dreieck an jeder GTIN: Der angebotene Weg „In eine Zahl umwandeln“ zerstörte sie
            xml.WriteStartElement("ignoredErrors");
            Element(xml, "ignoredError", ("sqref", $"D2:D{entries.Count + 1}"), ("numberStoredAsText", "1"));
            xml.WriteEndElement();
        }
        xml.WriteEndElement();

        void Row(int number, Action cells)
        {
            xml.WriteStartElement("row");
            xml.WriteAttributeString("r", number.ToString(CultureInfo.InvariantCulture));
            cells();
            xml.WriteEndElement();
        }

        void Cell(string reference, Style style)
        {
            xml.WriteStartElement("c");
            xml.WriteAttributeString("r", reference);
            xml.WriteAttributeString("s", ((int)style).ToString(CultureInfo.InvariantCulture));
        }

        void NumberCell(string reference, Style style, double value)
        {
            Cell(reference, style);
            xml.WriteElementString("v", value.ToString("R", CultureInfo.InvariantCulture));
            xml.WriteEndElement();
        }

        void TextCell(string reference, Style style, string text)
        {
            Cell(reference, style);
            xml.WriteAttributeString("t", "inlineStr");
            xml.WriteStartElement("is");
            xml.WriteStartElement("t");
            xml.WriteAttributeString("xml", "space", null, "preserve");
            xml.WriteString(Escape(Shorten(text)));
            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndElement();
        }
    }

    /// <summary>
    /// Ortszeit als Tage seit dem 30.12.1899, auf die Sekunde abgeschnitten wie im CSV und in der Liste (Excel rundete sonst
    /// auf). null vor dem 1.3.1900: Dort zählt Excel den 29.2.1900 mit, den es nie gab, und negative Zeiten kennt es nicht.
    /// </summary>
    internal static double? SerialTime(DateTimeOffset time)
    {
        var local = HistoryCsv.ToLocal(time).DateTime;
        if (local < new DateTime(1900, 3, 1)) return null;
        return new DateTime(local.Ticks - local.Ticks % TimeSpan.TicksPerSecond).ToOADate();
    }

    /// <summary>Codes bleiben weit darunter (QR höchstens 7.089 Zeichen); länger kann nur ein von Hand geänderter Verlauf sein.</summary>
    private static string Shorten(string text) => text.Length <= MaxCellLength ? text
        : text[..(char.IsHighSurrogate(text[MaxCellLength - 1]) ? MaxCellLength - 1 : MaxCellLength)];

    /// <summary>
    /// Was in XML nicht vorkommen darf, in der Schreibweise von Office (ST_Xstring): 0x1D wird „_x001D_“. Auch CR, das ein
    /// XML-Leser sonst zu LF machte. Steht so eine Folge schon im Inhalt, bekommt ihr Unterstrich „_x005F_“ – Excel zeigt sie
    /// dann wörtlich. Halbe Surrogatpaare werden zu U+FFFD wie im CSV.
    /// </summary>
    internal static string Escape(string text)
    {
        StringBuilder? sb = null;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            string? replacement = null;
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                sb?.Append(c);
                c = text[++i];
            }
            else if (char.IsSurrogate(c)) replacement = ReplacementCharacter.ToString();
            else if (IsForbidden(c)) replacement = $"_x{(int)c:X4}_";
            else if (c == '_' && LooksEscaped(text, i)) replacement = "_x005F_";

            if (replacement is not null)
            {
                sb ??= new StringBuilder(text.Length + 16).Append(text, 0, i);
                sb.Append(replacement);
            }
            else sb?.Append(c);
        }
        return sb?.ToString() ?? text;
    }

    private static bool IsForbidden(char c) => c is < ' ' and not ('\t' or '\n') or '\uFFFE' or '\uFFFF';

    /// <summary>„_x“, vier Hexziffern und „_“ – oder ein verbotenes Zeichen, denn dessen Ersatz beginnt mit „_“.</summary>
    private static bool LooksEscaped(string text, int at) => at + 6 < text.Length && text[at + 1] == 'x'
        && char.IsAsciiHexDigit(text[at + 2]) && char.IsAsciiHexDigit(text[at + 3])
        && char.IsAsciiHexDigit(text[at + 4]) && char.IsAsciiHexDigit(text[at + 5])
        && (text[at + 6] == '_' || IsForbidden(text[at + 6]));

    private static void List(XmlWriter xml, string name, int count, Action items)
    {
        xml.WriteStartElement(name);
        xml.WriteAttributeString("count", count.ToString(CultureInfo.InvariantCulture));
        items();
        xml.WriteEndElement();
    }

    private static void Element(XmlWriter xml, string name, params ReadOnlySpan<(string Name, string Value)> attributes)
    {
        xml.WriteStartElement(name);
        foreach (var (attribute, value) in attributes) xml.WriteAttributeString(attribute, value);
        xml.WriteEndElement();
    }
}
