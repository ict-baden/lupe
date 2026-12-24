// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Lupe.Core.Model;
using Lupe.Core.Screen;
using Lupe.Services;
using Lupe.UI;
using PixelRect = Lupe.Core.Screen.PixelRect;

namespace Lupe.Tests.Ui;

/// <summary>Auswahl-Overlay des Bildschirm-Scans: Bedienung per Tastatur, Maßstab und Lage der Fenster, wenn Foto und Fenster verschiedene Pixel haben.</summary>
public sealed class OverlayTests
{
    private static readonly MonitorArea Left = new(new PixelRect(0, 0, 400, 300), new PixelRect(0, 0, 400, 300), 1, true, "links");
    private static readonly MonitorArea Right = new(new PixelRect(400, 0, 320, 200), new PixelRect(400, 0, 320, 200), 1, false, "rechts");

    /// <summary>Overlay über zwei Monitore öffnen, <paramref name="act"/> bedient die Fenster (links = Hauptmonitor, rechts).</summary>
    private static PixelRect? Select(Action<OverlayWindow, OverlayWindow> act, bool keyHeld = false)
    {
        PixelRect? result = null;
        UiSession.Run(async () =>
        {
            var desktop = new PixelImage(720, 300, new byte[720 * 300 * 4]);
            var overlay = new SelectionOverlay(desktop, new PixelRect(0, 0, 720, 300), [Left, Right], () => keyHeld);
            var selection = overlay.SelectAsync();
            act(overlay.Windows[0], overlay.Windows[1]);
            Assert.True(selection.IsCompleted, "Die Auswahl ist noch offen.");
            result = await selection;
        });
        return result;
    }

    [Theory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.NumPadEnter)]
    [InlineData(PhysicalKey.Space)]
    public void Eingabe_und_Leertaste_nehmen_den_Hauptmonitor(PhysicalKey key)
    {
        Assert.Equal(Left.Bounds, Select((left, _) => Tap(left, key)));
    }

    private static void Tap(OverlayWindow window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
    }

    /// <summary>
    /// Schlösse sich die Auswahl schon beim Drücken, träfen die Wiederholungen einer länger gehaltenen Taste das nächste
    /// Fenster – die Auswahl unter mehreren Codes nähme dann ungefragt den ersten.
    /// </summary>
    [Theory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Space)]
    public void Gehaltene_Taste_laesst_die_Auswahl_offen_bis_zum_Loslassen(PhysicalKey key)
    {
        Assert.Equal(Left.Bounds, Select((left, right) =>
        {
            for (int i = 0; i < 20; i++) left.KeyPressQwerty(key, RawInputModifiers.None); // Tastenwiederholung
            Assert.True(left.IsVisible && right.IsVisible, "Die Auswahl schließt sich, solange die Taste gedrückt ist.");
            left.KeyReleaseQwerty(key, RawInputModifiers.None);
        }));
    }

    [Fact]
    public void Eingabetaste_nimmt_den_Monitor_unter_dem_Mauszeiger_wie_ein_Klick()
    {
        Assert.Equal(Right.Bounds, Select((left, right) =>
        {
            left.MouseMove(new Point(20, 20));
            right.MouseMove(new Point(20, 20));
            Tap(left, PhysicalKey.Enter); // den Fokus hat weiter der Hauptmonitor
        }));
    }

    [Fact]
    public void Noch_vom_Knopf_gedrueckte_Eingabetaste_waehlt_erst_beim_naechsten_Druck()
    {
        Assert.Equal(Left.Bounds, Select((left, _) =>
        {
            left.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); // Tastenwiederholung
            Assert.True(left.IsVisible, "Die Wiederholung hat schon gewählt.");
            left.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.True(left.IsVisible, "Schon das Loslassen hat gewählt.");
            Tap(left, PhysicalKey.Enter);
        }, keyHeld: true));
    }

    [Fact]
    public void Eingabetaste_waehrend_des_Ziehens_zaehlt_nicht()
    {
        Assert.Equal(new PixelRect(20, 30, 100, 50), Select((left, _) =>
        {
            left.MouseDown(new Point(20, 30), MouseButton.Left);
            left.MouseMove(new Point(120, 80), RawInputModifiers.LeftMouseButton);
            Tap(left, PhysicalKey.Enter);
            left.MouseUp(new Point(120, 80), MouseButton.Left);
        }));
    }

    [Fact]
    public void Esc_bricht_ab()
    {
        Assert.Null(Select((left, _) => left.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None)));
    }

    // Wayland mit 200 %: Das Portal-Foto hat 3840×2160 je Bildschirm, XWayland 1920×1080
    private static readonly MonitorArea Second =
        new(new PixelRect(3840, 0, 3840, 2160), new PixelRect(3840, 0, 3840, 2080), 2, false, "2");

    [Theory]
    [InlineData(2, 1, 2)]   // Foto feiner als XWayland (GNOME): 3840 / 2 = 1920 Punkte, das Foto füllt das Fenster
    [InlineData(1, 2, 2)]   // XWayland mit echten Pixeln (KDE): Foto gleich groß, die Skalierung steckt im Fenster
    [InlineData(1, 1, 1)]
    public void Foto_fuellt_unter_Wayland_das_Fenster(double photoScale, double renderScaling, double expected)
    {
        Assert.Equal(expected, OverlayWindow.PixelScale(macOS: false, fullScreen: true, Second with { Scale = photoScale }, renderScaling));
    }

    [Fact]
    public void Vollbild_landet_unter_Wayland_auf_seinem_Monitor()
    {
        Assert.Equal((1920, 0), OverlayWindow.WindowPosition(macOS: false, fullScreen: true, Second));
    }

    [Fact]
    public void Auswahlfenster_und_Hinweis_bekommen_unter_Wayland_Fensterkoordinaten()
    {
        var (point, monitor) = Placement.ToWindows((5000, 1000), Second, scaledPhoto: true);
        Assert.Equal((2500, 500), point);
        Assert.Equal(new PixelRect(1920, 0, 1920, 1080), monitor!.Bounds);
        Assert.Equal(new PixelRect(1920, 0, 1920, 1040), monitor.WorkArea);
        Assert.Equal(0, monitor.Scale); // unbekannt: Das Fenster nimmt seine eigene Skalierung

        // Alle anderen Systeme: unverändert
        Assert.Equal(((5000, 1000), Second), Placement.ToWindows((5000, 1000), Second, scaledPhoto: false));
        Assert.Equal(((5, 6), (MonitorArea?)null), Placement.ToWindows((5, 6), null, scaledPhoto: true));
    }
}
