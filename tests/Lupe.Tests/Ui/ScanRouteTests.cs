// SPDX-License-Identifier: MIT
using Lupe.Core.Platform;
using Lupe.UI;

namespace Lupe.Tests.Ui;

/// <summary>Wohin ein Bildschirm-Scan tippt und welches Fenster danach den Fokus bekommt, je nach Auslöser und Fenster vorn.</summary>
public sealed class ScanRouteTests
{
    private const int Own = 7, Other = 42, Focused = (int)TypeTargets.FocusedWindow;

    private sealed class FakeActive(bool supported) : IActiveWindow
    {
        public bool IsSupported => supported;
        public nint Foreground() => 0;
        public bool IsOwnWindow(nint window) => window == Own;
        public Task<string?> ActivateAsync(nint window, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    [Theory]
    // Tastenkürzel: in das fremde Fenster tippen, aus Lupe heraus nicht
    [InlineData("Hotkey", true, Other, false, false, Other, Other)]
    [InlineData("Hotkey", true, Own, true, true, 0, 0)]
    [InlineData("Hotkey", true, 0, false, false, 0, 0)]
    [InlineData("External", true, Other, false, false, Other, Other)]
    // Knopf in Lupe
    [InlineData("Lupe", true, Own, true, true, 0, 0)]
    // Menü im Infobereich: Es ist schon weg und ein fremdes Fenster vorn – trotzdem nicht tippen, aber den Fokus zurückgeben
    [InlineData("Lupe", true, Other, false, true, 0, Other)]
    [InlineData("Lupe", true, 0, false, true, 0, 0)]
    // Wayland: Das System nennt das Fenster vorn nicht
    [InlineData("Hotkey", false, 0, false, false, Focused, 0)]
    [InlineData("Hotkey", false, 0, true, true, 0, 0)]
    [InlineData("External", false, 0, true, false, Focused, 0)]
    [InlineData("Lupe", false, 0, false, true, 0, 0)]
    public void Ziel_und_Rueckgabe(string origin, bool supported, int foreground, bool lupeActive, bool fromLupe, int typeTarget, int returnTo)
    {
        var route = ScanRoute.From(Enum.Parse<ScanOrigin>(origin), new FakeActive(supported), foreground, lupeActive);
        Assert.Equal(new ScanRoute(fromLupe, typeTarget, returnTo), route);
    }
}
