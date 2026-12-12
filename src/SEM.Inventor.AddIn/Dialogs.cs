using System.Drawing;
using System.Windows.Forms;

namespace SEM.Inventor.AddIn;

/// <summary>Preprosta okna Add-Ina. Daljši UI je v Engineering Managerju (Add-In je tanek).</summary>
internal static class Dialogs
{
    public static void Warning(string text) =>
        MessageBox.Show(text, "SVAROX", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    /// <summary>Besedilo samo za branje z gumbom »Kopiraj« (za pošiljanje poročila).</summary>
    public static void ShowText(string title, string text, int ownerHwnd)
    {
        using var form = new Form
        {
            Text = title,
            Size = new Size(980, 640),
            StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false,
            MinimizeBox = false,
        };
        var box = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Dock = DockStyle.Fill,
            Font = new Font("Consolas", 9.5f),
            Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n"),
        };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(6) };
        var close = new Button { Text = "Zapri", DialogResult = DialogResult.OK, AutoSize = true };
        var copy = new Button { Text = "Kopiraj", AutoSize = true };
        copy.Click += (_, _) => Clipboard.SetText(box.Text);
        buttons.Controls.Add(close);
        buttons.Controls.Add(copy);
        form.Controls.Add(box);
        form.Controls.Add(buttons);
        form.AcceptButton = close;
        form.CancelButton = close;
        box.Select(0, 0);
        form.ShowDialog(new Owner(new IntPtr(ownerHwnd)));
    }

    private sealed class Owner(IntPtr handle) : IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }
}
