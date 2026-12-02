using System;
using System.IO;
using Cubicolor.Platform.Linux;
using Cubicolor.Render;
using Xunit;

namespace Cubicolor.Tests;

// The Linux platform pieces that can be checked without a window or a controller.
public sealed class LinuxPlatformTests
{
    [Fact]
    public void FreeType_reads_metrics_glyphs_kerning_and_coverage()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");
        using var font = new FreeTypeFont(Repo.Assets(Path.Combine("fonts", "Vollkorn-Regular.ttf")), 48);

        Assert.InRange(font.Ascent, 30, 60);
        Assert.InRange(font.Descent, 5, 25);
        ushort a = font.GlyphFor('A');
        Assert.NotEqual(0, a);
        Assert.Equal(0, font.GlyphFor(''));   // a private-use character Vollkorn hasn't
        Assert.InRange(font.Advance(a), 20, 48);
        // The font's own kerning, from its GPOS table through HarfBuzz: A and V close up.
        Assert.True(font.Kerning('A', 'V') < -0.5f, $"A-V kerning {font.Kerning('A', 'V')}");
        Assert.Equal(0, font.Kerning('n', 'n'), 0.01f);

        GlyphInk? ink = font.Rasterize(a);
        Assert.NotNull(ink);
        Assert.InRange(ink.Height, 25, 48);
        // Its top sits about a cap height above the baseline, its foot on it.
        Assert.InRange(ink.Top, 25, 40);
        Assert.InRange(ink.Top - ink.Height, -2, 2);
        Assert.Contains(ink.Coverage, c => c == 255);
        Assert.Contains(ink.Coverage, c => c is > 0 and < 255);   // antialiased
        Assert.Null(font.Rasterize(font.GlyphFor(' ')));
    }
}
