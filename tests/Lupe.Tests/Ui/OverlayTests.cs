// SPDX-License-Identifier: MIT
using Lupe.Core.Screen;
using Lupe.Services;
using Lupe.UI;

namespace Lupe.Tests.Ui;

/// <summary>Auswahl-Overlay des Bildschirm-Scans: Maßstab und Lage der Fenster, wenn Foto und Fenster verschiedene Pixel haben.</summary>
public sealed class OverlayTests
{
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
