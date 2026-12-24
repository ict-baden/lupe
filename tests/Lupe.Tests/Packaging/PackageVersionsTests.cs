// SPDX-License-Identifier: MIT
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Lupe.Tests.Packaging;

/// <summary>
/// Alle Stellen, die eine Paketversion nennen, passen zusammen: Projektdateien, packaging/zxing/versions.env,
/// THIRD-PARTY-NOTICES.txt, Info-Seite und Doku. packaging/zxing/check.sh und packaging/check-notices.py prüfen das auch,
/// laufen aber nur im vollen Build – hier fällt ein halbes Update schon in jedem Pull Request auf. Was bei einem Update zu
/// tun ist, steht in docs/development.md („Updating a package“).
/// </summary>
public sealed class PackageVersionsTests
{
    // Kopien neben der Test-DLL (Lupe.Tests.csproj), nicht über den Quellpfad: siehe LocalizationTests
    private static readonly string Repo = Path.Combine(AppContext.BaseDirectory, "Repo");

    private static string Read(string path) => File.ReadAllText(Path.Combine(Repo, path)).ReplaceLineEndings("\n");

    /// <summary>Direkt eingebundene Pakete aller Projekte unter src/ und tests/: Projekt, Paket, Version.</summary>
    private static readonly (string Project, string Name, string Version)[] References =
    [
        .. from file in Directory.EnumerateFiles(Repo, "*.csproj", SearchOption.AllDirectories)
           from reference in XDocument.Load(file).Descendants("PackageReference")
           select (Path.GetFileName(file), (string)reference.Attribute("Include")!, (string)reference.Attribute("Version")!),
    ];

    private static string VersionOf(string package) =>
        Assert.Single(References.Where(r => r.Name == package).Select(r => r.Version).Distinct());

    private static readonly Dictionary<string, string> ZXing = Read("packaging/zxing/versions.env").Split('\n')
        .Where(line => line.Contains('=') && !line.StartsWith('#'))
        .ToDictionary(line => line[..line.IndexOf('=')], line => line[(line.IndexOf('=') + 1)..].Trim());

    /// <summary>Die nummerierten Einträge der Notices vor den Lizenztexten („5. Avalonia 12.2.2 - user interface …“).</summary>
    private static readonly string[] Notices = Entries(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt")));

    private static string[] Entries(string notices)
    {
        notices = notices.ReplaceLineEndings("\n");
        return [.. Regex.Split(notices[..notices.IndexOf("\nA. Apache License", StringComparison.Ordinal)], @"\n(?=\d+\. )").Skip(1)];
    }

    [Fact]
    public void Selbst_gebaute_zxing_cpp_Bibliothek_passt_zum_NuGet_Paket()
    {
        Assert.Equal(VersionOf("ZXingCpp"), ZXing["ZXINGCPP_NUGET"]);

        // Das Paket nennt den Commit, aus dem es gebaut ist („0.5.6+16f1d28…“), die native Bibliothek ihre Version
        var binding = typeof(ZXingCpp.BarcodeReader).Assembly;
        Assert.Equal($"{ZXing["ZXINGCPP_NUGET"]}+{ZXing["ZXING_COMMIT"]}",
            binding.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
        var version = Marshal.GetDelegateForFunctionPointer<NativeVersion>(
            NativeLibrary.GetExport(NativeLibrary.Load("ZXing", binding, null), "ZXing_Version"));
        Assert.Equal(ZXing["ZXING_TAG"], "v" + Marshal.PtrToStringUTF8(version()));
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr NativeVersion();

    [Fact]
    public void Lizenzhinweise_nennen_die_gebaute_zxing_cpp_Bibliothek()
    {
        var entry = Assert.Single(Notices, e => e.Contains("Files: ZXing.dll", StringComparison.Ordinal));
        Assert.StartsWith($"1. zxing-cpp {ZXing["ZXING_TAG"][1..]} - ", entry);
        Assert.Contains($"NuGet package \"ZXingCpp\" {ZXing["ZXINGCPP_NUGET"]} ", entry);
        Assert.Contains($"tag {ZXing["ZXING_TAG"]} (commit {ZXing["ZXING_COMMIT"]}", entry);
        Assert.Contains($"submodule of zxing-cpp {ZXing["ZXING_TAG"]}", entry);
    }

    [Fact]
    public void Jedes_ausgelieferte_Paket_steht_mit_seiner_Version_in_den_Lizenzhinweisen()
    {
        // Lupe.deps.json nennt auch die mittelbaren Pakete (MicroCom.Runtime kommt mit Avalonia)
        using var deps = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Lupe.deps.json")));
        var packages = deps.RootElement.GetProperty("libraries").EnumerateObject()
            .Where(l => l.Value.GetProperty("type").GetString() == "package")
            .Select(l => l.Name.Split('/')).ToArray();
        Assert.Contains(packages, p => p[0] == "Avalonia");

        var missing = packages.Where(p => !Notices.Any(e => Names(e, p[0]) && Names(e, p[1]))).Select(p => $"{p[0]} {p[1]}");
        Assert.Empty(missing);

        static bool Names(string entry, string word) => Regex.IsMatch(entry, $@"(?<![\w.]){Regex.Escape(word)}(?![\w]|\.\w)");
    }

    [Fact]
    public void Avalonia_Pakete_haben_ueberall_dieselbe_Version()
    {
        var avalonia = References.Where(r => r.Name == "Avalonia" || r.Name.StartsWith("Avalonia.", StringComparison.Ordinal)).ToArray();
        Assert.Contains(avalonia, r => r.Project == "Lupe.csproj");
        Assert.Contains(avalonia, r => r.Project == "Lupe.Tests.csproj");
        Assert.Single(avalonia.Select(r => r.Version).Distinct());
    }

    [Fact]
    public void Info_Seite_und_Doku_nennen_die_eingebauten_Versionen()
    {
        var expected = new Dictionary<string, string>
        {
            ["zxing-cpp"] = ZXing["ZXING_TAG"][1..],
            ["ZXingCpp"] = VersionOf("ZXingCpp"),
            ["Avalonia"] = VersionOf("Avalonia"),
            ["FlashCap"] = VersionOf("FlashCap"),
            ["SkiaSharp"] = VersionOf("SkiaSharp"),
            ["Tmds.DBus.Protocol"] = VersionOf("Tmds.DBus.Protocol"),
        };
        // „zxing-cpp 3.2.2“, „`ZXingCpp` 0.5.6“, „[zxing-cpp](https://…/zxing-cpp) 3.2.2“
        var mention = new Regex($@"(?<![\w.-])({string.Join('|', expected.Keys.Select(Regex.Escape))})[`)]*\s(\d+\.\d+\.\d+)");
        var texts = Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Resources"), "Strings*.resx")
            .Concat(Directory.EnumerateFiles(Repo, "*.md", SearchOption.AllDirectories)).ToArray();
        Assert.Contains(texts, t => Path.GetFileName(t) == "README.md");

        var found = (from file in texts
                     from Match m in mention.Matches(File.ReadAllText(file))
                     select (File: Path.GetFileName(file), Name: m.Groups[1].Value, Version: m.Groups[2].Value)).ToArray();
        Assert.Equal(5, found.Count(f => f.File.EndsWith(".resx", StringComparison.Ordinal))); // Info-Seite in fünf Sprachen
        Assert.All(expected.Keys, name => Assert.Contains(found, f => f.Name == name));
        Assert.Empty(found.Where(f => f.Version != expected[f.Name]).Select(f => $"{f.File}: {f.Name} {f.Version}, eingebaut ist {expected[f.Name]}"));
    }
}
