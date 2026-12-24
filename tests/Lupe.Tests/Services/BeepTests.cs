// SPDX-License-Identifier: MIT
using Lupe.Services;

namespace Lupe.Tests.Services;

/// <summary>Der Treffer-Ton als Datei (Linux, macOS): nie unter einem festen Namen im gemeinsamen Temp-Ordner.</summary>
public sealed class BeepTests
{
    [Theory]
    [InlineData(HitSound.Hit)]
    [InlineData(HitSound.Several)]
    internal void Tondatei_liegt_in_einem_eigenen_neuen_Ordner(HitSound sound)
    {
        var first = Beep.WriteTempWave(sound);
        var second = Beep.WriteTempWave(sound);
        try
        {
            Assert.True(File.Exists(first));
            Assert.Equal(Beep.CreateWave(sound), File.ReadAllBytes(first));
            // Jedes Mal ein neuer Ordner – einen vorher angelegten Symlink kann es dort nicht geben
            Assert.NotEqual(Path.GetDirectoryName(first), Path.GetDirectoryName(second));
            Assert.NotEqual(Path.Combine(Path.GetTempPath(), $"lupe-{Environment.UserName}"), Path.GetDirectoryName(first));
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.GetDirectoryName(first)!));
        }
        finally
        {
            foreach (var file in new[] { first, second }) Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }
    }

    /// <summary>Die Töne sollen sich beim Hören unterscheiden: ein heller, oder zwei tiefere mit Pause dazwischen.</summary>
    [Theory]
    [InlineData(HitSound.Hit, 3969, new[] { 1900.0 })]
    [InlineData(HitSound.Several, 10584, new[] { 950.0, 950.0 })]
    internal void Ein_heller_Ton_fuer_einen_Code_zwei_tiefere_fuer_mehrere(HitSound sound, int samples, double[] tones)
    {
        var wave = Beep.CreateWave(sound);
        Assert.Equal(44 + samples * 2, wave.Length);
        Assert.Equal(samples * 2, BitConverter.ToInt32(wave, 40));
        short At(int sample) => BitConverter.ToInt16(wave, 44 + sample * 2);

        const int tone = 3969, step = 3969 + 2646; // 90 ms, dann 60 ms Pause
        for (int t = 0; t < tones.Length; t++)
        {
            int start = t * step;
            int crossings = Enumerable.Range(start + 1, tone - 1).Count(i => At(i - 1) < 0 && At(i) >= 0);
            Assert.InRange(crossings / 0.09, tones[t] - 25, tones[t] + 25);
            Assert.InRange(Enumerable.Range(start, tone).Max(At), 7000, 7300);
            if (t > 0) Assert.All(Enumerable.Range(start - 2646, 2646), i => Assert.Equal(0, At(i)));
        }
    }
}
