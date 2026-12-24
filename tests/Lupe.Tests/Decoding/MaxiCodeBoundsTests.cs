// SPDX-License-Identifier: MIT
using Lupe.Core.Decoding;
using Lupe.Core.Model;

namespace Lupe.Tests.Decoding;

/// <summary>
/// MaxiCodes, deren letztes Datenwort eine Fortsetzung ankündigt, die es nicht gibt: zxing-cpp bis 3.1.1 (Lupe 1.0.0) las
/// dafür hinter dem Ende seines Puffers weiter und gab den fremden Speicher als Inhalt aus. Die Symbole sind bis auf dieses
/// eine Datenwort (und die Fehlerkorrektur dazu) gleich und als Modulraster hinterlegt, damit der Test ohne Bilddecoder auf
/// jedem System läuft.
/// </summary>
public sealed class MaxiCodeBoundsTests
{
    /// <summary>33 Zeilen mit je 30 Modulen, linkes Modul = höchstes Bit. Nur Buchstaben, keine einzige Ziffer.</summary>
    private const string Normal =
        "2aa80000 2a540aa4 27267272 2aaa0000 2a00ff54 18d8d8da 2a800002 2540aa56 32672726 28100800 03f8a2f5 " +
        "2358008e 2a0801a9 029007a8 1c10039c 000002a8 00000057 36400060 00c00302 2ad00794 099805ca 20001200 " +
        "0fd040d7 0d840334 2aaaaa88 00aa565a 2727263c 062c934c 04d17af3 3d96e3b8 154d8b54 1905eb94 139a89a6";

    /// <summary>Wie <see cref="Normal"/>, am Ende „Ziffernfolge“ (NS) – die neun Ziffern dazu fehlen.</summary>
    private const string NumericShiftAtEnd =
        "2aa80000 2a540aa4 27267272 2aaa0000 2a00ff54 18d8d8d8 2a800002 2540aa56 32672726 28100800 03f8a2f5 " +
        "2358008e 2a0801a9 029007a8 1c10039f 000002aa 00000057 36400060 00c00302 2ad00794 099805ca 20001200 " +
        "0fd040d5 0d840334 2aaaaa80 00aa5e1e 27272e38 252da25c 16e05ad3 3eb6e088 19818391 190d23d4 17520dab";

    /// <summary>Wie <see cref="Normal"/>, am Ende „anderer Zeichensatz“ (ECI) – die Nummer dazu fehlt.</summary>
    private const string EciAtEnd =
        "2aa80000 2a540aa4 27267272 2aaa0000 2a00ff54 18d8d8da 2a800001 2540aa54 32672725 28100800 03f8a2f5 " +
        "2358008e 2a0801a9 029007a8 1c10039d 000002a8 00000054 36400060 00c00302 2ad00794 099805ca 20001200 " +
        "0fd040d6 0d840336 2aaaaa0f 00aa56d6 27272efc 370cb24c 16f06ae3 1f86d18a 11410313 11c56b14 135ac1ed";

    private static PixelImage Render(string modules)
    {
        const int columns = 30, module = 8, quiet = 40;
        var rows = modules.Split(' ').Select(r => Convert.ToUInt32(r, 16)).ToArray();
        int width = columns * module + module / 2 + 2 * quiet, height = rows.Length * module + 2 * quiet;
        var pixels = new byte[width * height * 4];
        Array.Fill(pixels, (byte)255);
        for (int y = 0; y < rows.Length * module; y++)
            for (int x = 0; x < columns * module; x++)
            {
                int row = y / module;
                if ((rows[row] >> (columns - 1 - x / module) & 1) == 0) continue;
                // Jede zweite Zeile ist um ein halbes Modul versetzt
                int i = ((quiet + y) * width + quiet + x + (row & 1) * (module / 2)) * 4;
                pixels[i] = pixels[i + 1] = pixels[i + 2] = 0;
            }
        return new PixelImage(width, height, pixels);
    }

    [Fact]
    public void Gegenprobe_vollstaendiger_Code_wird_gelesen()
    {
        var code = Assert.Single(new BarcodeDecoder().Decode(Render(Normal)));

        Assert.Equal("MAXICODE", code.Format);
        const string abc = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        Assert.Equal($"BCDEFGHIJUVWXYZ{abc}{abc}{abc}", code.Text);
    }

    [Theory]
    [InlineData(NumericShiftAtEnd)]
    [InlineData(EciAtEnd)]
    public void Abgeschnittener_Code_liefert_keinen_fremden_Speicher(string modules)
    {
        var image = Render(modules);
        var decoder = new BarcodeDecoder();

        // Der fremde Speicher ist zufällig, deshalb mehrmals – im Inhalt stehen aber immer Ziffern, die der Code nicht hat
        var texts = Enumerable.Range(0, 20).Select(_ => string.Join('|', decoder.Decode(image).Select(c => c.Text))).ToArray();

        Assert.Single(texts.Distinct());
        Assert.DoesNotContain(texts, t => t.Any(char.IsAsciiDigit));
    }
}
