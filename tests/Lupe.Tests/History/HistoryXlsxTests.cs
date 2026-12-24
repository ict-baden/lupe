// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Lupe.Core.History;
using Lupe.Core.Model;
using Lupe.Tests.Decoding;
using Lupe.Tests.TestSupport;
using static Lupe.Tests.History.TestEntries;

namespace Lupe.Tests.History;

/// <summary>
/// Export als Excel-Arbeitsmappe: Aufbau der Datei und Inhalte nach dem Zurücklesen. Gelesen wird hier mit ZIP und XML nach
/// der Beschreibung des Formats, unabhängig von der Implementierung.
/// </summary>
public sealed partial class HistoryXlsxTests : IDisposable
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly HistoryXlsxTexts Texts = new("Zeit", "Format", "Quelle", "Inhalt", f => "F:" + f, s => "Q:" + s);

    private readonly TempFolder _temp = new();
    private string XlsxPath => _temp.File("export.xlsx");

    public void Dispose() => _temp.Dispose();

    private Dictionary<string, XDocument> Export(params HistoryEntry[] entries)
    {
        var store = new HistoryStore(_temp.File("verlauf.json"), limit: HistoryStore.MaxLimit, persist: false);
        foreach (var entry in entries) store.Add(entry);
        store.ExportXlsx(XlsxPath, Texts);
        return ReadParts(XlsxPath);
    }

    private static Dictionary<string, XDocument> ReadParts(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var stream = e.Open();
            return XDocument.Load(stream, LoadOptions.PreserveWhitespace);
        });
    }

    private static List<XElement> Rows(Dictionary<string, XDocument> parts) =>
        parts["xl/worksheets/sheet1.xml"].Root!.Element(Main + "sheetData")!.Elements(Main + "row").ToList();

    /// <summary>Text einer Zelle, „_xHHHH_“ aufgelöst wie in Excel (von links, ohne Überlappung).</summary>
    private static string Text(XElement cell)
    {
        Assert.Equal("inlineStr", (string?)cell.Attribute("t"));
        return Escapes().Replace(cell.Element(Main + "is")!.Element(Main + "t")!.Value,
            m => ((char)int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());
    }

    [GeneratedRegex("_x([0-9A-Fa-f]{4})_")]
    private static partial Regex Escapes();

    private string Content(string text) => Text(Rows(Export(Make(text)))[1].Elements().ElementAt(3));

    [Fact]
    public void Aufbau_Teile_Verweise_und_Inhaltstypen_passen_zusammen()
    {
        var parts = Export(Make("https://example.org/1", 1), Make("4012345000009", format: "EAN_13"));

        Assert.Equal(["[Content_Types].xml", "_rels/.rels", "xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/workbook.xml", "xl/worksheets/sheet1.xml"],
            parts.Keys.Order(StringComparer.Ordinal));
        // Jeder Verweis zeigt auf einen vorhandenen Teil, und jeder Teil hat einen Inhaltstyp
        foreach (var (rels, folder) in new[] { ("_rels/.rels", ""), ("xl/_rels/workbook.xml.rels", "xl/") })
            Assert.All(parts[rels].Root!.Elements(), r => Assert.Contains(folder + (string?)r.Attribute("Target"), parts.Keys));
        var types = parts["[Content_Types].xml"].Root!.Elements().Where(e => e.Name.LocalName == "Override").ToDictionary(e => (string)e.Attribute("PartName")!, e => (string)e.Attribute("ContentType")!);
        Assert.Equal(["/xl/styles.xml", "/xl/workbook.xml", "/xl/worksheets/sheet1.xml"], types.Keys.Order(StringComparer.Ordinal));
        Assert.EndsWith("spreadsheetml.sheet.main+xml", types["/xl/workbook.xml"]);

        var sheet = Assert.Single(parts["xl/workbook.xml"].Descendants(Main + "sheet"));
        Assert.Equal("Lupe", (string?)sheet.Attribute("name"));
        var target = parts["xl/_rels/workbook.xml.rels"].Root!.Elements().Single(r => (string?)r.Attribute("Id") == (string?)sheet.Attribute(Relations + "id"));
        Assert.Equal("worksheets/sheet1.xml", (string?)target.Attribute("Target"));

        // Zellformate, auf die das Blatt verweist, gibt es
        int formats = parts["xl/styles.xml"].Root!.Element(Main + "cellXfs")!.Elements().Count();
        Assert.All(parts["xl/worksheets/sheet1.xml"].Descendants(Main + "c"), c => Assert.InRange((int)c.Attribute("s")!, 0, formats - 1));
    }

    [Fact]
    public void Kopfzeile_fest_mit_Filter_ueber_alle_Zeilen()
    {
        var parts = Export(Make("neu", 1), Make("alt"));
        var sheet = parts["xl/worksheets/sheet1.xml"].Root!;
        var rows = Rows(parts);

        Assert.Equal(["Zeit", "Format", "Quelle", "Inhalt"], rows[0].Elements().Select(Text));
        var pane = sheet.Descendants(Main + "pane").Single();
        Assert.Equal(("1", "A2", "frozen"), ((string?)pane.Attribute("ySplit"), (string?)pane.Attribute("topLeftCell"), (string?)pane.Attribute("state")));
        Assert.Equal("A1:D3", (string?)sheet.Element(Main + "autoFilter")!.Attribute("ref"));
        Assert.Equal("Lupe!$A$1:$D$3", parts["xl/workbook.xml"].Descendants(Main + "definedName").Single().Value);
        // Neueste zuerst, Bezeichnungen aus der Oberfläche
        Assert.Equal(["F:QR_CODE", "Q:Kamera", "neu"], rows[1].Elements().Skip(1).Select(Text));
        Assert.Equal("alt", Text(rows[2].Elements().Last()));
        // Zeilen und Zellen tragen ihre Lage
        Assert.Equal(["A3", "B3", "C3", "D3"], rows[2].Elements().Select(c => (string?)c.Attribute("r")));
    }

    [Fact]
    public void Zeit_ist_eine_Datumszelle_in_Ortszeit_auf_die_Sekunde()
    {
        var local = new DateTime(2026, 3, 5, 23, 8, 9, 987);
        var time = new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)).ToOffset(TimeSpan.FromHours(-7));

        var parts = Export(Make("x") with { Time = time });

        var cell = Rows(parts)[1].Elements().First();
        Assert.Null(cell.Attribute("t"));
        // Tage seit dem 30.12.1899 (Datumswerte ab März 1900)
        double serial = double.Parse(cell.Element(Main + "v")!.Value, CultureInfo.InvariantCulture);
        Assert.Equal(new DateTime(2026, 3, 5, 23, 8, 9), new DateTime(1899, 12, 30).AddSeconds(Math.Round(serial * 86400, 3)));
        var style = parts["xl/styles.xml"].Root!.Element(Main + "cellXfs")!.Elements().ElementAt((int)cell.Attribute("s")!);
        var format = parts["xl/styles.xml"].Descendants(Main + "numFmt").Single(f => (string?)f.Attribute("numFmtId") == (string?)style.Attribute("numFmtId"));
        Assert.Equal("yyyy-mm-dd hh:mm:ss", (string?)format.Attribute("formatCode"));
    }

    [Fact]
    public void Zeit_vor_1900_steht_als_Text_da() // nur in einem von Hand geänderten Verlauf
    {
        var rows = Rows(Export(Make("alt") with { Time = DateTimeOffset.MinValue }));

        Assert.StartsWith("01.01.0001 ", Text(rows[1].Elements().First()));
    }

    [Theory]
    [InlineData("04012345000009")]                  // GTIN-14: führende Null
    [InlineData("340123450000000018")]              // SSCC: mehr Stellen, als eine Zahl in Excel hat
    [InlineData("=HYPERLINK(\"https://evil.example\";\"klick\")")]
    [InlineData("=1+1")]
    [InlineData("+49 721 123")]
    [InlineData("-5")]
    [InlineData("@SUM(1+1)")]
    [InlineData("1E5")]
    [InlineData("TRUE")]
    [InlineData("2026-10-14")]
    [InlineData("")]
    [InlineData("  Leerzeichen am Rand\t")]
    [InlineData("010401234500000910CH-4711\u001D17271231")]
    [InlineData("eins\nzwei\r\ndrei\rvier")]
    [InlineData("Grüße 😀 中文 <b>&amp;</b> \"x\"")]
    [InlineData("_x001D_")]                         // wörtlich, kein GS
    [InlineData("_x005F_x001D_ _x00e4_ _X0041_ _x41_ _x0041")]
    [InlineData("_x0041\u001Dx0042_")]              // Rest vor und hinter einem ersetzten Zeichen
    [InlineData("_x0041_x0042_x0043_")]
    [InlineData("\0\u0001\u0008\u000B\u001F\u007F\u0085\u009F\u2028\uFFFE\uFFFF")]
    public void Inhalt_ist_Text_und_kommt_unveraendert_zurueck(string text)
    {
        var parts = Export(Make(text));

        var cell = Rows(parts)[1].Elements().ElementAt(3);
        Assert.Equal(text, Text(cell));
        // Nie eine Formel, und Zellformat „@“: bleibt auch Text, wenn man die Zelle in Excel bearbeitet
        Assert.Empty(parts["xl/worksheets/sheet1.xml"].Descendants(Main + "f"));
        Assert.Equal("49", (string?)parts["xl/styles.xml"].Root!.Element(Main + "cellXfs")!.Elements().ElementAt((int)cell.Attribute("s")!).Attribute("numFmtId"));
    }

    [Fact]
    public void Zufaellige_Inhalte_ueberstehen_den_Rundlauf()
    {
        var random = new Random(4711);
        string[] pieces = ["_", "x", "0", "4", "1", "F", "_x0041", "_x005F_", "\u001D", "\r", "\n", "😀", " ", "\0", "ä"];
        var texts = Enumerable.Range(0, 500).Select(_ => string.Concat(Enumerable.Range(0, random.Next(0, 14)).Select(_ => pieces[random.Next(pieces.Length)]))).ToArray();

        var rows = Rows(Export([.. texts.Select((t, i) => Make(t, minutes: -i))]));

        Assert.Equal(texts, rows.Skip(1).Select(r => Text(r.Elements().Last())));
    }

    [Fact]
    public void Halbes_Surrogatpaar_bricht_den_Export_nicht()
    {
        Assert.Equal("kaputt \uFFFD hier \uFFFD", Content("kaputt \uD800 hier \uDE00"));
        Assert.Equal("\uFFFD", Content("\uD83D"));
    }

    [Fact]
    public void Mehr_als_in_eine_Zelle_passt_wird_abgeschnitten()
    {
        Assert.Equal(new string('a', 32_767), Content(new string('a', 40_000)));
        Assert.Equal(new string('a', 32_767), Content(new string('a', 32_767)));
        // Kein Emoji zerschneiden
        Assert.Equal(new string('a', 32_766), Content(new string('a', 32_766) + "😀"));
    }

    [Fact]
    public void Zahlen_und_Daten_haengen_nicht_von_der_Kultur_ab()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var german = Rows(Export(Make("x", 3), Make("y"))).Select(r => r.ToString());
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            Assert.Equal(german, Rows(Export(Make("x", 3), Make("y"))).Select(r => r.ToString()));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Leerer_Verlauf_ergibt_nur_die_Kopfzeile()
    {
        var parts = Export();

        Assert.Single(Rows(parts));
        Assert.Equal("A1:D1", (string?)parts["xl/worksheets/sheet1.xml"].Root!.Element(Main + "autoFilter")!.Attribute("ref"));
    }

    [LeistungFact]
    public void Zehntausend_Eintraege_ohne_lange_Wartezeit()
    {
        var store = new HistoryStore(_temp.File("verlauf.json"), limit: HistoryStore.MaxLimit, persist: false);
        for (int i = 0; i < HistoryStore.MaxLimit; i++) store.Add(Make($"010401234500000910CH-{i}\u001D17271231", i));

        var watch = Stopwatch.StartNew();
        store.ExportXlsx(XlsxPath, Texts);

        // Großzügig: Allein sind es rund 0,3 s, neben den übrigen Tests auf einem ausgelasteten Rechner wurden 3 s gemessen
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"dauerte {watch.ElapsedMilliseconds} ms");
        Assert.Equal(HistoryStore.MaxLimit + 1, Rows(ReadParts(XlsxPath)).Count);
    }

    [WindowsFact]
    public void Export_ueber_eine_in_Excel_geoeffnete_Datei_meldet_sich_deutsch()
    {
        File.WriteAllText(XlsxPath, "alt");
        var store = new HistoryStore(persist: false);
        store.Add(Make("x"));

        IOException ex;
        // Excel öffnet Arbeitsmappen mit Schreibsperre
        using (new FileStream(XlsxPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        {
            ex = Assert.Throws<IOException>(() => store.ExportXlsx(XlsxPath, Texts));
        }

        Assert.Contains("exportiert werden", ex.Message);
        Assert.Contains("anderen Programm", ex.Message);
        Assert.Equal("alt", File.ReadAllText(XlsxPath));
        Assert.Equal(["export.xlsx"], _temp.FileNames());
    }
}
