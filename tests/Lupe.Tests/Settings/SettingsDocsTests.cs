// SPDX-License-Identifier: MIT
using System.Reflection;
using Lupe.Core.Localization;
using Lupe.Core.Model;
using Lupe.Core.Settings;

namespace Lupe.Tests.Settings;

/// <summary>
/// docs/settings.md gegen den Code: Jede Einstellung steht in der Übersicht und in der Tabelle der Schlüssel, und das
/// JSON-Beispiel ist genau die Datei, die Lupe mit den Standardwerten schreibt.
/// </summary>
public sealed class SettingsDocsTests : IDisposable
{
    // Kopie neben der Test-DLL (Lupe.Tests.csproj), nicht über den Quellpfad: siehe LocalizationTests
    private static readonly string Page =
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Repo", "docs", "settings.md")).ReplaceLineEndings("\n");

    private static readonly string[] Names =
        [.. typeof(LupeSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name)];

    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    /// <summary>Text eines Abschnitts, von der Überschrift bis zur nächsten „## “.</summary>
    private static string Section(string heading)
    {
        int start = Page.IndexOf($"\n## {heading}\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"Abschnitt „{heading}“ fehlt");
        int end = Page.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        return end < 0 ? Page[start..] : Page[start..end];
    }

    private static string[] TableRows(string heading) =>
        [.. Section(heading).Split('\n').Where(line => line.StartsWith('|'))];

    [Fact]
    public void Uebersicht_nennt_jede_Einstellung()
    {
        var rows = TableRows("Overview");

        // TrayHintShown ist ein Merker der Oberfläche, keine Einstellung
        Assert.Empty(Names.Except([nameof(LupeSettings.TrayHintShown)]).Where(name => !rows.Any(r => r.EndsWith($"| `{name}` |", StringComparison.Ordinal))));
    }

    [Fact]
    public void Tabelle_der_Schluessel_nennt_jedes_Feld_der_Datei()
    {
        var rows = TableRows("The settings file");
        string? RowOf(string name) => rows.FirstOrDefault(r => r.Split('|')[1].Contains($"`{name}`", StringComparison.Ordinal));

        Assert.Empty(Names.Where(name => RowOf(name) is null));
        Assert.All(UiLanguage.Supported, code => Assert.Contains($"`\"{code}\"`", RowOf(nameof(LupeSettings.Language))));
    }

    [Fact]
    public void Beispiel_ist_die_Datei_mit_allen_Standardwerten()
    {
        var file = _temp.File("einstellungen.json");
        // Die Seite beschreibt Windows; macOS hat ein anderes Tastenkürzel
        SettingsStore.Save(new LupeSettings { ScreenHotkey = Hotkey.Default }, file);

        var example = Section("The settings file").Split("```json\n")[1].Split("\n```")[0];

        Assert.Equal(File.ReadAllText(file).ReplaceLineEndings("\n").Trim(), example);
    }
}
