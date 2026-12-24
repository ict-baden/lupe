// SPDX-License-Identifier: MIT
using Lupe.Core.Model;

namespace Lupe.Core.Camera;

/// <summary>
/// Wiederholungssperre („Freeze“) je Text + Format: Ein Code wird erst wieder gemeldet, wenn er die Sperrzeit lang
/// <b>nicht</b> gesehen wurde. Jede Sichtung – auch eine gesperrte – verlängert die Sperre (ab letzter Sichtung, nicht ab
/// erster). Nicht threadsicher; der Aufrufer sperrt.
/// </summary>
/// <remarks>
/// Codes, die mit anderen zusammen gemeldet wurden, merkt sich der Filter als aufgeschoben: Für sie lief noch keine Aktion
/// (es ist offen, welcher gemeint war). Bleibt davon einer allein im Bild, liefert <see cref="TakeLeftAlone"/> ihn noch
/// einmal – sonst sperrte ihn seine erste Meldung, solange er zu sehen ist.
/// </remarks>
internal sealed class RepeatFilter
{
    /// <summary>
    /// So lange muss ein aufgeschobener Code der einzige sein. Eine Sekunde, weil die Erkennung bei zwei Codes auf einem
    /// Etikett in manchem Bild nur einen findet und beim Wegnehmen einer zuletzt verschwindet – beides ist keine Wahl.
    /// </summary>
    internal static readonly TimeSpan AloneFor = TimeSpan.FromSeconds(1);

    private readonly TimeSpan _window;
    private readonly TimeProvider _time;
    private readonly Dictionary<(string Text, string Format), long> _lastSeen = [];
    private readonly HashSet<(string Text, string Format)> _postponed = [];
    // Der einzige Code in den letzten Bildern (null: mehrere), seit wann und zuletzt wann. Bilder ohne Code zählen nicht.
    private (string Text, string Format)? _alone;
    private long _aloneSince, _aloneLast;

    public RepeatFilter(TimeSpan window, TimeProvider time)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(window, TimeSpan.Zero);
        _window = window;
        _time = time;
    }

    /// <summary>Anzahl der gemerkten Codes (für Tests: alte Einträge werden aufgeräumt).</summary>
    public int Count => _lastSeen.Count;

    public void Clear()
    {
        _lastSeen.Clear();
        _postponed.Clear();
        _alone = null;
    }

    /// <summary>
    /// Die Codes eines Bildes, die gemeldet werden dürfen (Reihenfolge bleibt, Doppelte im selben Bild nur einmal).
    /// <paramref name="timestamp"/> ist der Zeitpunkt der Sichtung (<see cref="TimeProvider.GetTimestamp"/>).
    /// </summary>
    public IReadOnlyList<DecodedCode> Filter(IReadOnlyList<DecodedCode> codes, long timestamp)
    {
        Prune(timestamp);
        var fresh = new List<DecodedCode>(codes.Count);
        var inThisFrame = new HashSet<(string Text, string Format)>();
        foreach (var code in codes)
        {
            if (code is null) continue;
            var key = (code.Text ?? "", code.Format ?? "");
            if (!inThisFrame.Add(key)) continue;
            if (_lastSeen.TryGetValue(key, out long last) && IsWithinWindow(last, timestamp))
            {
                _lastSeen[key] = Math.Max(last, timestamp);
                continue;
            }
            _lastSeen[key] = timestamp;
            fresh.Add(code);
        }
        foreach (var code in fresh)
        {
            var key = (code.Text ?? "", code.Format ?? "");
            if (inThisFrame.Count > 1) _postponed.Add(key);
            else _postponed.Remove(key);
        }
        TrackAlone(inThisFrame, timestamp);
        return fresh;
    }

    /// <summary>
    /// Nach <see cref="Filter"/> mit demselben Bild: der aufgeschobene Code, der seit <see cref="AloneFor"/> als einziger zu
    /// sehen ist, sonst null. Jeder aufgeschobene Code kommt höchstens einmal.
    /// </summary>
    public DecodedCode? TakeLeftAlone(IReadOnlyList<DecodedCode> codes, long timestamp)
    {
        if (_alone is not { } key || !_postponed.Contains(key) || _time.GetElapsedTime(_aloneSince, timestamp) < AloneFor) return null;
        _postponed.Remove(key);
        return codes.First(c => c is not null && (c.Text ?? "", c.Format ?? "") == key);
    }

    private void TrackAlone(HashSet<(string Text, string Format)> inThisFrame, long timestamp)
    {
        if (inThisFrame.Count == 0) return;
        (string Text, string Format)? only = inThisFrame.Count == 1 ? inThisFrame.First() : null;
        // Auch nach einer Pause von vorn: Ein weggelegtes und wieder gezeigtes Etikett war dazwischen nicht zu sehen
        if (only is null || only != _alone || _time.GetElapsedTime(_aloneLast, timestamp) >= AloneFor) _aloneSince = timestamp;
        _alone = only;
        _aloneLast = timestamp;
    }

    private bool IsWithinWindow(long last, long now) => _time.GetElapsedTime(last, now) < _window;

    /// <summary>Codes vergessen, deren Sperre abgelaufen ist – hält das Wörterbuch klein.</summary>
    private void Prune(long now)
    {
        List<(string, string)>? expired = null;
        foreach (var (key, last) in _lastSeen)
            if (!IsWithinWindow(last, now)) (expired ??= []).Add(key);
        if (expired is null) return;
        foreach (var key in expired)
        {
            _lastSeen.Remove(key);
            _postponed.Remove(key);
        }
    }
}
