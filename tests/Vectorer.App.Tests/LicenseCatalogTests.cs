using Vectorer.App.Services;
using Xunit;

namespace Vectorer.App.Tests;

public sealed class LicenseCatalogTests
{
    [Fact]
    public void CatalogListsPackageTextsWithLicenseFirstAndSkipsInventory()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            Assert.Empty(LicenseCatalog.Load(Path.Combine(root.FullName, "missing")));
            File.WriteAllText(Path.Combine(root.FullName, "DEPENDENCIES.txt"), "inventory");
            root.CreateSubdirectory("empty");
            var font = root.CreateSubdirectory("Font-1.0");
            foreach (var file in new[] { "Inter-OFL.txt", "LICENSE.txt", "ThirdPartyNotices.txt" })
                File.WriteAllText(Path.Combine(font.FullName, file), file);
            var native = root.CreateSubdirectory("ANGLE");
            File.WriteAllText(Path.Combine(native.FullName, "LICENSE"), "notice");

            var catalog = LicenseCatalog.Load(root.FullName);
            Assert.Equal(["ANGLE", "Font-1.0"], catalog.Keys);
            Assert.Equal(["LICENSE"], catalog["ANGLE"]);
            Assert.Equal(["LICENSE.txt", "Inter-OFL.txt", "ThirdPartyNotices.txt"], catalog["Font-1.0"]);
        }
        finally { root.Delete(recursive: true); }
    }
}
