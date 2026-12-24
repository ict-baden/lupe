// SPDX-License-Identifier: MIT
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Lupe.Core.Camera;
using Lupe.Core.Model;
using Lupe.Services;
using Lupe.Tests.Camera;
using Lupe.UI;
using Lupe.UI.Pages;
using Lupe.UI.Theme;

namespace Lupe.Tests.Ui;

/// <summary>Oberfläche ohne Bildschirm (Avalonia.Headless): Navigation, Meldungen, Tastenkürzel-Aufnahme, Auswahlfenster, Verlauf.</summary>
public sealed class UiTests
{
    // Seitenwechsel: unter macOS mit ⌘, sonst mit Strg (wie MainWindow)
    private static RawInputModifiers Command => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static AppState Demo() => AppState.OpenDemo(strict: false, new DateTimeOffset(2026, 10, 14, 10, 42, 0, TimeSpan.Zero));

    [Fact]
    public void Strg_Ziffer_wechselt_die_Seite()
    {
        UiSession.Run(() =>
        {
            using var state = Demo();
            var window = new MainWindow(state);
            window.Show();
            try
            {
                Assert.Equal("Kamera", window.PageTitle.Text);
                window.KeyPressQwerty(PhysicalKey.Digit4, Command);
                Assert.Equal("Verlauf", window.PageTitle.Text);
                Assert.True(window.NavHistory.IsChecked);
                window.KeyPressQwerty(PhysicalKey.Digit6, Command);
                Assert.Equal("Info", window.PageTitle.Text);
                window.ShowPage("einstellungen");
                Assert.Equal("Einstellungen", window.PageTitle.Text);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Abzeichen_und_Tastenkuerzel_in_der_Demo()
    {
        UiSession.Run(() =>
        {
            using var state = Demo();
            var window = new MainWindow(state);
            window.Show();
            try
            {
                Assert.Equal("12", window.NavHistory.Badge);
                Assert.Equal("in der Demo aus", window.StatusDetail.Text);
                Assert.Equal("Lupe – Demo", window.Title);

                // Belegtes Kürzel: Warnung am Bildschirm-Eintrag (außerhalb der Demo)
                using var real = AppState.OpenDemo(strict: true, DateTimeOffset.Now);
                var other = new MainWindow(real);
                real.SetHotkeyStatus(false, "Belegt von einem anderen Programm.");
                Assert.Equal("!", other.NavScreen.Badge);
                Assert.True(other.NavScreen.BadgeWarning);
                real.SetHotkeyStatus(true, null);
                Assert.Null(other.NavScreen.Badge);
                other.Close();
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Meldung_erscheint_unten_und_laesst_sich_schliessen()
    {
        UiSession.Run(() =>
        {
            using var state = Demo();
            var window = new MainWindow(state);
            window.Show();
            try
            {
                Assert.False(window.InfoBar.IsVisible);
                state.Report(NoticeKind.Warning, "Achtung, Test.");
                Assert.True(window.InfoBar.IsVisible);
                Assert.Equal("Achtung, Test.", window.InfoText.Text);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Tastenkuerzel_wird_im_Feld_aufgenommen()
    {
        UiSession.Run(() =>
        {
            using var state = Demo();
            var page = new SettingsPage(state);
            var window = new Window { Content = page, Width = 1000, Height = 700 };
            window.Show();
            try
            {
                page.OnShown();
                page.HotkeyBox.Focus();
                Assert.True(state.HotkeySuspended, "Während der Aufnahme ist das globale Kürzel abgemeldet.");

                // Ohne Strg/Alt/Win: abgelehnt, Aufnahme läuft weiter
                window.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.None);
                Assert.Equal(Hotkey.PlatformDefault, state.Settings.ScreenHotkey);

                window.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.Control | RawInputModifiers.Alt);
                Assert.Equal(new Hotkey(true, true, false, false, 0x4B), state.Settings.ScreenHotkey);
                Assert.False(state.HotkeySuspended, "Nach der Aufnahme ist das Kürzel wieder angemeldet.");
                Assert.Contains("K", page.HotkeyBox.Text);

                // F-Tasten gehen auch allein
                page.LimitBox.Focus();
                page.HotkeyBox.Focus();
                window.KeyPressQwerty(PhysicalKey.F9, RawInputModifiers.None);
                Assert.Equal(new Hotkey(false, false, false, false, 0x78), state.Settings.ScreenHotkey);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Karte_GS1_Trennzeichen_zeigt_und_speichert_das_Zeichen()
    {
        UiSession.Run(() =>
        {
            using var state = Demo();
            // Aus der Datei: eins, das die Auswahl nicht anbietet
            state.UpdateSettings(s => s with { TypeGroupSeparator = "€" });
            var page = new SettingsPage(state);
            var window = new Window { Content = page, Width = 1000, Height = 700 };
            window.Show();
            try
            {
                page.OnShown();
                Assert.Equal(new SeparatorChoice("€", "€"), page.SeparatorBox.SelectedItem);
                Assert.Equal(["Weglassen", "Leerzeichen", "|", "#", "~", ";", "€"], Labels());

                page.SeparatorBox.SelectedIndex = 2;
                Assert.Equal("|", state.Settings.TypeGroupSeparator);
                Assert.Equal(new SeparatorChoice("|", "|"), page.SeparatorBox.SelectedItem);
                Assert.Equal(["Weglassen", "Leerzeichen", "|", "#", "~", ";"], Labels());

                // Wie die Taste danach: nur bedienbar, wenn für eine Quelle getippt wird (in der Demo beim Bildschirm)
                Assert.True(page.SeparatorBox.IsEnabled);
                page.ScrType.IsChecked = false;
                page.ScrType.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(page.SeparatorBox.IsEnabled);
                Assert.Equal("|", state.Settings.TypeGroupSeparator);
            }
            finally
            {
                window.Close();
            }

            IEnumerable<string> Labels() => page.SeparatorBox.Items.Cast<SeparatorChoice>().Select(c => c.Label);
        });
    }

    [Fact]
    public void Auswahlfenster_nimmt_den_Code_unter_der_Zifferntaste()
    {
        UiSession.Run(async () =>
        {
            var time = DateTimeOffset.Now;
            var codes = new[] { "eins", "zwei", "drei" }.Select(t => new DecodedCode { Text = t, Format = "QR_CODE" }).ToList();
            var items = codes.Select((c, i) => new CodeItem(c, ScanSource.Bildschirm, time, null, i + 1)).ToList();
            var window = new CodeChoiceWindow(items, "kopiert", anchor: null);
            var choice = window.ChooseAsync();
            window.KeyPressQwerty(PhysicalKey.Digit2, RawInputModifiers.None);
            var (outcome, code) = await choice;
            Assert.Equal(CodeChoiceWindow.Outcome.Chosen, outcome);
            Assert.Same(codes[1], code);

            var cancelled = new CodeChoiceWindow(items, "", anchor: null);
            var second = cancelled.ChooseAsync();
            cancelled.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(CodeChoiceWindow.Outcome.Cancelled, (await second).Outcome);
        });
    }

    [Theory]
    [InlineData("CancelButton", CodeChoiceWindow.Outcome.Cancelled)]
    [InlineData("CloseButton", CodeChoiceWindow.Outcome.Cancelled)]
    [InlineData("CopyAllButton", CodeChoiceWindow.Outcome.CopyAll)]
    public void Auswahlfenster_Eingabetaste_drueckt_den_Knopf_mit_dem_Fokus(string button, CodeChoiceWindow.Outcome expected)
    {
        UiSession.Run(async () =>
        {
            var window = new CodeChoiceWindow(Choice("eins", "zwei"), "kopiert", anchor: null);
            var choice = window.ChooseAsync();
            Assert.True(window.FindControl<Button>(button)!.Focus(NavigationMethod.Tab));
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            var (outcome, code) = await choice;
            Assert.Equal(expected, outcome);
            Assert.Null(code);
        });
    }

    [Fact]
    public void Auswahlfenster_Eingabetaste_in_der_Liste_nimmt_den_markierten_Code()
    {
        UiSession.Run(async () =>
        {
            var items = Choice("eins", "zwei", "drei");
            var window = new CodeChoiceWindow(items, "kopiert", anchor: null);
            var choice = window.ChooseAsync();
            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            var (outcome, code) = await choice;
            Assert.Equal(CodeChoiceWindow.Outcome.Chosen, outcome);
            Assert.Same(items[1].Code, code);
        });
    }

    private static List<CodeItem> Choice(params string[] texts) =>
        texts.Select((t, i) => new CodeItem(new DecodedCode { Text = t, Format = "QR_CODE" }, ScanSource.Bildschirm, DateTimeOffset.Now, null, i + 1)).ToList();

    [Fact]
    public void Kamera_mit_mehreren_Codes_im_Bild_fuehrt_keine_Aktion_aus_auch_wenn_nur_einer_neu_ist()
    {
        UiSession.Run(async () =>
        {
            using var state = Demo();
            state.UpdateSettings(s => s with { Sound = false, Actions = ResultActions.Kopieren });
            var page = new CameraPage(state);
            var window = new Window { Content = page, Width = 1000, Height = 700 };
            window.Show();
            try
            {
                DecodedCode Code(string text) => new() { Text = text, Format = "QR_CODE" };
                await page.OnDetectedAsync(0, [Code("A")], inPicture: 1);
                Assert.Equal(("A", ResultActions.Kopieren), (state.History.Entries[0].Text, state.History.Entries[0].ActionsDone));
                Assert.Equal("Kopiert", page.ResultDone.Text);

                await page.OnDetectedAsync(0, [Code("B")], inPicture: 2);
                Assert.Equal(("B", ResultActions.Keine), (state.History.Entries[0].Text, state.History.Entries[0].ActionsDone));
                Assert.StartsWith("Mehrere Codes im Bild", page.ResultDone.Text);
                Assert.Equal("B", Assert.Single(page.ResultList.ItemsSource!.Cast<CodeItem>()).Text);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Kamera_fuehrt_die_Aktionen_aus_sobald_ein_Code_allein_im_Bild_bleibt()
    {
        UiSession.Run(async () =>
        {
            using var state = Demo();
            state.UpdateSettings(s => s with { Sound = false, Actions = ResultActions.Kopieren });
            nint target = 0;
            var page = new CameraPage(state) { TypeTarget = () => target };
            var window = new Window { Content = page, Width = 1000, Height = 700 };
            window.Show();
            var (camera, time) = (new ManualFrameSource(), new ManualTimeProvider());
            IReadOnlyList<DecodedCode> picture = [];
            await using var loop = new ScanLoop(camera, _ => picture, 3000, time);
            page.Attach(loop, generation: 0);
            await loop.StartAsync();
            async Task Frame(int ms, params string[] codes)
            {
                time.Set(ms);
                picture = [.. codes.Select(c => new DecodedCode { Text = c, Format = "QR_CODE" })];
                camera.Push(CameraTestSupport.Marker(1));
                await CameraTestSupport.WithTimeout(loop.CurrentDecode, what: "Erkennung");
                await global::Lupe.UI.Ui.IdleAsync();
            }
            try
            {
                await Frame(0, "A", "B");
                Assert.Equal(["A", "B"], page.ResultList.ItemsSource!.Cast<CodeItem>().Select(i => i.Text));

                // Lupe vorn: Die Auswahl bleibt stehen
                for (int t = 200; t <= 2000; t += 200) await Frame(t, "A");
                Assert.Equal(2, page.ResultList.ItemsSource!.Cast<CodeItem>().Count());
                Assert.StartsWith("Mehrere Codes im Bild", page.ResultDone.Text);

                // Ein anderes Programm vorn: Der übrig gebliebene Code ist der gemeinte
                target = 42;
                for (int t = 2200; t <= 4000; t += 200) await Frame(t, "B");
                var row = Assert.Single(page.ResultList.ItemsSource!.Cast<CodeItem>());
                Assert.Equal(("B", "Kopiert"), (row.Text, page.ResultDone.Text));
                Assert.Same(state.History.Entries.First(e => e.Text == "B"), row.Entry);
                Assert.Equal(ResultActions.Kopieren, row.Entry!.ActionsDone);
                Assert.Equal(ResultActions.Keine, state.History.Entries.First(e => e.Text == "A").ActionsDone);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Verlauf_zeigt_und_sortiert_die_Eintraege()
    {
        UiSession.Run(() =>
        {
            using var state = Demo();
            var page = new HistoryPage(state);
            var window = new Window { Content = page, Width = 1000, Height = 700 };
            window.Show();
            try
            {
                page.OnShown();
                var rows = page.HistoryList.ItemsSource!.Cast<HistoryRow>().ToList();
                Assert.Equal(12, rows.Count);
                Assert.True(rows[0].Time > rows[^1].Time, "Neueste zuerst");
                Assert.Equal("12 Einträge", page.CountText.Text);

                // Klick auf „Zeit“: aufsteigend, zweiter Klick: absteigend
                page.SortTime.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                rows = page.HistoryList.ItemsSource!.Cast<HistoryRow>().ToList();
                Assert.True(rows[0].Time < rows[^1].Time);
                page.SortTime.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                rows = page.HistoryList.ItemsSource!.Cast<HistoryRow>().ToList();
                Assert.True(rows[0].Time > rows[^1].Time);

                // Auswahl füllt die Leiste unten
                page.HistoryList.SelectedIndex = 0;
                Assert.True(page.DetailBar.IsEnabled);
                Assert.Equal(rows[0].OneLine, page.DetailTitle.Text);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Theory]
    [InlineData("verlauf.xlsx", "PK")]
    [InlineData("VERLAUF.XLSX", "PK")]
    [InlineData("verlauf.csv", "\uFEFFZeit;Format;Quelle;Inhalt")]
    [InlineData("verlauf.txt", "\uFEFFZeit;Format;Quelle;Inhalt")] // wie bisher: CSV unter jedem anderen Namen
    public void Verlauf_exportieren_die_Endung_entscheidet_und_die_Meldung_nennt_die_Anzahl(string name, string start)
    {
        UiSession.Run(() =>
        {
            var folder = Directory.CreateTempSubdirectory("lupe-export-");
            try
            {
                using var state = Demo();
                var notices = new List<(NoticeKind, string)>();
                state.Notice += (kind, text) => notices.Add((kind, text));
                var page = new HistoryPage(state);
                var path = Path.Combine(folder.FullName, name);

                page.Export(path);
                Assert.StartsWith(start, Encoding.UTF8.GetString(File.ReadAllBytes(path)), StringComparison.Ordinal);
                Assert.Equal((NoticeKind.Success, $"12 Einträge exportiert: {path}"), Assert.Single(notices));

                foreach (var entry in state.History.Entries.Skip(1).ToList()) state.History.Remove(entry);
                page.Export(path);
                Assert.Equal((NoticeKind.Success, $"1 Eintrag exportiert: {path}"), notices[^1]);

                // Der Ordner ist eine Datei: Die Meldung sagt, was nicht ging
                page.Export(Path.Combine(path, name));
                Assert.Equal(NoticeKind.Error, notices[^1].Item1);
                Assert.StartsWith("Der Export ist fehlgeschlagen: Der Verlauf konnte nicht nach", notices[^1].Item2);
            }
            finally
            {
                folder.Delete(recursive: true);
            }
        });
    }

    [Fact]
    public void Verlauf_bleibt_bei_einer_zu_langsamen_Link_Regel_bedienbar()
    {
        UiSession.Run(() =>
        {
            using var state = Demo();
            // Lookahead: geht nur mit Backtracking, jeder Eintrag aus 64 „a“ und „!“ läuft ins Zeitlimit (100 ms)
            state.UpdateSettings(s => s with
            {
                LinkRules = [new LinkRule("^(?=a)(a+)+$", "https://example.com/?q="), new LinkRule("^a", "https://danach.example/?q=")],
            });
            state.History.Clear();
            void Add(string text) => state.History.Add(new HistoryEntry { Time = DateTimeOffset.Now, Text = text, Format = "QR_CODE", Source = ScanSource.Datei });
            Add("aaa");
            for (int i = 0; i < 100; i++) Add(new string('a', 64) + "!" + i);
            var page = new HistoryPage(state);

            var watch = System.Diagnostics.Stopwatch.StartNew();
            page.OnShown();
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(4), $"dauerte {watch.ElapsedMilliseconds} ms"); // vorher 100 × 100 ms

            // Der älteste Eintrag passt zur Regel. In der Liste ist sie übersprungen, beim Auswählen zählt sie
            var rows = page.HistoryList.ItemsSource!.Cast<HistoryRow>().ToList();
            Assert.Equal("aaa", rows[^1].Text);
            Assert.Equal("https://danach.example/?q=aaa", rows[^1].Link?.AbsoluteUri);
            page.HistoryList.SelectedItem = rows[^1];
            Assert.Equal("https://example.com/?q=aaa", rows[^1].Link?.AbsoluteUri);
            Assert.True(page.OpenLinkButton.IsEnabled);
        });
    }

    [Fact]
    public void Dunkles_Theme_nimmt_den_hellen_Akzent()
    {
        UiSession.Run(() =>
        {
            var app = Application.Current!;
            try
            {
                ThemeManager.Force(dark: true);
                Assert.True(app.TryGetResource("AccentFillColorDefaultBrush", app.ActualThemeVariant, out var dark));
                Assert.Equal(Color.Parse("#60CDFF"), ((ISolidColorBrush)dark!).Color);
                ThemeManager.Force(dark: false);
                Assert.True(app.TryGetResource("AccentFillColorDefaultBrush", app.ActualThemeVariant, out var light));
                Assert.Equal(Color.Parse("#0067C0"), ((ISolidColorBrush)light!).Color);
            }
            finally
            {
                ThemeManager.Force(dark: false);
            }
        });
    }

    [Theory]
    [InlineData(Key.A, 0x41)]
    [InlineData(Key.Q, 0x51)]
    [InlineData(Key.D7, 0x37)]
    [InlineData(Key.F5, 0x74)]
    [InlineData(Key.NumPad3, 0x63)]
    [InlineData(Key.OemPlus, 0xBB)]
    [InlineData(Key.PrintScreen, 0x2C)]
    public void Tasten_werden_zu_Windows_Tastencodes(Key key, int expected)
    {
        Assert.Equal(expected, VirtualKeys.From(key));
    }

    [Fact]
    public void Modifizierer_sind_keine_Kuerzeltasten()
    {
        Assert.True(VirtualKeys.IsModifier(Key.LeftCtrl));
        Assert.True(VirtualKeys.IsStandalone(Key.F12));
        Assert.False(VirtualKeys.IsStandalone(Key.Q));
        Assert.Null(VirtualKeys.From(Key.LeftShift));
    }
}
