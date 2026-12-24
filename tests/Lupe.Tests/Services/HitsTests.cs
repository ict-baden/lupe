// SPDX-License-Identifier: MIT
using Lupe.Core.Camera;
using Lupe.Core.Input;
using Lupe.Core.Model;
using Lupe.Services;
using Lupe.Tests.Camera;
using Lupe.Tests.Ui;

namespace Lupe.Tests.Services;

/// <summary>Was die Treffer-Pipeline eintippt und was sie danach meldet, mit einer Attrappe statt der Tastatur.</summary>
public sealed class HitsTests
{
    private const string Gs1 = "10CH-4711\u001D17271231";
    private const string SeparatorHint = "Trennzeichen im Code (GS1) nicht getippt – siehe Einstellungen › Bei einem Treffer.";
    private const string ControlHint = "Steuerzeichen im Code nicht getippt.";

    /// <summary>
    /// Welche Einstellung für welche Quelle gilt – so steht es in docs/settings.md („On a detected code“ und Tabelle der
    /// Schlüssel): „Eintippen“ in Actions gilt nur für die Kamera, für Datei und Zwischenablage zählt es nicht.
    /// </summary>
    [Theory]
    [InlineData(ScanSource.Kamera, ResultActions.Kopieren | ResultActions.Eintippen)]
    [InlineData(ScanSource.Datei, ResultActions.Kopieren)]
    [InlineData(ScanSource.Zwischenablage, ResultActions.Kopieren)]
    [InlineData(ScanSource.Bildschirm, ResultActions.Eintippen | ResultActions.LinkOeffnen)]
    public void Aktionen_je_Quelle_wie_in_der_Doku(ScanSource source, ResultActions expected) =>
        UiSession.Run(() =>
        {
            using var state = Demo(s => s with
            {
                Actions = ResultActions.Kopieren | ResultActions.Eintippen,
                ScreenActions = ResultActions.Eintippen | ResultActions.LinkOeffnen,
            });

            Assert.Equal(expected, new Hits(state).ActionsFor(source));
        });

    [Theory]
    // Weglassen: Der Text bleibt, wie er ist (KeyboardTyper lässt das Zeichen aus), dafür mit Hinweis
    [InlineData(Gs1, "", Gs1, SeparatorHint)]
    [InlineData(Gs1, "|", "10CH-4711|17271231", "")]
    [InlineData(Gs1, " ", "10CH-4711 17271231", "")]
    // ISO 15434 (z. B. Etiketten der Autoindustrie): Für RS und EOT gibt es keinen Ersatz
    [InlineData("[)>\u001E06\u001D9N1\u001DS2\u001E\u0004", "|", "[)>\u001E06|9N1|S2\u001E\u0004", ControlHint)]
    [InlineData("[)>\u001E06\u001D9N1\u001E\u0004", "", "[)>\u001E06\u001D9N1\u001E\u0004", SeparatorHint)]
    [InlineData("eins\r\nzwei\tdrei", "", "eins zwei\tdrei", "")]
    [InlineData("4012345000009", "|", "4012345000009", "")]
    public void Eintippen_ersetzt_das_Trennzeichen_oder_weist_darauf_hin(string content, string separator, string typed, string problem) =>
        UiSession.Run(async () =>
        {
            using var state = Demo(s => s with { TypeGroupSeparator = separator, TypeSuffix = "Tab", TypeDelayMs = 5 });
            var calls = new List<(nint, string, string, int)>();
            var hits = new Hits(state) { TypeInto = (target, text, suffix, delay) => { calls.Add((target, text, suffix, delay)); return Task.FromResult<string?>(null); } };

            foreach (var source in new[] { ScanSource.Bildschirm, ScanSource.Kamera })
            {
                calls.Clear();
                var report = await hits.ReportAsync([new DecodedCode { Text = content, Format = "DATA_MATRIX" }], source, typeTarget: 42);

                Assert.Equal((42, typed, "Tab", 5), Assert.Single(calls));
                Assert.Equal(ResultActions.Eintippen, report.Outcome.Done);
                Assert.Equal(problem, string.Join(" ", report.Outcome.Problems));
                // Der Verlauf behält das Original und den Vermerk, dass getippt wurde
                Assert.Equal((content, ResultActions.Eintippen), (state.History.Entries[0].Text, state.History.Entries[0].ActionsDone));
            }
        });

    [Fact]
    public void Kein_Hinweis_wenn_gar_nicht_getippt_wurde() =>
        UiSession.Run(async () =>
        {
            using var state = Demo(s => s);
            var hits = new Hits(state) { TypeInto = (_, _, _, _) => Task.FromResult<string?>("Zielfenster weg.") };

            var outcome = await hits.RunActionsAsync(new DecodedCode { Text = Gs1, Format = "DATA_MATRIX" }, ScanSource.Bildschirm, typeTarget: 42);

            Assert.Equal(ResultActions.Keine, outcome.Done);
            Assert.Equal(["Zielfenster weg."], outcome.Problems);
        });

    [Fact]
    public void Kopieren_behaelt_das_Trennzeichen_auch_mit_Ersatz() =>
        UiSession.Run(async () =>
        {
            using var state = Demo(s => s with { TypeGroupSeparator = "|", ScreenActions = ResultActions.Kopieren | ResultActions.Eintippen });
            var hits = new Hits(state) { TypeInto = (_, _, _, _) => Task.FromResult<string?>(null) };

            var outcome = await hits.RunActionsAsync(new DecodedCode { Text = Gs1, Format = "DATA_MATRIX" }, ScanSource.Bildschirm, typeTarget: 42);

            Assert.Equal(ResultActions.Kopieren | ResultActions.Eintippen, outcome.Done);
            Assert.Equal(Gs1, await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(Shell.Clipboard()!));
        });

    /// <summary>
    /// Etiketten durchreichen: Das zweite kommt ins Bild, solange das erste noch zu sehen ist. Mit der echten Sperre, sonst fiele
    /// nicht auf, dass sie den zweiten Code nach seiner ersten Meldung für sich behält.
    /// </summary>
    [Theory]
    [InlineData(42, new[] { "A", "B" }, new[] { HitSound.Hit, HitSound.Several, HitSound.Hit }, ResultActions.Eintippen)]
    // Lupe selbst vorn: Die Codes stehen auf der Kamera-Seite zur Auswahl, nichts läuft von allein
    [InlineData(0, new string[0], new[] { HitSound.Hit, HitSound.Several }, ResultActions.Keine)]
    internal void Kamera_holt_die_Aktionen_nach_wenn_ein_Code_allein_uebrig_bleibt(int target, string[] typed, HitSound[] sounds, ResultActions done) =>
        UiSession.Run(async () =>
        {
            using var state = Demo(s => s with { Sound = true });
            var (texts, played) = (new List<string>(), new List<HitSound>());
            var hits = new Hits(state) { TypeInto = (_, text, _, _) => { texts.Add(text); return Task.FromResult<string?>(null); }, PlaySound = played.Add };
            int before = state.History.Entries.Count;
            var time = new ManualTimeProvider();
            var filter = new RepeatFilter(TimeSpan.FromSeconds(3), time);

            for (int ms = 0; ms < 10_000; ms += 200)
            {
                time.Set(ms);
                DecodedCode[] picture = ms == 0 ? [Qr("A")] : ms == 200 ? [Qr("A"), Qr("B")] : [Qr("B")];
                var fresh = filter.Filter(picture, time.GetTimestamp());
                if (fresh.Count > 0) await hits.ReportAsync(fresh, ScanSource.Kamera, target, picture.Length);
                if (filter.TakeLeftAlone(picture, time.GetTimestamp()) is { } code) await hits.ReportLeftAloneAsync(code, target);
            }

            Assert.Equal(typed, texts);
            Assert.Equal(sounds, played);
            // Kein zweiter Eintrag für B, dafür der Vermerk im ersten
            Assert.Equal(["B", "A"], state.History.Entries.Take(state.History.Entries.Count - before).Select(e => e.Text));
            Assert.Equal(done, state.History.Entries[0].ActionsDone);
        });

    [Fact]
    public void Nachgeholte_Aktionen_ergaenzen_was_schon_vermerkt_ist() =>
        UiSession.Run(async () =>
        {
            using var state = Demo(s => s);
            var hits = new Hits(state) { TypeInto = (_, _, _, _) => Task.FromResult<string?>(null) };
            var report = await hits.ReportAsync([Qr("A"), Qr("B")], ScanSource.Kamera, typeTarget: 0, inPicture: 2);
            // Inzwischen in der Liste „Kopieren“ gedrückt: Der Eintrag im Verlauf ist ein anderer als der aus der Meldung
            hits.Record(new CodeItem(report.Codes[1], ScanSource.Kamera, report.Time, null, entry: report.Entries[1]), ResultActions.Kopieren);

            var later = await hits.ReportLeftAloneAsync(Qr("B"), typeTarget: 42);

            var entry = Assert.Single(state.History.Entries, e => e.Time == report.Time && e.Text == "B");
            Assert.Equal(ResultActions.Kopieren | ResultActions.Eintippen, entry.ActionsDone);
            Assert.Same(entry, Assert.Single(later!.Entries));
            Assert.Equal((report.Time, ResultActions.Eintippen, false), (later.Time, later.Outcome.Done, later.NeedsChoice));
        });

    [Fact]
    public void Nichts_nachzuholen_ohne_Aktionen_und_nach_dem_Loeschen_kein_neuer_Eintrag() =>
        UiSession.Run(async () =>
        {
            using var state = Demo(s => s with { Sound = true });
            var (typed, played) = (0, new List<HitSound>());
            var hits = new Hits(state) { TypeInto = (_, _, _, _) => { typed++; return Task.FromResult<string?>(null); }, PlaySound = played.Add };
            var report = await hits.ReportAsync([Qr("A"), Qr("B")], ScanSource.Kamera, typeTarget: 42);
            state.History.Remove(report.Entries[1]!);
            int count = state.History.Entries.Count;
            played.Clear();

            state.UpdateSettings(s => s with { Actions = ResultActions.Keine });
            Assert.Null(await hits.ReportLeftAloneAsync(Qr("B"), typeTarget: 42));
            Assert.Empty(played);

            state.UpdateSettings(s => s with { Actions = ResultActions.Eintippen });
            Assert.Null(Assert.Single((await hits.ReportLeftAloneAsync(Qr("B"), typeTarget: 42))!.Entries));
            Assert.Equal((1, count), (typed, state.History.Entries.Count));
        });

    [Fact]
    public void Mehrere_Codes_vom_Bildschirm_und_aus_Dateien_klingen_wie_bisher() =>
        UiSession.Run(async () =>
        {
            using var state = Demo(s => s with { Sound = true });
            var played = new List<HitSound>();
            var hits = new Hits(state) { TypeInto = (_, _, _, _) => Task.FromResult<string?>(null), PlaySound = played.Add };
            foreach (var source in new[] { ScanSource.Bildschirm, ScanSource.Datei, ScanSource.Zwischenablage })
                await hits.ReportAsync([Qr("A"), Qr("B")], source, typeTarget: 42);
            Assert.Equal([HitSound.Hit, HitSound.Hit, HitSound.Hit], played);
        });

    private static DecodedCode Qr(string text) => new() { Text = text, Format = "QR_CODE" };

    private static AppState Demo(Func<LupeSettings, LupeSettings> change)
    {
        var state = AppState.OpenDemo(strict: false, DateTimeOffset.Now);
        state.UpdateSettings(s => change(s with { Sound = false, Actions = ResultActions.Eintippen, ScreenActions = ResultActions.Eintippen }));
        return state;
    }
}
