// SPDX-License-Identifier: MIT
using Lupe.Core.Input;
using Lupe.Core.Model;
using Lupe.Core.Platform;
using Lupe.Core.Resources;

namespace Lupe.Services;

/// <summary>
/// Das angemeldete globale Tastenkürzel. Kann das Anmelden dauern (<see cref="IGlobalHotkeyProvider.RegistersSlowly"/>,
/// Wayland: Der Desktop fragt womöglich den Benutzer), läuft es im Hintergrund, und die Oberfläche bleibt bedienbar. Wird
/// inzwischen ein anderes Kürzel angemeldet oder keins mehr gebraucht, gilt das ältere nicht mehr: Es wird freigegeben,
/// sobald seine Anmeldung zurückkommt.
/// </summary>
/// <param name="post">Führt etwas auf dem Oberflächen-Thread aus. Auch die Methoden hier werden nur von dort aufgerufen.</param>
internal sealed class HotkeyRegistration(Action<Action> post) : IDisposable
{
    private IGlobalHotkey? _current;
    private bool _slow;
    /// <summary>Laufende Nummer der letzten An- oder Abmeldung; ein Ergebnis mit einer älteren ist überholt.</summary>
    private int _number;

    /// <summary>Ein Kürzel ist angemeldet (nicht: wird gerade angemeldet).</summary>
    public bool IsRegistered => _current is not null;

    /// <summary>Meldet <paramref name="hotkey"/> an und das vorige ab.</summary>
    /// <param name="pressed">Bei jedem Druck, auf einem Hintergrund-Thread.</param>
    /// <param name="status">
    /// Stand der Anmeldung: (true, null) angemeldet, (false, Grund) gescheitert, (false, null) läuft noch, dann folgt ein
    /// zweiter Aufruf – außer die Anmeldung wird vorher überholt.
    /// </param>
    public void Register(IGlobalHotkeyProvider provider, Hotkey hotkey, Action pressed, Action<bool, string?> status)
    {
        var previous = Take();
        int number = _number;
        _slow = provider.RegistersSlowly;
        if (!_slow)
        {
            // Windows und macOS melden auf dem Oberflächen-Thread an
            previous?.Dispose();
            Finish(number, TryRegister(provider, hotkey), pressed, status);
            return;
        }
        status(false, null);
        _ = Task.Run(() =>
        {
            previous?.Dispose();
            var result = TryRegister(provider, hotkey);
            post(() => Finish(number, result, pressed, status));
        });
    }

    /// <summary>Meldet das Kürzel ab; eine noch laufende Anmeldung gilt damit nicht mehr.</summary>
    public void Release() => Free(Take());

    /// <summary>Beim Beenden: abmelden und darauf warten.</summary>
    public void Dispose() => Take()?.Dispose();

    private IGlobalHotkey? Take()
    {
        _number++;
        var previous = _current;
        _current = null;
        return previous;
    }

    private void Free(IGlobalHotkey? hotkey)
    {
        if (hotkey is null) return;
        if (_slow) _ = Task.Run(hotkey.Dispose);
        else hotkey.Dispose();
    }

    private void Finish(int number, (IGlobalHotkey? Hotkey, string? Error) result, Action pressed, Action<bool, string?> status)
    {
        if (number != _number || result.Hotkey is null)
        {
            Free(result.Hotkey);
            if (number == _number) status(false, result.Error);
            return;
        }
        _current = result.Hotkey;
        _current.Pressed += (_, _) => pressed();
        status(true, null);
    }

    /// <summary>Das angemeldete Kürzel oder der Grund, warum es nicht ging.</summary>
    private static (IGlobalHotkey? Hotkey, string? Error) TryRegister(IGlobalHotkeyProvider provider, Hotkey hotkey)
    {
        try
        {
            var registered = provider.Register(hotkey);
            if (registered.IsRegistered) return (registered, null);
            var error = registered.Error ?? string.Format(Strings.App_Hotkey_Unavailable, Label(hotkey));
            registered.Dispose();
            return (null, error);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return (null, string.Format(Strings.App_Hotkey_RegisterFailed, Label(hotkey), ex.Message));
        }
    }

    /// <summary>Das Kürzel zum Anzeigen, z. B. „Win+Umschalt+Q“.</summary>
    public static string Label(Hotkey hotkey)
    {
        try { return HotkeyText.Format(hotkey); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return Strings.App_Hotkey_Fallback; }
    }
}
