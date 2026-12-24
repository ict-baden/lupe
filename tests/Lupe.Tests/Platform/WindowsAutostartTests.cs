// SPDX-License-Identifier: MIT
using Lupe.Platform.Windows;
using Microsoft.Win32;

namespace Lupe.Tests.Platform;

/// <summary>Autostart in der Registry – mit eigenen Schlüsseln unter HKCU, der echte Autostart bleibt unberührt.</summary>
public sealed class WindowsAutostartTests : IDisposable
{
    private readonly string _root = @"Software\Lupe-Test-" + Guid.NewGuid().ToString("N");

    private string RunKey => _root + @"\Run";
    private string ApprovedKey => _root + @"\StartupApproved";

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);

    private void Approve(params byte[] state)
    {
        using var key = Registry.CurrentUser.CreateSubKey(ApprovedKey, writable: true);
        key.SetValue(WindowsAutostart.ValueName, state, RegistryValueKind.Binary);
    }

    private object? Value(string path)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(WindowsAutostart.ValueName);
    }

    [Fact]
    public void Ein_und_ausschalten_schreibt_und_entfernt_den_Eintrag()
    {
        var autostart = new WindowsAutostart(RunKey, ApprovedKey);
        Assert.False(autostart.IsEnabled);
        Assert.Null(autostart.Set(true));
        Assert.True(autostart.IsEnabled);
        Assert.EndsWith("\" --hintergrund", Assert.IsType<string>(Value(RunKey)));
        Assert.Null(autostart.Set(false));
        Assert.False(autostart.IsEnabled);
        Assert.Null(Value(RunKey));
    }

    [Fact]
    public void Im_Task_Manager_abgeschaltet_heisst_aus_und_Einschalten_hebt_das_auf()
    {
        var autostart = new WindowsAutostart(RunKey, ApprovedKey);
        Assert.Null(autostart.Set(true));

        // So schreibt es Windows: 03, dann der Zeitpunkt des Abschaltens
        Approve(0x03, 0, 0, 0, 0x5A, 0x1B, 0x2C, 0x3D, 0x4E, 0x5F, 0xDC, 0x01);
        Assert.False(autostart.IsEnabled);

        Assert.Null(autostart.Set(true));
        Assert.True(autostart.IsEnabled);
        Assert.Null(Value(ApprovedKey));

        Approve(0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0); // dort wieder eingeschaltet
        Assert.True(autostart.IsEnabled);
    }
}
