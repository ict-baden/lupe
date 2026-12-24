// SPDX-License-Identifier: MIT
using Lupe.Core.Camera;
using static Lupe.Tests.Camera.CameraTestSupport;

namespace Lupe.Tests.Camera;

public sealed class RepeatFilterTests
{
    private readonly ManualTimeProvider _time = new();

    private RepeatFilter Filter(int ms) => new(TimeSpan.FromMilliseconds(ms), _time);

    private long At(long ms)
    {
        _time.Set(ms);
        return _time.GetTimestamp();
    }

    private static string[] Texts(IReadOnlyList<Lupe.Core.Model.DecodedCode> codes) => codes.Select(c => c.Text).ToArray();

    [Fact]
    public void Erste_Sichtung_wird_gemeldet_Wiederholung_in_der_Sperre_nicht()
    {
        var f = Filter(3000);
        Assert.Equal(["A"], Texts(f.Filter([Code("A")], At(0))));
        Assert.Empty(f.Filter([Code("A")], At(100)));
        Assert.Empty(f.Filter([Code("A")], At(2999)));
    }

    [Fact]
    public void Sperre_zählt_ab_letzter_Sichtung_nicht_ab_erster()
    {
        var f = Filter(3000);
        Assert.Single(f.Filter([Code("A")], At(0)));
        Assert.Empty(f.Filter([Code("A")], At(2500)));
        // 5000 ms nach der ersten, aber nur 2500 nach der letzten Sichtung → weiter gesperrt
        Assert.Empty(f.Filter([Code("A")], At(5000)));
        // 3000 ms ohne Sichtung → wieder melden
        Assert.Single(f.Filter([Code("A")], At(8000)));
    }

    [Fact]
    public void Nach_Ablauf_wird_erneut_gemeldet()
    {
        var f = Filter(1000);
        Assert.Single(f.Filter([Code("A")], At(0)));
        Assert.Single(f.Filter([Code("A")], At(1000)));
        Assert.Single(f.Filter([Code("A")], At(2500)));
    }

    [Fact]
    public void Text_und_Format_bilden_den_Schlüssel()
    {
        var f = Filter(3000);
        Assert.Single(f.Filter([Code("123", "EAN_8")], At(0)));
        Assert.Single(f.Filter([Code("123", "CODE_128")], At(10)));
        Assert.Single(f.Filter([Code("1234", "EAN_8")], At(20)));
        Assert.Empty(f.Filter([Code("123", "EAN_8"), Code("123", "CODE_128")], At(30)));
        // Groß-/Kleinschreibung ist Inhalt – „abc“ ist ein anderer Code als „ABC“
        Assert.Single(f.Filter([Code("abc")], At(40)));
        Assert.Single(f.Filter([Code("ABC")], At(50)));
    }

    [Fact]
    public void Mehrere_Codes_nur_die_neuen_Reihenfolge_bleibt_Doppelte_einmal()
    {
        var f = Filter(3000);
        Assert.Equal(["B", "A"], Texts(f.Filter([Code("B"), Code("A"), Code("B")], At(0))));
        Assert.Equal(["C", "D"], Texts(f.Filter([Code("A"), Code("C"), Code("B"), Code("D")], At(500))));
    }

    [Fact]
    public void Gesperrte_Sichtung_verlängert_nur_den_gesehenen_Code()
    {
        var f = Filter(1000);
        f.Filter([Code("A"), Code("B")], At(0));
        Assert.Empty(f.Filter([Code("A")], At(900)));
        // A zuletzt bei 900 gesehen, B bei 0
        Assert.Equal(["B"], Texts(f.Filter([Code("A"), Code("B")], At(1500))));
    }

    [Fact]
    public void Sperre_null_meldet_jede_Sichtung()
    {
        var f = Filter(0);
        Assert.Single(f.Filter([Code("A")], At(0)));
        Assert.Single(f.Filter([Code("A")], At(0)));
        Assert.Single(f.Filter([Code("A")], At(1)));
    }

    [Fact]
    public void Clear_vergisst_alles()
    {
        var f = Filter(3000);
        f.Filter([Code("A")], At(0));
        f.Clear();
        Assert.Single(f.Filter([Code("A")], At(1)));
    }

    [Fact]
    public void Abgelaufene_Einträge_werden_aufgeräumt()
    {
        var f = Filter(100);
        for (int i = 0; i < 1000; i++) f.Filter([Code($"Code {i}")], At(i * 10));
        Assert.InRange(f.Count, 1, 11);
    }

    [Fact]
    public void Nullwerte_im_Ergebnis_werden_übersprungen()
    {
        var f = Filter(3000);
        Assert.Equal(["A"], Texts(f.Filter([null!, Code("A")], At(0))));
    }

    // ---------- Mehrere Codes im Bild, dann einer allein ----------

    /// <summary>Ein Bild durch den Filter schicken: „+“ und die neuen Codes, oder „!“ und der allein gebliebene.</summary>
    private string Frame(RepeatFilter f, long ms, params string[] codes)
    {
        var picture = codes.Select(c => Code(c)).ToArray();
        long at = At(ms);
        var fresh = f.Filter(picture, at);
        var alone = f.TakeLeftAlone(picture, at);
        return (fresh.Count > 0 ? "+" + string.Join("+", Texts(fresh)) : "") + (alone is null ? "" : "!" + alone.Text);
    }

    [Fact]
    public void Kommt_ein_Code_neben_einem_anderen_dazu_wird_er_allein_noch_einmal_geliefert()
    {
        var f = Filter(3000);
        Assert.Equal("+A", Frame(f, 0, "A"));
        Assert.Equal("+B", Frame(f, 200, "A", "B"));
        Assert.Equal("", Frame(f, 400, "B"));
        Assert.Equal("", Frame(f, 1399, "B"));
        Assert.Equal("!B", Frame(f, 1400, "B"));
        // Genau einmal, danach gilt wieder nur die Sperre
        for (int t = 1500; t <= 9000; t += 500) Assert.Equal("", Frame(f, t, "B"));
        Assert.Equal("+B", Frame(f, 12_000, "B"));
        Assert.Equal("", Frame(f, 13_500, "B"));
    }

    [Fact]
    public void Ein_Code_der_schon_allein_gemeldet_war_kommt_nicht_noch_einmal()
    {
        var f = Filter(3000);
        Assert.Equal("+A", Frame(f, 0, "A"));
        Assert.Equal("+B", Frame(f, 200, "A", "B"));
        for (int t = 400; t <= 5000; t += 200) Assert.Equal("", Frame(f, t, "A"));
    }

    [Fact]
    public void Findet_die_Erkennung_nur_manchmal_beide_Codes_eines_Etiketts_ist_keiner_allein()
    {
        var f = Filter(3000);
        Assert.Equal("+A+B", Frame(f, 0, "A", "B"));
        for (int t = 100; t <= 6000; t += 100)
            Assert.Equal("", t % 800 == 0 ? Frame(f, t, "A", "B") : Frame(f, t, "A"));
        // Auch nicht, wenn sie abwechselnd gefunden werden
        for (int t = 6100; t <= 9000; t += 100)
            Assert.Equal("", Frame(f, t, t % 900 == 0 ? "B" : "A"));
    }

    [Fact]
    public void Von_beiden_kommt_jeder_der_allein_uebrig_bleibt()
    {
        var f = Filter(3000);
        Assert.Equal("+A+B", Frame(f, 0, "A", "B"));
        Assert.Equal("", Frame(f, 100, "A"));
        Assert.Equal("", Frame(f, 600, "A"));
        Assert.Equal("!A", Frame(f, 1100, "A"));
        Assert.Equal("", Frame(f, 1200, "B"));
        Assert.Equal("", Frame(f, 1800, "B"));
        Assert.Equal("!B", Frame(f, 2200, "B"));
    }

    [Fact]
    public void Nach_einer_Pause_zaehlt_die_Zeit_allein_von_vorn()
    {
        var f = Filter(10_000);
        Assert.Equal("+A+B", Frame(f, 0, "A", "B"));
        Assert.Equal("", Frame(f, 100, "A"));
        // Weggelegt, wieder gezeigt: Im ersten Bild findet die Erkennung nur einen der beiden
        Assert.Equal("", Frame(f, 5000, "A"));
        Assert.Equal("", Frame(f, 5100, "A", "B"));
        Assert.Equal("", Frame(f, 5200, "A"));
        Assert.Equal("", Frame(f, 5700, "A"));
        Assert.Equal("!A", Frame(f, 6200, "A"));
    }

    [Fact]
    public void Abgelaufene_Sperre_meldet_wieder_ganz_normal()
    {
        var f = Filter(1000);
        Assert.Equal("+A+B", Frame(f, 0, "A", "B"));
        Assert.Equal("+B", Frame(f, 1000, "B"));
        for (int t = 1200; t <= 4000; t += 200) Assert.Equal("", Frame(f, t, "B"));
    }

    [Fact]
    public void Ohne_Sperre_kommt_nichts_doppelt()
    {
        var f = Filter(0);
        Assert.Equal("+A+B", Frame(f, 0, "A", "B"));
        for (int t = 100; t <= 2000; t += 100) Assert.Equal("+B", Frame(f, t, "B"));
    }

    [Fact]
    public void Clear_vergisst_auch_aufgeschobene_Codes()
    {
        var f = Filter(3000);
        Assert.Equal("+A+B", Frame(f, 0, "A", "B"));
        f.Clear();
        Assert.Equal("+B", Frame(f, 100, "B"));
        for (int t = 200; t <= 2000; t += 200) Assert.Equal("", Frame(f, t, "B"));
    }

    [Fact]
    public void Negative_Sperre_ist_ein_Programmierfehler()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RepeatFilter(TimeSpan.FromMilliseconds(-1), _time));
    }
}
