// SPDX-License-Identifier: MIT
using Lupe.Core.Decoding;
using Lupe.Core.Input;
using Lupe.Core.Model;
using Lupe.Core.Platform;
using Lupe.Core.Screen;
using Lupe.Core.Settings;
using Lupe.Platform.Linux;
using Lupe.Platform.Linux.Camera;
using Lupe.Platform.Linux.Imaging;
using Lupe.Platform.Linux.Input;
using Lupe.Platform.Linux.Native;
using Lupe.Platform.Linux.Screen;
using Lupe.Tests.TestSupport;
using SkiaSharp;

namespace Lupe.Tests.Platform;

/// <summary>Die reine Logik der Linux-Anbindung (Bildumwandlung, Keysyms, Pfade, .desktop) – läuft auf jedem System.</summary>
public sealed class LinuxLogicTests
{
    // ---------- Kamerabilder ----------

    private static (byte B, byte G, byte R, byte A) Pixel(PixelImage image, int x, int y)
    {
        int o = y * image.Stride + x * 4;
        return (image.Bgra[o], image.Bgra[o + 1], image.Bgra[o + 2], image.Bgra[o + 3]);
    }

    private static void Near(int expected, int actual, int tolerance = 3) =>
        Assert.InRange(actual, expected - tolerance, expected + tolerance);

    [Fact]
    public void Yuyv_wird_nach_BT601_umgerechnet()
    {
        // 4×1: Weiß, Schwarz | Rot, Rot (Y, U, Y, V)
        byte[] yuyv = [235, 128, 16, 128, 81, 90, 81, 240];
        var image = FrameConversion.ToBgra(RawFormat.Yuyv, 4, 1, yuyv)!;

        Assert.Equal((4, 1), (image.Width, image.Height));
        Assert.Equal((255, 255, 255, 255), Pixel(image, 0, 0));
        Assert.Equal((0, 0, 0, 255), Pixel(image, 1, 0));
        var red = Pixel(image, 2, 0);
        Near(0, red.B);
        Near(0, red.G);
        Near(255, red.R);
        Assert.Equal(red, Pixel(image, 3, 0));
    }

    [Fact]
    public void Uyvy_hat_die_Bytes_in_anderer_Reihenfolge()
    {
        byte[] uyvy = [128, 235, 128, 16]; // U, Y0, V, Y1
        var image = FrameConversion.ToBgra(RawFormat.Uyvy, 2, 1, uyvy)!;
        Assert.Equal((255, 255, 255, 255), Pixel(image, 0, 0));
        Assert.Equal((0, 0, 0, 255), Pixel(image, 1, 0));
    }

    [Fact]
    public void Yuyv_mit_ungerader_Breite_und_BMP_Kopf_von_FlashCap()
    {
        // 3×2 Pixel → 2 Paare je Zeile; davor ein 54-Byte-BMP-Kopf wie ihn FlashCap ohne Umwandlung voranstellt
        var header = new byte[54];
        header[0] = (byte)'B';
        header[1] = (byte)'M';
        BitConverter.GetBytes(54).CopyTo(header, 10);
        BitConverter.GetBytes(-2).CopyTo(header, 22);
        byte[] pixels = [235, 128, 235, 128, 235, 128, 0, 128, 16, 128, 16, 128, 16, 128, 0, 128];
        var image = FrameConversion.ToBgra(RawFormat.Yuyv, 3, 2, [.. header, .. pixels])!;

        Assert.Equal((255, 255, 255, 255), Pixel(image, 2, 0));
        Assert.Equal((0, 0, 0, 255), Pixel(image, 0, 1));
    }

    [Fact]
    public void Nv12_Ebene_fuer_Helligkeit_und_Farbe()
    {
        // 2×2 Rot: Y-Ebene, dann UV verschachtelt (eine Zeile, ein Paar)
        byte[] nv12 = [81, 81, 81, 81, 90, 240];
        var image = FrameConversion.ToBgra(RawFormat.Nv12, 2, 2, nv12)!;
        var p = Pixel(image, 1, 1);
        Near(255, p.R);
        Near(0, p.G);
        Near(0, p.B);
    }

    [Fact]
    public void Rgb24_von_unten_nach_oben_laut_BMP_Kopf()
    {
        var header = new byte[54];
        header[0] = (byte)'B';
        header[1] = (byte)'M';
        BitConverter.GetBytes(54).CopyTo(header, 10);
        BitConverter.GetBytes(2).CopyTo(header, 22); // positive Höhe = unterste Zeile zuerst
        // 1×2, Zeilen auf 4 Byte aufgefüllt: erst Blau (unten), dann Rot (oben)
        byte[] pixels = [255, 0, 0, 0, 0, 0, 255, 0];
        var image = FrameConversion.ToBgra(RawFormat.Rgb24, 1, 2, [.. header, .. pixels])!;
        Assert.Equal((0, 0, 255, 255), Pixel(image, 0, 0));
        Assert.Equal((255, 0, 0, 255), Pixel(image, 0, 1));
    }

    [Fact]
    public void Zu_kurze_Daten_ergeben_kein_Bild()
    {
        Assert.Null(FrameConversion.ToBgra(RawFormat.Yuyv, 640, 480, new byte[100]));
        Assert.Null(FrameConversion.ToBgra(RawFormat.Nv12, 4, 4, new byte[10]));
        Assert.Null(FrameConversion.ToBgra(RawFormat.Mjpeg, 0, 0, [1, 2, 3, 4]));
        Assert.Null(FrameConversion.ToBgra(RawFormat.Mjpeg, 0, 0, [0xFF, 0xD8, 0xFF, 0x00, 1, 2]));
    }

    [Fact]
    public void Mjpeg_wird_ueber_SkiaSharp_dekodiert()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(32, 16, SKColorType.Bgra8888, SKAlphaType.Opaque));
        bitmap.Erase(new SKColor(0, 0, 255));
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 95);
        var image = FrameConversion.ToBgra(RawFormat.Mjpeg, 0, 0, data.ToArray())!;

        Assert.Equal((32, 16), (image.Width, image.Height));
        var p = Pixel(image, 10, 8);
        Near(255, p.B, 6);
        Near(0, p.R, 6);
        Assert.Equal(255, p.A);
    }

    [Theory]
    [InlineData(FlashCap.PixelFormats.YUYV, "YUY2", "Yuyv")]
    [InlineData(FlashCap.PixelFormats.JPEG, "MJPG", "Mjpeg")]
    [InlineData(FlashCap.PixelFormats.NV12, "NV12", "Nv12")]
    [InlineData(FlashCap.PixelFormats.PNG, "PNG", "Unknown")]
    public void Kameraformate_werden_zugeordnet(FlashCap.PixelFormats format, string subtype, string raw)
    {
        Assert.Equal(subtype, LinuxCameraProvider.SubtypeOf(format));
        Assert.Equal(raw, LinuxCameraProvider.RawFormatOf(format).ToString());
    }

    [Theory]
    [InlineData("FlashCap: Couldn't open video device: DevicePath=/dev/video0, Code=13", "Gruppe „video“")]
    [InlineData("FlashCap: Couldn't start: Code=16", "anderen Programm")]
    [InlineData("FlashCap: Couldn't open video device: DevicePath=/dev/video3, Code=2", "nicht angeschlossen")]
    [InlineData("irgendwas", "ließ sich nicht starten")]
    public void Kamerafehler_werden_deutsch_beschrieben(string message, string expected)
    {
        Assert.Contains(expected, FlashCapFrameSource.Describe(new ArgumentException(message), "USB-Kamera"));
    }

    [Fact]
    public async Task Ohne_Kamera_leere_Liste_und_Start_meldet_nicht_angeschlossen()
    {
        // Testrechner und Container haben keine Webcam (unter Windows/macOS listet die Linux-Anbindung ohnehin nichts)
        var provider = new LinuxCameraProvider();
        var cameras = await provider.ListAsync();
        if (cameras.Count > 0) return; // echte Kamera vorhanden: dieser Test ist nur für den Fall ohne

        await using var source = provider.Open(new Lupe.Core.Camera.CameraInfo("/dev/video97", "Gibt es nicht"));
        string? failure = null;
        source.Failed += (_, message) => failure = message;
        await source.StartAsync();
        Assert.Equal("Die Kamera „Gibt es nicht“ ist nicht angeschlossen.", failure);
        await source.StopAsync();
    }

    // ---------- Keysyms ----------

    [Theory]
    [InlineData('a', 0x61u)]
    [InlineData('Z', 0x5Au)]
    [InlineData('ä', 0xE4u)]
    [InlineData('ß', 0xDFu)]
    [InlineData('€', 0x20ACu)]
    [InlineData('Ł', 0x1000141u)]
    [InlineData((char)0x2028, 0x1002028u)]
    public void Zeichen_zu_Keysym(char c, uint keysym) => Assert.Equal(keysym, Keysyms.FromCodePoint(c));

    [Fact]
    public void Emoji_ausserhalb_der_BMP()
    {
        int cp = Keysyms.JoinSurrogates('\uD83D', '\uDE00');
        Assert.Equal(0x1F600, cp);
        Assert.Equal(0x0101F600u, Keysyms.FromCodePoint(cp));
        Assert.Equal(Keysyms.NoSymbol, Keysyms.FromCodePoint(0xD800)); // halbes Surrogat
    }

    [Theory]
    [InlineData(0x61u, 'a')]
    [InlineData(0xFCu, 'ü')]
    [InlineData(0xFE52u, '^')]   // dead_circumflex (deutsches Layout, Taste links der 1)
    [InlineData(0xFE51u, '´')]   // dead_acute
    [InlineData(0x20ACu, '€')]
    [InlineData(0x1B3u, 'ł')]
    [InlineData(0x1000141u, 'Ł')]
    public void Keysym_zu_Zeichen(uint keysym, char c) => Assert.Equal(c, Keysyms.ToChar(keysym));

    [Fact]
    public void Steuertasten_haben_kein_Zeichen()
    {
        Assert.Null(Keysyms.ToChar(Keysyms.ShiftL));
        Assert.Null(Keysyms.ToChar(0xFFBE)); // F1
    }

    [Theory]
    [InlineData(0x51, 0x71u)]                // Q → q
    [InlineData(0x31, 0x31u)]                // 1
    [InlineData(0x70, 0xFFBEu)]              // F1
    [InlineData(0x87, 0xFFD5u)]              // F24
    [InlineData(0x0D, Keysyms.Return)]
    [InlineData(0x09, Keysyms.Tab)]
    [InlineData(0xA0, Keysyms.ShiftL)]
    [InlineData(0xA5, Keysyms.AltR)]
    [InlineData(0x5B, Keysyms.SuperL)]
    [InlineData(0x2C, 0xFF61u)]              // Druck
    [InlineData(0xBA, Keysyms.NoSymbol)]     // OEM: hängt vom Layout ab
    public void Virtual_Key_zu_Keysym(int vk, uint keysym) => Assert.Equal(keysym, Keysyms.FromVirtualKey(vk));

    [Fact]
    public void Keysym_zurueck_zur_Virtual_Key()
    {
        Assert.Equal(0x51, Keysyms.ToVirtualKey('q'));
        Assert.Equal(0x51, Keysyms.ToVirtualKey('Q'));
        Assert.Equal(0x78, Keysyms.ToVirtualKey(0xFFC6)); // F9
        Assert.Equal(0xA0, Keysyms.ToVirtualKey(Keysyms.ShiftL));
        Assert.Null(Keysyms.ToVirtualKey(0xE4));
    }

    [Fact]
    public void OEM_Tasten_liegen_auf_eigenen_Tastencodes()
    {
        Assert.Equal(12, Keysyms.OemKeycodes.Count);
        Assert.Equal(Keysyms.OemKeycodes.Count, Keysyms.OemKeycodes.Values.Distinct().Count());
        Assert.Equal(34, Keysyms.OemKeycodes[0xDB]); // Ü im deutschen Layout (AD11)
    }

    // ---------- Tastenkürzel ----------

    [Fact]
    public void Vorschlag_fuer_das_GlobalShortcuts_Portal()
    {
        Assert.Equal("SHIFT+LOGO+q", PortalHotkey.PreferredTrigger(Hotkey.Default));
        Assert.Equal("CTRL+ALT+F9", PortalHotkey.PreferredTrigger(new Hotkey(true, true, false, false, 0x78)));
        Assert.Equal("CTRL+Print", PortalHotkey.PreferredTrigger(new Hotkey(true, false, false, false, 0x2C)));
        Assert.Null(PortalHotkey.PreferredTrigger(new Hotkey(true, false, false, false, 0xBA)));
    }

    [Fact]
    public void X11_Modifikatoren_und_Varianten()
    {
        Assert.Equal(1u | 64u, LinuxHotkeys.Modifiers(Hotkey.Default)); // Shift + Mod4 (Super)
        Assert.Equal(4u | 8u, LinuxHotkeys.Modifiers(new Hotkey(true, true, false, false, 0x51)));
        Assert.Equal(4, LinuxHotkeys.IgnoredVariants.Length);
    }

    [Fact]
    public void X11_Wiederholung_beim_Halten_erkannt()
    {
        static XKeyEvent Key(int type, uint keycode, nuint time) => new() { type = type, keycode = keycode, time = time };
        var release = Key(X11.KeyRelease, 24, 1000);
        Assert.True(LinuxHotkeys.IsAutoRepeat(release, Key(X11.KeyPress, 24, 1000)));
        Assert.False(LinuxHotkeys.IsAutoRepeat(release, Key(X11.KeyPress, 24, 1030)));   // echtes Loslassen, neu gedrückt
        Assert.False(LinuxHotkeys.IsAutoRepeat(release, Key(X11.KeyPress, 25, 1000)));   // andere Taste
        Assert.False(LinuxHotkeys.IsAutoRepeat(release, Key(X11.KeyRelease, 24, 1000)));
        Assert.False(LinuxHotkeys.IsAutoRepeat(Key(X11.KeyPress, 24, 1000), Key(X11.KeyPress, 24, 1000)));
    }

    [Fact]
    public void Tastaturzustand_liegt_wie_in_XKBstr_h()
    {
        // XkbStateRec: 2 × unsigned char, 2 × unsigned short, 9 × unsigned char, unsigned short – aufgefüllt auf 18 Byte
        static int Offset(string field) => (int)System.Runtime.InteropServices.Marshal.OffsetOf<XkbState>(field);
        Assert.Equal(18, System.Runtime.InteropServices.Marshal.SizeOf<XkbState>());
        Assert.Equal(1, Offset(nameof(XkbState.locked_group)));
        Assert.Equal(2, Offset(nameof(XkbState.base_group)));
        Assert.Equal(9, Offset(nameof(XkbState.locked_mods)));
        Assert.Equal(16, Offset(nameof(XkbState.ptr_buttons)));
    }

    // ---------- Pfade, Sitzung, Autostart ----------

    [Fact]
    public void XDG_Pfade_unter_Linux()
    {
        string? Env(string name) => name switch
        {
            "HOME" => "/home/benutzer",
            "XDG_CONFIG_HOME" => "/tmp/konfig",
            "XDG_DATA_HOME" => "relativ/zaehlt/nicht",
            _ => null,
        };
        Assert.Equal(Path.Combine("/tmp/konfig", "lupe"), AppPaths.Resolve(config: true, windows: false, macOS: false, Env));
        Assert.Equal(Path.Combine("/home/benutzer", ".local", "share", "lupe"), AppPaths.Resolve(config: false, windows: false, macOS: false, Env));
        Assert.Equal(Path.Combine("/home/benutzer", ".config", "lupe"),
            AppPaths.Resolve(config: true, windows: false, macOS: false, n => n == "HOME" ? "/home/benutzer" : null));
        Assert.Equal(Path.Combine("/home/benutzer", "Library", "Application Support", "Lupe"),
            AppPaths.Resolve(config: true, windows: false, macOS: true, Env));
    }

    [Fact]
    public void Standardpfade_passen_zum_System()
    {
        string settings = SettingsStore.DefaultPath, history = Lupe.Core.History.HistoryStore.DefaultPath;
        if (OperatingSystem.IsLinux())
        {
            Assert.EndsWith(Path.Combine("lupe", "einstellungen.json"), settings);
            Assert.EndsWith(Path.Combine("lupe", "verlauf.json"), history);
        }
        else if (OperatingSystem.IsWindows())
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            Assert.Equal(Path.Combine(local, "Lupe", "einstellungen.json"), settings, ignoreCase: true);
            Assert.Equal(Path.Combine(local, "Lupe", "verlauf.json"), history, ignoreCase: true);
        }
    }

    [Theory]
    [InlineData(null, ":0", null, "X11")]
    [InlineData("wayland-0", ":0", null, "Wayland")]
    [InlineData(null, null, "wayland", "Wayland")]
    [InlineData(null, null, null, "None")]
    [InlineData(null, null, "tty", "None")]
    public void Sitzung_wird_erkannt(string? wayland, string? display, string? type, string expected)
    {
        string? Env(string name) => name switch
        {
            "WAYLAND_DISPLAY" => wayland,
            "DISPLAY" => display,
            "XDG_SESSION_TYPE" => type,
            _ => null,
        };
        Assert.Equal(expected, LinuxSession.Detect(Env).ToString());
    }

    [Fact]
    public void LUPE_BACKEND_x11_erzwingt_XWayland()
    {
        string? Env(string name) => name switch { "WAYLAND_DISPLAY" => "wayland-0", "DISPLAY" => ":0", "LUPE_BACKEND" => "x11", _ => null };
        Assert.Equal(SessionKind.X11, LinuxSession.Detect(Env));
    }

    [Fact]
    public void Desktop_Datei_fuer_den_Autostart()
    {
        string entry = LinuxAutostart.DesktopEntry(LinuxAutostart.Quote("/opt/Lupe App/lupe"));
        Assert.StartsWith("[Desktop Entry]\n", entry);
        Assert.Contains("Type=Application\n", entry);
        Assert.Contains("Exec=\"/opt/Lupe App/lupe\" --hintergrund\n", entry);
        Assert.Equal("/usr/bin/lupe", LinuxAutostart.Quote("/usr/bin/lupe"));
        Assert.Equal("\"/a/\\$b\\\"c\"", LinuxAutostart.Quote("/a/$b\"c"));
        Assert.Equal("\"/a b/100%%\"", LinuxAutostart.Quote("/a b/100%"));
    }

    // ---------- Bildschirm ----------

    [Fact]
    public void Rechtecke_vereinigen_und_schneiden()
    {
        var monitors = new[]
        {
            new MonitorArea(new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), 1, true, "A"),
            new MonitorArea(new PixelRect(1920, -200, 1280, 1024), new PixelRect(1920, -200, 1280, 1024), 1, false, "B"),
        };
        Assert.Equal(new PixelRect(0, -200, 3200, 1280), LinuxScreenCapture.Union(monitors));
        Assert.Equal(new PixelRect(10, 10, 5, 5), LinuxScreenCapture.Intersect(new PixelRect(0, 0, 15, 15), new PixelRect(10, 10, 20, 20)));
        Assert.Null(LinuxScreenCapture.Intersect(new PixelRect(0, 0, 10, 10), new PixelRect(10, 0, 5, 5)));

        var scaled = LinuxScreenCapture.ScaleTo(monitors, new PixelRect(0, -200, 3200, 1280), new PixelRect(0, 0, 6400, 2560));
        Assert.Equal(new PixelRect(0, 400, 3840, 2160), scaled[0].Bounds);
        Assert.Equal(2.0, scaled[0].Scale);
    }

    [Fact]
    public void Portal_Foto_wird_auf_den_Ausschnitt_zugeschnitten()
    {
        // 200×100: links Rot, rechts Grün; in doppelter Auflösung gegenüber den Koordinaten (100×50)
        using var shot = new SKBitmap(new SKImageInfo(200, 100, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(shot))
        {
            canvas.Clear(SKColors.Red);
            using var green = new SKPaint { Color = SKColors.Lime };
            canvas.DrawRect(100, 0, 100, 100, green);
        }
        var image = LinuxScreenCapture.Crop(shot, new PixelRect(0, 0, 100, 50), new PixelRect(40, 10, 20, 10));

        Assert.Equal((20, 10), (image.Width, image.Height));
        Assert.Equal((0, 0, 255, 255), Pixel(image, 2, 5));
        Assert.Equal((0, 255, 0, 255), Pixel(image, 17, 5));
    }

    [Theory]
    [InlineData(BarcodeFormat.QR_CODE, "https://example.org/lieferung/4711?pos=12&lot=2610A")]
    [InlineData(BarcodeFormat.DATA_MATRIX, "SN:LUP-000815;LOT:2610A")]
    public void Portal_Foto_bleibt_bei_skaliertem_Bildschirm_in_voller_Groesse(BarcodeFormat format, string text)
    {
        // 4K-Bildschirm mit 200 %: XWayland nennt 1920×1080, das Portal liefert 3840×2160. Code mit 2 Pixel je Modul bei 1000,700
        var (modules, mw, mh) = TestCodes.Modules(text, format);
        using var shot = new SKBitmap(new SKImageInfo(3840, 2160, SKColorType.Bgra8888, SKAlphaType.Premul));
        shot.Erase(SKColors.White);
        using (var canvas = new SKCanvas(shot))
        using (var black = new SKPaint { Color = SKColors.Black, IsAntialias = false })
            for (int i = 0; i < modules.Length; i++)
                if (modules[i]) canvas.DrawRect(1001 + i % mw * 2, 701 + i / mw * 2, 2, 2, black);

        var (image, area, monitors) = LinuxScreenCapture.FromPortal(shot,
            [new MonitorArea(new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 32, 1920, 1048), 1, true, "A")]);

        Assert.Equal((3840, 2160), (image.Width, image.Height));
        Assert.Equal(new PixelRect(0, 0, 3840, 2160), area);
        var monitor = Assert.Single(monitors);
        Assert.Equal((area, new PixelRect(0, 64, 3840, 2096), 2.0), (monitor.Bounds, monitor.WorkArea, monitor.Scale));

        var crop = Lupe.Services.Images.Crop(image, 960, 660, mw * 2 + 82, mh * 2 + 82)!;
        Assert.Equal(text, Assert.Single(new BarcodeDecoder().Decode(crop)).Text);
    }

    [Fact]
    public void Portal_Foto_ohne_Monitorliste_ist_ein_Monitor()
    {
        using var shot = new SKBitmap(new SKImageInfo(64, 48, SKColorType.Bgra8888, SKAlphaType.Premul));
        var (_, area, monitors) = LinuxScreenCapture.FromPortal(shot, []);
        Assert.Equal((area, 1.0, true), (Assert.Single(monitors).Bounds, monitors[0].Scale, monitors[0].IsPrimary));
    }

    // ---------- Bilddateien ----------

    [Fact]
    public async Task Bilddatei_mit_Transparenz_wird_auf_Weiss_gelegt()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(4, 2, SKColorType.Bgra8888, SKAlphaType.Unpremul));
        bitmap.Erase(SKColors.Transparent);
        bitmap.SetPixel(0, 0, SKColors.Black);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = new MemoryStream(png.ToArray());

        var image = await new LinuxImageDecoder().DecodeAsync(stream, "test.png", 1_000_000, default);

        Assert.Equal((4, 2), (image.Width, image.Height));
        Assert.Equal((0, 0, 0, 255), Pixel(image, 0, 0));
        Assert.Equal((255, 255, 255, 255), Pixel(image, 3, 1));
        Assert.True(stream.CanRead); // Strom bleibt offen
    }

    [Fact]
    public async Task Grosse_Bilddatei_wird_verkleinert_und_Kaputtes_deutsch_gemeldet()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(400, 300, SKColorType.Bgra8888, SKAlphaType.Opaque));
        bitmap.Erase(SKColors.White);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var image = await new LinuxImageDecoder().DecodeAsync(new MemoryStream(png.ToArray()), "gross.png", 30_000, default);
        Assert.True(image.Width * image.Height <= 30_000);
        Assert.Equal(4.0 / 3, (double)image.Width / image.Height, 1);

        var ex = await Assert.ThrowsAsync<InvalidDataException>(() =>
            new LinuxImageDecoder().DecodeAsync(new MemoryStream([1, 2, 3, 4, 5]), "kaputt.png", 1000, default));
        Assert.Contains("kaputt.png", ex.Message);
    }

    /// <summary>PNG, das nur aus dem Kopf und einem leeren Datenblock besteht – die Größe steht im Kopf.</summary>
    private static byte[] PngHeader(int width, int height)
    {
        using var file = new MemoryStream();
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string type, byte[] data)
        {
            byte[] body = [.. System.Text.Encoding.ASCII.GetBytes(type), .. data];
            uint crc = uint.MaxValue;
            foreach (var b in body)
            {
                crc ^= b;
                for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
            }
            file.Write(BigEndian(data.Length));
            file.Write(body);
            file.Write(BigEndian((int)~crc));
        }
        Chunk("IHDR", [.. BigEndian(width), .. BigEndian(height), 8, 0, 0, 0, 0]);
        Chunk("IDAT", [0x78, 0x01, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01]);
        Chunk("IEND", []);
        return file.ToArray();

        static byte[] BigEndian(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
    }

    [Theory]
    [InlineData(30_000)] // 900 Megapixel, entpackt 3,6 GB
    [InlineData(15_000)] // 225 Megapixel
    public async Task Riesiges_PNG_wird_abgelehnt_bevor_Speicher_angelegt_wird(int side)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() =>
            new LinuxImageDecoder().DecodeAsync(new MemoryStream(PngHeader(side, side)), "riesig.png", ImageFile.MaxPixels, default));

        // Die Meldung gibt es nur bei der Ablehnung vorab. Die Zeit ist großzügig: Allein sind es Millisekunden, neben den
        // übrigen Tests auf einem ausgelasteten Rechner wurden 7 s gemessen
        Assert.Equal("„riesig.png“ ist zu groß zum Öffnen.", ex.Message);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), $"dauerte {watch.ElapsedMilliseconds} ms");
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg, 800, 600)] // vier Achtel – drei Achtel (600 × 450) hätten schon weniger als erlaubt
    [InlineData(SKEncodedImageFormat.Webp, 800, 600)]
    [InlineData(SKEncodedImageFormat.Png, 1600, 1200)] // geht nur ganz
    public async Task Grosses_Foto_wird_schon_verkleinert_geladen(SKEncodedImageFormat format, int width, int height)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(1600, 1200, SKColorType.Bgra8888, SKAlphaType.Opaque));
        bitmap.Erase(SKColors.White);
        using (var canvas = new SKCanvas(bitmap)) canvas.DrawRect(0, 0, 800, 1200, new SKPaint { Color = SKColors.Black });
        using var encoded = bitmap.Encode(format, 90);
        var file = encoded.ToArray();

        using (var codec = SKCodec.Create(new MemoryStream(file)))
        {
            Assert.Equal(new SKSizeI(width, height), LinuxImageDecoder.LoadSize(codec, 300_000));
            Assert.Equal(new SKSizeI(1600, 1200), LinuxImageDecoder.LoadSize(codec, 1600 * 1200)); // passt: nichts verkleinern
        }

        var image = await new LinuxImageDecoder().DecodeAsync(new MemoryStream(file), "foto", 300_000, default);
        Assert.InRange(image.Width * image.Height, 290_000, 300_000);
        Assert.Equal(4.0 / 3, (double)image.Width / image.Height, 1);
        Near(0, Pixel(image, 10, image.Height / 2).G, 10);
        Near(255, Pixel(image, image.Width - 10, image.Height / 2).G, 10);
    }
}

/// <summary>Setzt <see cref="LinuxSession.Environment"/> um oder spricht mit dem X-Server – nie parallel.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LinuxSessionCollection
{
    public const string Name = "Linux-Sitzung";
}

[Collection(LinuxSessionCollection.Name)]
public sealed class LinuxNoSessionTests
{
    [Fact]
    public async Task Ohne_grafische_Sitzung_meldet_alles_einen_deutschen_Grund()
    {
        var before = LinuxSession.Environment;
        LinuxSession.Environment = name => name == "HOME" ? Path.GetTempPath() : null;
        try
        {
            var platform = new LinuxPlatform();
            Assert.False(platform.Screen.TryCapture(new PixelRect(0, 0, 10, 10), out var image, out string? screenError));
            Assert.Null(image);
            Assert.Contains("DISPLAY", screenError);

            Assert.False(KeyboardTyper.TypeCore("abc", "Enter", platform.Keyboard, out string? typeError, default));
            Assert.Contains("keine grafische Sitzung", typeError);

            Assert.NotNull(platform.Hotkeys.UnsupportedReason);
            using (var hotkey = platform.Hotkeys.Register(Hotkey.Default))
            {
                Assert.False(hotkey.IsRegistered);
                Assert.NotNull(hotkey.Error);
            }
            Assert.False(platform.ActiveWindow.IsSupported);
            Assert.Equal(0, platform.ActiveWindow.Foreground());
            Assert.Contains(platform.Problems.Check(), p => p.Feature == PlatformFeature.Screen);
            Assert.Null(platform.KeyboardLayout.KeyChar(0xBA));
            Assert.False(platform.KeyboardLayout.AltGrIsCtrlAlt);
            if (!OperatingSystem.IsLinux()) Assert.Empty(await platform.Cameras.ListAsync());
        }
        finally
        {
            LinuxSession.Environment = before;
        }
    }

    [Theory]
    [InlineData("tty", "wayland-1", ":0", null, true)]          // sway aus der Textkonsole gestartet
    [InlineData("wayland", "wayland-0", ":0", null, true)]
    [InlineData("wayland", "wayland-0", ":0", "x11", false)]    // erzwungenes X11: Fensterlage wie unter X11
    [InlineData("x11", null, ":0", null, false)]
    public void Vollbild_Auswahl_und_langsames_Tastenkuerzel_genau_unter_Wayland(string type, string? wayland, string display, string? backend, bool expected)
    {
        var before = LinuxSession.Environment;
        LinuxSession.Environment = name => name switch
        {
            "XDG_SESSION_TYPE" => type,
            "WAYLAND_DISPLAY" => wayland,
            "DISPLAY" => display,
            "LUPE_BACKEND" => backend,
            _ => null,
        };
        try
        {
            Assert.Equal(expected, new LinuxScreenCapture().OverlayFullScreen);
            Assert.Equal(expected, new LinuxHotkeys().RegistersSlowly); // das Portal wartet auf den Benutzer
        }
        finally
        {
            LinuxSession.Environment = before;
        }
    }

    [Fact]
    public void Autostart_schreibt_und_entfernt_die_Desktop_Datei()
    {
        var before = LinuxSession.Environment;
        string home = Path.Combine(Path.GetTempPath(), "lupe-autostart-" + Guid.NewGuid().ToString("N"));
        LinuxSession.Environment = name => name == "XDG_CONFIG_HOME" ? home : null;
        try
        {
            var autostart = new LinuxAutostart { ExecutablePath = () => "/usr/bin/lupe" };
            Assert.False(autostart.IsEnabled);
            Assert.Null(autostart.Set(true));
            Assert.True(autostart.IsEnabled);
            string file = Path.Combine(home, "autostart", "lupe.desktop");
            Assert.Contains("Exec=/usr/bin/lupe --hintergrund", File.ReadAllText(file));
            Assert.Null(autostart.Set(false));
            Assert.False(File.Exists(file));
            Assert.Null(autostart.Set(false)); // schon aus: kein Fehler

            Assert.NotNull(new LinuxAutostart { ExecutablePath = () => null }.Set(true));
        }
        finally
        {
            LinuxSession.Environment = before;
            if (Directory.Exists(home)) Directory.Delete(home, recursive: true);
        }
    }
}
