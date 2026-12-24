// SPDX-License-Identifier: MIT
using Lupe.Core.Platform;
using Lupe.Core.Resources;
using Lupe.Platform.Windows.Camera;
using Microsoft.Win32;

namespace Lupe.Platform.Windows;

/// <summary>
/// „Mit Windows starten“ – pro Benutzer über HKCU\…\Run, startet Lupe nur im Infobereich. Schaltet der Benutzer den Eintrag
/// im Task-Manager oder in den Windows-Einstellungen ab, bleibt er in Run stehen, und Windows merkt sich das unter
/// …\Explorer\StartupApproved\Run.
/// </summary>
public sealed class WindowsAutostart : IAutostart
{
    internal const string ValueName = "Lupe";
    private const string CurrentVersion = @"Software\Microsoft\Windows\CurrentVersion";
    private readonly string _runKey, _approvedKey;

    public WindowsAutostart() : this(CurrentVersion + @"\Run", CurrentVersion + @"\Explorer\StartupApproved\Run") { }

    /// <summary>Mit eigenen Schlüsseln unter HKCU (Tests).</summary>
    internal WindowsAutostart(string runKey, string approvedKey)
    {
        _runKey = runKey;
        _approvedKey = approvedKey;
    }

    public bool IsSupported => true;

    public bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(_runKey);
                if (key?.GetValue(ValueName) is not string) return false;
                // Erstes Byte ungerade (03 …): im Task-Manager abgeschaltet; gerade (02 …) oder kein Wert: Windows startet Lupe
                using var approved = Registry.CurrentUser.OpenSubKey(_approvedKey);
                return approved?.GetValue(ValueName) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                return false;
            }
        }
    }

    public string? Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(_runKey, writable: true);
            if (enabled)
            {
                var exe = Environment.ProcessPath;
                // Über „dotnet Lupe.dll“ gestartet, wäre der Prozess dotnet.exe – das startete beim Anmelden nicht Lupe
                if (string.IsNullOrEmpty(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                    return Strings.Win_Autostart_PathUnknown;
                key.SetValue(ValueName, $"\"{exe}\" --hintergrund");
                // Der Benutzer schaltet es gerade selbst ein: Ein früheres Abschalten im Task-Manager gilt damit nicht mehr
                using var approved = Registry.CurrentUser.OpenSubKey(_approvedKey, writable: true);
                approved?.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
            return null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return string.Format(enabled ? Strings.Win_Autostart_EnableFailed : Strings.Win_Autostart_DisableFailed, ex.Message);
        }
    }
}

/// <summary>Bekannte Hindernisse unter Windows: gesperrter Kamerazugriff in den Datenschutzeinstellungen.</summary>
public sealed class WindowsProblems : IPlatformProblems
{
    public IReadOnlyList<PlatformProblem> Check()
    {
        var privacy = CameraPrivacy.Read();
        if (privacy == CameraPrivacyState.Allowed) return [];
        string message = CameraProblems.Describe(new CameraProblem(CameraProblemKind.AccessDenied), null, privacy);
        return [new PlatformProblem(PlatformFeature.Camera, message, "ms-settings:privacy-webcam")];
    }
}
