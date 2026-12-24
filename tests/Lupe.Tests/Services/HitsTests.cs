// SPDX-License-Identifier: MIT
using Lupe.Core.Input;
using Lupe.Core.Model;
using Lupe.Services;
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

    private static AppState Demo(Func<LupeSettings, LupeSettings> change)
    {
        var state = AppState.OpenDemo(strict: false, DateTimeOffset.Now);
        state.UpdateSettings(s => change(s with { Sound = false, Actions = ResultActions.Eintippen, ScreenActions = ResultActions.Eintippen }));
        return state;
    }
}
