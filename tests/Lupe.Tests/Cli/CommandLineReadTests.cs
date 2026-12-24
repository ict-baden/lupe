// SPDX-License-Identifier: MIT
using System.Text.Json;
using Lupe.Cli;
using Lupe.Core.Decoding;
using Lupe.Core.Model;
using Lupe.Tests.Decoding;
using Lupe.Tests.TestSupport;

namespace Lupe.Tests.Cli;

/// <summary>
/// <c>lesen</c> im eigenen Prozess, mit eingesetzter Bildquelle und Erkennung: Exitcodes, Ausgabe und der Abbruch, wenn
/// die Erkennung nicht lädt (LUP-0001). Läuft auf jedem System.
/// </summary>
public sealed class CommandLineReadTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("lupe-cli-");
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();
    private int _loaded;

    public void Dispose()
    {
        try { _folder.Delete(recursive: true); }
        catch (IOException) { }
    }

    /// <summary>Zwei vorhandene Dateien; ihr Inhalt zählt nicht, die Bildquelle liefert <paramref name="image"/>.</summary>
    private int Read(PixelImage image, Func<IReadOnlyList<string>?, BarcodeDecoder> createDecoder)
    {
        var first = Path.Combine(_folder.FullName, "a.png");
        var second = Path.Combine(_folder.FullName, "b.png");
        File.WriteAllBytes(first, [0]);
        File.WriteAllBytes(second, [0]);
        return CommandLine.Read([first, second], _out, _err,
            (_, _) => { Interlocked.Increment(ref _loaded); return Task.FromResult(image); }, createDecoder);
    }

    /// <summary>Vorhandene Dateien, die Bildquelle entscheidet nach dem Namen: „leer…“ ohne Code, „kaputt…“ nicht lesbar, sonst ein QR-Code mit <paramref name="text"/>.</summary>
    private int ReadFiles(string text, params string[] args) => CommandLine.Read(args, _out, _err, (path, _) =>
        Path.GetFileName(path) is var name && name.StartsWith("kaputt", StringComparison.Ordinal) ? throw new InvalidDataException("Das Bild ist beschädigt – „Größe“ fehlt.")
        : Task.FromResult(name.StartsWith("leer", StringComparison.Ordinal) ? Blank : DecodingImages.RenderQr(text, "UTF-8")),
        formats => new BarcodeDecoder(formats));

    private static PixelImage Blank => new(64, 64, Enumerable.Repeat((byte)255, 64 * 64 * 4).ToArray());

    private string NewFile(string name)
    {
        var path = Path.Combine(_folder.FullName, name);
        File.WriteAllBytes(path, [0]);
        return path;
    }

    private string[] OutputLines => _out.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();

    private string[] ErrorLines => _err.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    [Theory]
    [InlineData("DllNotFound")]
    [InlineData("TypeInitialization")]
    public void Ladefehler_meldet_LUP_0001_mit_Exitcode_3_und_liest_kein_weiteres_Bild(string kind)
    {
        int exit = Read(TestCodes.Render("Hallo", BarcodeFormat.QR_CODE), formats => new BarcodeDecoder(formats)
        {
            NativeProblem = () => null,
            Reader = (_, _) => throw ZXingLibraryTests.LoadFailure(kind, "libZXing.so: version `GLIBC_2.38' not found"),
        });

        Assert.Equal(CommandLine.ExitError, exit);
        Assert.NotEqual(CommandLine.ExitNothing, exit);
        Assert.Equal(1, _loaded); // das zweite Bild wird nicht mehr gelesen
        Assert.Equal("", _out.ToString());
        var line = Assert.Single(ErrorLines);
        Assert.StartsWith("LUP-0001: ", line);
        Assert.Contains("GLIBC_2.38", line);
    }

    [Fact]
    public void Ladefehler_aus_der_Vorabpruefung_ebenso()
    {
        int exit = Read(TestCodes.Render("Hallo", BarcodeFormat.QR_CODE),
            formats => new BarcodeDecoder(formats) { NativeProblem = () => ZXingLibrary.Message("version `GLIBC_2.38' not found") });

        Assert.Equal(CommandLine.ExitError, exit);
        Assert.Equal(1, _loaded);
        Assert.StartsWith("LUP-0001: ", Assert.Single(ErrorLines));
    }

    [Fact]
    public void Mit_ladbarer_Erkennung_beide_Bilder_und_Exitcode_0()
    {
        int exit = Read(TestCodes.Render("Hallo", BarcodeFormat.QR_CODE), formats => new BarcodeDecoder(formats));

        Assert.Equal(CommandLine.ExitFound, exit);
        Assert.Equal(2, _loaded);
        Assert.Equal(["QR_CODE\tHallo", "QR_CODE\tHallo"], _out.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        Assert.Empty(ErrorLines);
    }

    [Fact]
    public void Nichts_gefunden_ist_Exitcode_1_ohne_Fehlercode()
    {
        var blank = new PixelImage(64, 64, Enumerable.Repeat((byte)255, 64 * 64 * 4).ToArray());
        int exit = Read(blank, formats => new BarcodeDecoder(formats));

        Assert.Equal(CommandLine.ExitNothing, exit);
        Assert.Equal(2, _loaded);
        Assert.Equal(2, ErrorLines.Length);
        Assert.DoesNotContain(ErrorLines, l => l.StartsWith("LUP-", StringComparison.Ordinal));
    }

    /// <summary>Alles, was unterwegs verloren gehen könnte: Umlaute, Emoji, GS1-Trennzeichen, Zeilenumbruch, Anführungszeichen, Schreibrichtung.</summary>
    private const string Difficult = "Größe „5“ 😀 \"x\" \\n & <b>\r\n10CH\u001D17\t\u0085\u202E 中文\u007F";

    [Fact]
    public void Json_eine_gueltige_Zeile_je_Bild_auch_ohne_Code_und_bei_Fehlern()
    {
        string code = NewFile("Etikett Größe.png"), empty = NewFile("leer.png"), broken = NewFile("kaputt.png");

        int exit = ReadFiles(Difficult, code, "--json", empty, broken);

        Assert.Equal(CommandLine.ExitError, exit);
        Assert.Equal(3, OutputLines.Length);
        Assert.All(OutputLines, l => Assert.All(l, c => Assert.InRange(c, ' ', '~'))); // reines ASCII, kein Umbruch in der Zeile
        var lines = OutputLines.Select(l => JsonDocument.Parse(l).RootElement).ToArray();
        // Genau diese Felder: Sie gehören ab jetzt zur zugesagten Schnittstelle
        Assert.All(lines, l => Assert.Equal(["file", "codes", "error"], l.EnumerateObject().Select(p => p.Name)));
        Assert.Equal([code, empty, broken], lines.Select(l => l.GetProperty("file").GetString()));

        var found = Assert.Single(lines[0].GetProperty("codes").EnumerateArray());
        Assert.Equal(["format", "text", "points"], found.EnumerateObject().Select(p => p.Name));
        Assert.Equal("QR_CODE", found.GetProperty("format").GetString());
        Assert.Equal(Difficult, found.GetProperty("text").GetString());
        // Vier Ecken im Uhrzeigersinn ab oben links, ganze Pixel
        var points = found.GetProperty("points").EnumerateArray().Select(p => p.EnumerateArray().Select(v => v.GetInt32()).ToArray()).ToArray();
        Assert.Equal(4, points.Length);
        Assert.All(points, p => Assert.Equal(2, p.Length));
        Assert.True(points[0][0] < points[1][0] && points[1][1] < points[2][1] && points[3][0] < points[2][0], string.Join(" ", points.Select(p => $"{p[0]},{p[1]}")));
        Assert.Equal(JsonValueKind.Null, lines[0].GetProperty("error").ValueKind);

        Assert.Empty(lines[1].GetProperty("codes").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, lines[1].GetProperty("error").ValueKind);

        Assert.Empty(lines[2].GetProperty("codes").EnumerateArray());
        // Dieselbe Meldung wie auf stderr, dort steht wie bisher auch „Kein Code gefunden“
        Assert.Equal(ErrorLines[1], lines[2].GetProperty("error").GetString());
        Assert.Contains("„Größe“ fehlt", ErrorLines[1]);
        Assert.StartsWith("Kein Code gefunden: ", ErrorLines[0]);
    }

    [Fact]
    public void Json_nennt_auch_ein_fehlendes_Bild_aber_kein_Muster_ohne_Treffer()
    {
        var code = NewFile("a.png");
        var missing = Path.Combine(_folder.FullName, "fehlt.png");

        int exit = ReadFiles("A", "--JSON", missing, Path.Combine(_folder.FullName, "*.tif"), _folder.FullName, Path.Combine(_folder.FullName, "*.png"));

        Assert.Equal(CommandLine.ExitError, exit);
        var lines = OutputLines.Select(l => JsonDocument.Parse(l).RootElement).ToArray();
        Assert.Equal([missing, _folder.FullName, code], lines.Select(l => l.GetProperty("file").GetString()));
        Assert.Equal([1, 1, 0], lines.Select(l => l.GetProperty("error").ValueKind == JsonValueKind.String ? 1 : 0));
        Assert.Equal(3, ErrorLines.Length);
        Assert.StartsWith("Datei nicht gefunden: ", ErrorLines[0]);
        Assert.StartsWith("Keine Datei passt zu ", ErrorLines[1]);
    }

    [Theory]
    [InlineData("--with-file")]
    [InlineData("--mit-datei")]
    [InlineData("--Mit-Datei")]
    public void Mit_Datei_drei_Felder_je_Zeile(string option)
    {
        string a = NewFile("a.png"), empty = NewFile("leer.png"), b = NewFile("b.png");

        int exit = ReadFiles("eins\tzwei", option, a, empty, b);

        Assert.Equal(CommandLine.ExitFound, exit);
        Assert.Equal([$"{a}\tQR_CODE\teins\\tzwei", $"{b}\tQR_CODE\teins\\tzwei"], OutputLines);
        Assert.StartsWith("Kein Code gefunden: ", Assert.Single(ErrorLines));
    }

    [Fact]
    public void Json_geht_vor_Mit_Datei()
    {
        var a = NewFile("a.png");

        Assert.Equal(CommandLine.ExitFound, ReadFiles("A", a, "--json", "--with-file"));

        Assert.Equal(a, JsonDocument.Parse(Assert.Single(OutputLines)).RootElement.GetProperty("file").GetString());
    }

    [Fact]
    public void Steuerzeichen_im_Dateinamen_teilen_die_Zeile_nicht() // unter Linux und macOS erlaubt
    {
        var code = new DecodedCode { Text = "A", Format = "QR_CODE" };

        Assert.Equal(@"/scans/a\tb\nc.png" + "\tQR_CODE\tA", CodeLine.Format(code, "/scans/a\tb\nc.png"));
        Assert.Equal("/scans/a\tb\nc.png", JsonDocument.Parse(JsonLine.Format("/scans/a\tb\nc.png", [code], null)).RootElement.GetProperty("file").GetString());
    }

    [Fact]
    public void Json_mit_halbem_Surrogatpaar_bleibt_gueltig() // Windows erlaubt es im Dateinamen
    {
        var line = JsonLine.Format("C:\\a\uD83D.png", [], null);

        Assert.Equal("C:\\a\uFFFD.png", JsonDocument.Parse(line).RootElement.GetProperty("file").GetString());
    }

    [Fact]
    public void Json_rundet_die_Punkte_auf_ganze_Pixel()
    {
        var line = JsonLine.Format("a.png", [new DecodedCode { Text = "4012345000009", Format = "EAN_13", Points = [(12.4f, 30), (88.6f, 30.5f)] }], null);

        Assert.Equal("""{"file":"a.png","codes":[{"format":"EAN_13","text":"4012345000009","points":[[12,30],[89,30]]}],"error":null}""", line);
    }
}
