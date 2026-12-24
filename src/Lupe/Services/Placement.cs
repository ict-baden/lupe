// SPDX-License-Identifier: MIT
using Lupe.Core.Screen;

namespace Lupe.Services;

/// <summary>Fensterlage in physischen Bildschirmpixeln – auch auf Monitoren links von oder über dem Hauptmonitor (negative Koordinaten).</summary>
internal static class Placement
{
    /// <summary>
    /// Punkt und Monitor aus den Pixeln des Standbilds in die Koordinaten der Fenster. Verschieden sind sie nur unter Wayland
    /// mit skaliertem Bildschirm (<paramref name="scaledPhoto"/>): Das Foto des Portals ist dort feiner als XWayland, in dessen
    /// Pixeln Lupe seine Fenster setzt, und <see cref="MonitorArea.Scale"/> ist das Verhältnis. Die Skalierung danach ist 0 =
    /// unbekannt: Das Fenster nimmt seine eigene.
    /// </summary>
    public static ((int X, int Y) Point, MonitorArea? Monitor) ToWindows((int X, int Y) point, MonitorArea? monitor, bool scaledPhoto)
    {
        if (!scaledPhoto || monitor is not { Scale: > 0 and var scale }) return (point, monitor);
        int S(int value) => (int)Math.Round(value / scale);
        PixelRect R(PixelRect r) => new(S(r.X), S(r.Y), S(r.Width), S(r.Height));
        return ((S(point.X), S(point.Y)), monitor with { Bounds = R(monitor.Bounds), WorkArea = R(monitor.WorkArea), Scale = 0 });
    }

    /// <summary>
    /// Linke obere Ecke für ein Fenster von <paramref name="width"/> × <paramref name="height"/> Pixeln, mittig auf
    /// (<paramref name="x"/>, <paramref name="y"/>) und ganz auf der Arbeitsfläche. Ist das Fenster größer als die
    /// Fläche, bleibt die linke obere Ecke sichtbar (dort sitzen Titel und Nummer 1).
    /// </summary>
    public static (int X, int Y) CenterOn(int x, int y, int width, int height, PixelRect workArea)
    {
        int left = x - width / 2, top = y - height / 2;
        left = Math.Max(workArea.X, Math.Min(left, workArea.X + workArea.Width - width));
        top = Math.Max(workArea.Y, Math.Min(top, workArea.Y + workArea.Height - height));
        return (left, top);
    }
}
