using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace EveryPlayer.Tests;

public class LicenseTests
{
    private static string Root([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    [Fact]
    public void TheProgramCarriesAllLicenseTexts()
    {
        Assert.StartsWith("MIT License", LicenseView.Read("LICENSE.txt"));
        var notices = LicenseView.Read("THIRD-PARTY-NOTICES.txt");
        Assert.Contains("GNU LESSER GENERAL PUBLIC LICENSE", notices);
        Assert.Contains("GNU LIBRARY GENERAL PUBLIC LICENSE", notices);
        Assert.Contains("Apache License", notices);
    }

    /// <summary>Whoever updates or adds a component is reminded of its license. (.NET itself is checked when publishing.)</summary>
    [Fact]
    public void TheNoticesNameTheVersionsInUse()
    {
        var titles = new Dictionary<string, string>
        {
            ["FFmpegInteropX.Desktop.FFmpeg"] = "FFmpeg",
            ["FFmpegInteropX.Desktop.Lib"] = "FFmpegInteropX",
            ["TagLibSharp"] = "TagLib#",
            ["Microsoft.Web.WebView2"] = "Microsoft WebView2 SDK",
            ["Microsoft.Windows.CsWinRT"] = "C#/WinRT",
        };
        var notices = File.ReadAllText(Path.Combine(Root(), "THIRD-PARTY-NOTICES.txt"));
        var packages = new[] { "EveryPlayer", "EveryPlayer.Core" }
            .Select(p => File.ReadAllText(Path.Combine(Root(), "src", p, p + ".csproj")))
            .SelectMany(p => Regex.Matches(p, "<PackageReference Include=\"([^\"]+)\" Version=\"([^\"]+)\""))
            .ToList();
        Assert.Equal(titles.Keys.Order(), packages.Select(m => m.Groups[1].Value).Order());
        Assert.All(packages, m => Assert.Matches($@"(?m)^\s*\d+\. {Regex.Escape(titles[m.Groups[1].Value])} {Regex.Escape(m.Groups[2].Value)}: ", notices));
    }
}
