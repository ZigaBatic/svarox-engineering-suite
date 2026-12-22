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
    public const char Diagnostics = '\uE9D9'; // Diagnostic
    public const char OpenFolder = '\uE838';  // FolderOpen
    public const char Document = '\uE8A5';    // Document
    public const char Link = '\uE71B';        // Link
    public const char Library = '\uE8F1';     // Library
    public const char Lock = '\uE72E';        // Lock
    public const char Edit = '\uE70F';        // Edit
    public const char Assembly = '\uE8A9';    // ViewAll (sestav)
    public const char Ruler = '\uED5E';       // Ruler

    public static readonly Color Blue = Color.FromArgb(0, 99, 177);
    public static readonly Color Purple = Color.FromArgb(92, 45, 145);
    public static readonly Color Orange = Color.FromArgb(202, 80, 16);
    public static readonly Color Red = Color.FromArgb(176, 42, 42);
    public static readonly Color Teal = Color.FromArgb(0, 120, 110);
    public static readonly Color Green = Color.FromArgb(16, 124, 16);
    public static readonly Color Gold = Color.FromArgb(201, 164, 93); // #C9A45D iz logotipa

    private static readonly string FontFamilyName = PickFont();

    public static (object Small, object Large) Create(char glyph, Color background, Color? foreground = null) =>
        (ToPicture(Render(glyph, background, foreground ?? Color.White, 16)), ToPicture(Render(glyph, background, foreground ?? Color.White, 32)));

    /// <summary>Znak SVAROX DEFENCE (assets/Branding) – vgrajeni PNG 16 in 32 px.</summary>
    public static (object Small, object Large) Logo() =>
        (ToPicture(FromResource("svarox_16.png")), ToPicture(FromResource("svarox_32.png")));

    private static Bitmap FromResource(string name)
    {
        using var stream = typeof(Icons).Assembly.GetManifestResourceStream("Resources/" + name)
            ?? throw new InvalidOperationException($"Vir {name} manjka v Add-Inu.");
        using var image = Image.FromStream(stream);
        return new Bitmap(image); // kopija, neodvisna od toka
    }

    private static Bitmap Render(char glyph, Color background, Color foreground, int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(background);
        using var font = new Font(FontFamilyName, size * 0.62f, GraphicsUnit.Pixel);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var brush = new SolidBrush(foreground);
        g.DrawString(glyph.ToString(), font, brush, new RectangleF(0, 0, size, size + 1), format);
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
