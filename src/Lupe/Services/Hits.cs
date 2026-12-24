// SPDX-License-Identifier: MIT
using Lupe.Core.Input;
using Lupe.Core.Model;
using Lupe.Core.Resources;

namespace Lupe.Services;

/// <summary>Was die Aktionen zu einem Code bewirkt haben – und was nicht ging (deutsch, für die Meldung).</summary>
internal sealed record ActionOutcome(ResultActions Done, IReadOnlyList<string> Problems)
{
    public static ActionOutcome None { get; } = new(ResultActions.Keine, []);

    /// <summary>„Kopiert · Eingetippt“ und Probleme, für Hinweise.</summary>
    public string Summary
    {
        get
        {
            var done = Labels.Actions(Done);
            var problems = string.Join(" ", Problems);
            return done.Length == 0 ? problems : problems.Length == 0 ? done : string.Format(Strings.App_Scan_ResultWithProblems, done, problems);
        }
    }
}

/// <summary>Ergebnis einer Meldung neuer Treffer.</summary>
internal sealed record HitReport(IReadOnlyList<DecodedCode> Codes, ActionOutcome Outcome, DateTimeOffset Time)
{
    /// <summary>Alle Codes im Bild, auch die nicht (noch einmal) gemeldeten; 0 = so viele wie <see cref="Codes"/>.</summary>
    public int InPicture { get; init; }

    /// <summary>Mehrere Codes im Bild: Die Aktionen warten auf die Auswahl des Benutzers.</summary>
    public bool NeedsChoice => Math.Max(Codes.Count, InPicture) > 1;

    /// <summary>
    /// Die Verlaufseinträge zu <see cref="Codes"/> (gleiche Reihenfolge, null = keiner). Sie gehören zu dieser Meldung – ein
    /// Treffer der Kamera, während die Auswahl eines Bildschirm-Scans offen ist, kommt ihnen so nicht in die Quere. Ein Array,
    /// weil <see cref="Hits.ChooseAsync"/> den Eintrag des gewählten Codes durch den ergänzten ersetzt.
    /// </summary>
    public HistoryEntry?[] Entries { get; init; } = [];

    /// <summary>Der Verlaufseintrag zum Code an Stelle <paramref name="index"/>, sonst null.</summary>
    public HistoryEntry? EntryAt(int index) => index >= 0 && index < Entries.Length ? Entries[index] : null;
}

/// <summary>
/// Die Treffer-Pipeline: Ton, Verlauf und Aktionen laut Einstellungen (Kopieren, Eintippen, Link öffnen).
/// Bei mehreren Codes in einem Bild kommen alle in den Verlauf, die Aktionen laufen erst für den gewählten.
/// </summary>
internal sealed class Hits(AppState state)
{
    /// <summary>Tippt in ein Fenster (Ziel, Text, Taste danach, Zeichenpause); Fehlermeldung oder null. Tests setzen hier eine Attrappe ein.</summary>
    internal Func<nint, string, string, int, Task<string?>> TypeInto { get; init; } = Typing.TypeIntoAsync;

    /// <summary>Spielt den Ton zu einem Treffer; Tests setzen hier eine Attrappe ein.</summary>
    internal Action<HitSound> PlaySound { get; init; } = Beep.Play;

    private const int MaxPostponed = 50;

    /// <summary>
    /// Codes der Kamera, für die noch keine Aktion lief, weil mehrere im Bild waren (neueste zuerst), mit der Zeit ihres
    /// Verlaufseintrags – unter ihr findet <see cref="ReportLeftAloneAsync"/> ihn wieder, auch wenn er inzwischen ergänzt wurde.
    /// </summary>
    private readonly List<(string Text, string Format, DateTimeOffset Time)> _postponed = [];

    /// <summary>
    /// Aktionen, die für eine Quelle gelten. Eintippen beim Bildschirm-Scan (in das Fenster von vorher) und bei der Kamera
    /// (wie ein Handscanner in das Programm vorn); bei Datei und Zwischenablage nicht – dort ist Lupe selbst vorn.
    /// </summary>
    public ResultActions ActionsFor(ScanSource source) => source switch
    {
        ScanSource.Bildschirm => state.Settings.ScreenActions,
        // Wie ein Handscanner: tippt in das Programm, das gerade vorn ist
        ScanSource.Kamera => state.Settings.Actions,
        // Datei und Zwischenablage holt man in Lupe selbst – das Ziel wäre Lupe
        _ => state.Settings.Actions & ~ResultActions.Eintippen,
    };

    /// <summary>
    /// Neue Treffer: Ton, Verlauf und – bei genau einem Code – die Aktionen. <paramref name="typeTarget"/> ist das
    /// Fenster, in das „Eintippen“ schreibt (0 = keins).
    /// </summary>
    /// <param name="inPicture">
    /// Kamera: alle Codes im Bild. Ist nur einer davon neu, laufen die Aktionen trotzdem nicht (0 = so viele wie gemeldet).
    /// </param>
    public async Task<HitReport> ReportAsync(IReadOnlyList<DecodedCode> codes, ScanSource source, nint typeTarget = 0, int inPicture = 0)
    {
        var time = DateTimeOffset.Now;
        if (codes.Count == 0) return new HitReport(codes, ActionOutcome.None, time);
        // Mehrere Codes vor der Kamera: Es passiert noch nichts. Mit „Eintippen“ schaut man auf das andere Programm und nicht auf
        // Lupe – der gewohnte Piep hieße dort „getippt“
        bool postponed = source == ScanSource.Kamera && Math.Max(codes.Count, inPicture) > 1;
        Sound(postponed ? HitSound.Several : HitSound.Hit);

        if (codes.Count == 1 && inPicture <= 1)
        {
            var outcome = await RunActionsAsync(codes[0], source, typeTarget);
            var single = AddHistory(codes[0], source, time, outcome.Done);
            return new HitReport(codes, outcome, time) { Entries = [single] };
        }

        var entries = codes.Select(code => AddHistory(code, source, time, ResultActions.Keine)).ToArray();
        if (postponed)
        {
            foreach (var code in codes)
            {
                _postponed.RemoveAll(p => p.Text == code.Text && p.Format == code.Format);
                _postponed.Insert(0, (code.Text, code.Format, time));
            }
            if (_postponed.Count > MaxPostponed) _postponed.RemoveRange(MaxPostponed, _postponed.Count - MaxPostponed);
        }
        return new HitReport(codes, ActionOutcome.None, time) { Entries = entries, InPicture = inPicture };
    }

    /// <summary>
    /// Kamera: Von mehreren Codes ist dieser allein im Bild geblieben – Ton und Aktionen nachholen und im Verlaufseintrag von
    /// vorhin vermerken, ohne einen zweiten anzulegen. null, wenn es nichts zu tun gibt: keine Aktion eingestellt, oder Lupe ist
    /// selbst vorn (<paramref name="typeTarget"/> 0) – dort stehen die Codes zur Auswahl, und die soll bleiben.
    /// </summary>
    public async Task<HitReport?> ReportLeftAloneAsync(DecodedCode code, nint typeTarget)
    {
        if (typeTarget == 0 || state.Strict || ActionsFor(ScanSource.Kamera) == ResultActions.Keine) return null;
        int index = _postponed.FindIndex(p => p.Text == code.Text && p.Format == code.Format);
        if (index < 0) return null;
        var time = _postponed[index].Time;
        _postponed.RemoveAt(index);

        Sound(HitSound.Hit);
        var outcome = await RunActionsAsync(code, ScanSource.Kamera, typeTarget);
        // Nicht mehr im Verlauf (gelöscht): dann gibt es nichts nachzutragen
        var entry = state.History.Entries.FirstOrDefault(e => e.Time == time && e.Source == ScanSource.Kamera && e.Text == code.Text && e.Format == code.Format);
        if (entry is not null) entry = Record(entry, outcome.Done) ?? entry;
        return new HitReport([code], outcome, time) { Entries = [entry] };
    }

    private void Sound(HitSound sound)
    {
        if (state.Settings.Sound && !state.Strict) PlaySound(sound);
    }

    /// <summary>Aus den Codes einer Meldung gewählt: Aktionen ausführen und den Verlaufseintrag des gewählten ergänzen.</summary>
    public async Task<ActionOutcome> ChooseAsync(HitReport report, DecodedCode code, ScanSource source, nint typeTarget = 0)
    {
        var outcome = await RunActionsAsync(code, source, typeTarget);
        // Dieselbe Instanz wie in der Meldung (Auswahlfenster) – wertgleich nur als Notbehelf
        int index = report.Codes.Select((c, i) => ReferenceEquals(c, code) ? i : -1).FirstOrDefault(i => i >= 0, -1);
        if (index < 0) index = report.Codes.Select((c, i) => c == code ? i : -1).FirstOrDefault(i => i >= 0, -1);
        if (report.EntryAt(index) is { } entry && Record(entry, outcome.Done) is { } updated) report.Entries[index] = updated;
        return outcome;
    }

    /// <summary>
    /// Eine Aktion aus einer Ergebniszeile (Knopf „Kopieren“ oder „Link öffnen“ auf den Seiten Kamera, Bildschirm und
    /// Datei, im Hinweis nach dem Bildschirm-Scan) im Verlaufseintrag des Codes vermerken.
    /// </summary>
    public void Record(CodeItem item, ResultActions done)
    {
        if (item.Entry is { } entry && Record(entry, done) is { } updated) item.Entry = updated;
    }

    /// <summary>Ergänzt <see cref="HistoryEntry.ActionsDone"/> an Ort und Stelle; der neue Eintrag, oder null, wenn nichts zu tun war.</summary>
    private HistoryEntry? Record(HistoryEntry entry, ResultActions done)
    {
        if (done == ResultActions.Keine || (entry.ActionsDone & done) == done) return null;
        var updated = entry with { ActionsDone = entry.ActionsDone | done };
        try
        {
            // Nicht mehr im Verlauf (gelöscht, über das Limit gefallen): dann gibt es nichts nachzutragen
            return state.History.Replace(entry, updated) ? updated : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            state.Report(NoticeKind.Warning, string.Format(Strings.App_Hits_HistoryError, ex.Message));
            return null;
        }
    }

    /// <summary>Die Aktionen laut Einstellungen für einen Code. Reihenfolge: kopieren, tippen, zuletzt der Browser (er nimmt den Fokus).</summary>
    public async Task<ActionOutcome> RunActionsAsync(DecodedCode code, ScanSource source, nint typeTarget)
    {
        if (state.Strict) return ActionOutcome.None;
        var wanted = ActionsFor(source);
        var done = ResultActions.Keine;
        var problems = new List<string>();

        if (wanted.HasFlag(ResultActions.Kopieren))
        {
            if (await Shell.CopyAsync(code.Text) is { } error) problems.Add(error);
            else done |= ResultActions.Kopieren;
        }
        if (wanted.HasFlag(ResultActions.Eintippen))
        {
            if (typeTarget == 0) problems.Add(source == ScanSource.Kamera
                ? Strings.App_Hits_NotTypedLupeActive
                : Strings.App_Hits_NotTypedFromLupe);
            else
            {
                // Zeilenumbrüche im Code als Leerzeichen, bei jeder Quelle: Ein Code vor der Kamera oder auf einer Webseite im
                // Bildschirm-Scan soll im Programm vorn kein Enter drücken können (etwa Befehle in ein Terminal).
                var text = KeyboardTyper.ReplaceGroupSeparator(KeyboardTyper.WithoutLineBreaks(code.Text), state.Settings.TypeGroupSeparator);
                if (await TypeInto(typeTarget, text, state.Settings.TypeSuffix, state.Settings.TypeDelayMs) is { } error) problems.Add(error);
                else
                {
                    done |= ResultActions.Eintippen;
                    // Getippt, aber nicht alles: Ohne Trennzeichen stehen zwei GS1-Felder ohne Grenze hintereinander
                    if (text.Contains(KeyboardTyper.GroupSeparator)) problems.Add(Strings.App_Hits_SeparatorNotTyped);
                    else if (KeyboardTyper.DropsCharacters(text)) problems.Add(Strings.App_Hits_ControlNotTyped);
                }
            }
        }
        if (wanted.HasFlag(ResultActions.LinkOeffnen) && state.LinkFor(code.Text) is { } link)
        {
            if (Shell.OpenLink(link) is { } error) problems.Add(error);
            else done |= ResultActions.LinkOeffnen;
        }
        return new ActionOutcome(done, problems);
    }

    /// <summary>Alle Codes zeilenweise kopieren. Fehlermeldung oder null.</summary>
    public Task<string?> CopyAllAsync(IEnumerable<DecodedCode> codes) => Shell.CopyAsync(string.Join(Environment.NewLine, codes.Select(c => c.Text)));

    /// <summary>Alle Codes einer Ergebnisliste zeilenweise kopieren und das in ihren Verlaufseinträgen vermerken. Fehlermeldung oder null.</summary>
    public async Task<string?> CopyAllAsync(IReadOnlyList<CodeItem> items)
    {
        var error = await CopyAllAsync(items.Select(i => i.Code));
        if (error is null) foreach (var item in items) Record(item, ResultActions.Kopieren);
        return error;
    }

    /// <summary>Alle Codes einer Meldung zeilenweise kopieren (Auswahlfenster) und das im Verlauf vermerken. Fehlermeldung oder null.</summary>
    public async Task<string?> CopyAllAsync(HitReport report)
    {
        var error = await CopyAllAsync(report.Codes);
        if (error is null)
            for (int i = 0; i < report.Entries.Length; i++)
                if (report.Entries[i] is { } entry && Record(entry, ResultActions.Kopieren) is { } updated) report.Entries[i] = updated;
        return error;
    }

    private HistoryEntry? AddHistory(DecodedCode code, ScanSource source, DateTimeOffset time, ResultActions done)
    {
        var entry = new HistoryEntry { Time = time, Text = code.Text, Format = code.Format, Source = source, ActionsDone = done };
        try { state.History.Add(entry); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            state.Report(NoticeKind.Warning, string.Format(Strings.App_Hits_HistoryError, ex.Message));
            return null;
        }
        return entry;
    }
}

/// <summary>Ein Code für Listen und Ergebnisleisten (Kamera, Bildschirm, Datei, Auswahl).</summary>
public sealed class CodeItem
{
    internal CodeItem(DecodedCode code, ScanSource source, DateTimeOffset time, Uri? link, int number = 0, HistoryEntry? entry = null)
    {
        Code = code;
        Source = source;
        Time = time;
        Link = link;
        Number = number;
        Entry = entry;
    }

    public DecodedCode Code { get; }

    /// <summary>
    /// Der Verlaufseintrag dieses Treffers (null: keiner, z. B. weil er sich nicht anlegen ließ). Kopieren oder Link öffnen aus
    /// der Zeile wird darin vermerkt; danach zeigt die Eigenschaft auf den ergänzten Eintrag.
    /// </summary>
    internal HistoryEntry? Entry { get; set; }
    public ScanSource Source { get; }
    public DateTimeOffset Time { get; }
    public Uri? Link { get; }
    /// <summary>Nummer der Markierung im Bild (1, 2, …), 0 = keine.</summary>
    public int Number { get; }

    public string Text => Code.Text;
    public string Format => Code.Format;
    public string FormatLabel => Labels.Format(Code.Format);
    public string OneLine => Labels.OneLine(Code.Text);
    public bool HasLink => Link is not null;
    public string LinkText => Link?.AbsoluteUri ?? "";
    public string NumberText => Number > 0 ? Number.ToString(System.Globalization.CultureInfo.CurrentCulture) : "";
    public string TimeText => Labels.ShortTime(Time, DateTimeOffset.Now);
    public string SourceLabel => Labels.Source(Source);
    public string ToolTipText => Link is null ? Code.Text : $"{Code.Text}\n→ {Link.AbsoluteUri}";
}
