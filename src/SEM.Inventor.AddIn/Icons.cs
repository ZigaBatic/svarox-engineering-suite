using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace SEM.Inventor.AddIn;

/// <summary>
/// Ikone gumbov: barvna ploščica z belim simbolom iz sistemske pisave (Segoe Fluent Icons v Windows 11,
/// sicer Segoe MDL2 Assets). Ploščica zapolni celo sliko – IPictureDisp ne ohrani prosojnosti,
/// zato bi prosojni robovi postali črni. Vidno v svetli in temni temi Inventorja.
/// </summary>
internal static class Icons
{
    public const char Launch = '';      // OpenInNewWindow
    public const char Diagnostics = ''; // Diagnostic

    public static readonly Color Blue = Color.FromArgb(0, 99, 177);
    public static readonly Color Green = Color.FromArgb(16, 124, 16);

    private static readonly string FontFamilyName = PickFont();

    public static (object Small, object Large) Create(char glyph, Color background) =>
        (ToPicture(Render(glyph, background, 16)), ToPicture(Render(glyph, background, 32)));

    private static Bitmap Render(char glyph, Color background, int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(background);
        using var font = new Font(FontFamilyName, size * 0.62f, GraphicsUnit.Pixel);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(glyph.ToString(), font, Brushes.White, new RectangleF(0, 0, size, size + 1), format);
        return bmp;
    }

    private static string PickFont()
    {
        using var fonts = new InstalledFontCollection();
        var names = fonts.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return names.Contains("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
    }

    private static object ToPicture(Image image) => PictureConverter.ToIPictureDisp(image);

    /// <summary>Uradni WinForms pretvornik Image → IPictureDisp (zaščitena metoda AxHost).</summary>
    private sealed class PictureConverter : AxHost
    {
        private PictureConverter() : base(string.Empty) { }
        public static object ToIPictureDisp(Image image) =>
            GetIPictureDispFromPicture(image) ?? throw new InvalidOperationException("Ikone ni bilo mogoče pretvoriti.");
    }
}
