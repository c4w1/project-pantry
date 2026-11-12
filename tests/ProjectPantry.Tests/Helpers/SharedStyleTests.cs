using System.Text.RegularExpressions;

namespace ProjectPantry.Tests.Helpers;

/// <summary>
/// The App project can't be built or run in these tests, but its shared styles are plain XAML
/// files. This guards one mistake that compiles and then ends the app when a page opens.
/// </summary>
public sealed class SharedStyleTests
{
    private static readonly Regex BasedOnKey = new(@"BasedOn=""\{StaticResource\s+(?<key>\w+)\}""");

    // Keys that look like WinUI's Default...Style keys but that WinUI does not define. A style
    // based on one throws "Cannot find a Resource with the Name/Key ..." at first use.
    private static readonly string[] KeysWinUiDoesNotDefine = ["DefaultNumberBoxStyle"];

    [Fact]
    public void Shared_styles_are_not_based_on_a_key_WinUI_does_not_define()
    {
        var stylesFolder = FindStylesFolder();
        if (stylesFolder is null)
            return;   // The Docker test image copies Core and the tests only.

        var offenders = Directory.EnumerateFiles(stylesFolder, "*.xaml")
            .SelectMany(file => BasedOnKey.Matches(File.ReadAllText(file))
                .Select(match => (File: Path.GetFileName(file), Key: match.Groups["key"].Value)))
            .Where(use => KeysWinUiDoesNotDefine.Contains(use.Key))
            .Select(use => $"{use.File}: {use.Key}")
            .ToList();

        Assert.Empty(offenders);
    }

    private static string? FindStylesFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (!File.Exists(Path.Combine(folder.FullName, "ProjectPantry.sln")))
                continue;

            var styles = Path.Combine(folder.FullName, "src", "ProjectPantry.App", "Styles");
            return Directory.Exists(styles) ? styles : null;
        }

        return null;
    }
}
