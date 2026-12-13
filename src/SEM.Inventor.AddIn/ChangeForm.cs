using System.Drawing;
using System.Windows.Forms;
using SEM.Projects.Documents;

namespace SEM.Inventor.AddIn;

/// <summary>
/// Vprašalnik spremembe (04c, D35, docs/CHANGE_CHECKLIST.md): razlog, opis, kontrolni seznam FFF, vpliv, preverjanje
/// in odločitev zamenljiva / nezamenljiva (predlog po pravilu G, drugačna odločitev zahteva utemeljitev).
/// </summary>
internal sealed class ChangeForm : Form
{
    private readonly ComboBox _reason = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
    private readonly TextBox _description = Multi();
    private readonly Dictionary<string, (RadioButton No, RadioButton Yes, RadioButton Unknown)> _answers = [];
    private readonly ComboBox _stock = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
    private readonly TextBox _customerImpact = Single();
    private readonly TextBox _customerApproval = Single();
    private readonly TextBox _verification = Multi();
    private readonly Label _proposal = new() { AutoSize = true, Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold), Padding = new Padding(0, 6, 0, 6) };
    private readonly RadioButton _interchangeable = new() { Text = ChangeChecklist.KindText(ChangeKind.Interchangeable), AutoSize = true };
    private readonly RadioButton _nonInterchangeable = new() { Text = ChangeChecklist.KindText(ChangeKind.NonInterchangeable), AutoSize = true };
    private readonly TextBox _justification = Multi();
    private bool _decisionTouched;

    public ChangeForm(ReleasePlan plan)
    {
        Text = "SVAROX – Sprememba izdanega kosa";
        Size = new Size(820, 860);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;

        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(10) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 330));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        void Header(string text)
        {
            var l = new Label { Text = text, AutoSize = true, Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold), Padding = new Padding(0, 12, 0, 2) };
            grid.Controls.Add(l);
            grid.SetColumnSpan(l, 2);
        }
        void Row(string name, Control control)
        {
            grid.Controls.Add(new Label { Text = name, AutoSize = true, MaximumSize = new Size(320, 0), Padding = new Padding(0, 4, 0, 4) });
            grid.Controls.Add(control);
        }
        Label Info(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(440, 0), Padding = new Padding(0, 4, 0, 4) };

        var current = plan.CurrentRelease!;
        Header("A. Identifikacija");
        Row("Razvojni kos", Info($"{plan.Document!.DocumentNumber}   rev. {plan.Document.RevisionNumber}"));
        Row("Veljavna izdaja", Info($"{current.DocumentNumber}   rev. {current.RevisionNumber}   {current.Description_SLO}"));
        Row("Razlog", _reason);
        Row("Opis spremembe", _description);

        string? section = null;
        foreach (var q in ChangeChecklist.Questions)
        {
            if (q.Section != section) Header(section = q.Section);
            var no = new RadioButton { Text = "Ne", AutoSize = true };
            var yes = new RadioButton { Text = "Da", AutoSize = true };
            var unknown = new RadioButton { Text = "Ni znano", AutoSize = true };
            var group = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            group.Controls.AddRange([no, yes, unknown]);
            foreach (var rb in new[] { no, yes, unknown }) rb.CheckedChanged += (_, _) => UpdateProposal();
            _answers[q.Code] = (no, yes, unknown);
            Row($"{q.Code}. {q.Text}" + (q.Decisive ? "" : "  (ni odločilno)"), group);
        }

        Header("E. Vpliv");
        var usedBy = plan.ProjectsUsing is { Count: > 0 } p ? string.Join(Environment.NewLine, p) : "– (noben registriran sestav)";
        Row("Uporabljajo (registrirani sestavi)", Info(usedBy));
        Row("Pri nezamenljivi spremembi", Info($"stari kos gre v {DocumentReleaseService.SupersededFolder} – zgornji sestavi ob odprtju javijo Resolve Link (projekt se izvede z novo številko)"));
        Row("Zaloga starih kosov", _stock);
        Row("Vpliv na dokumentacijo za naročnika / NSN", _customerImpact);
        Row("Odobritev naročnika (sklic, če je zahtevana)", _customerApproval);

        Header("F. Preverjanje");
        Row("Dokazi in kdo je preveril (meritve, preizkus, izračun)", _verification);

        Header("G. Odločitev");
        Row("Predlog po pravilu G", _proposal);
        var decision = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, Margin = new Padding(0) };
        decision.Controls.AddRange([_interchangeable, _nonInterchangeable]);
        Row("Odločitev", decision);
        Row("Utemeljitev (obvezna, če se odločitev razlikuje od predloga)", _justification);
        _interchangeable.Click += (_, _) => _decisionTouched = true;
        _nonInterchangeable.Click += (_, _) => _decisionTouched = true;

        foreach (var r in ChangeChecklist.Reasons) _reason.Items.Add(r);
        foreach (var s in ChangeChecklist.StockDispositions) _stock.Items.Add(s);
        _stock.SelectedIndex = 0;

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        scroll.Controls.Add(grid);

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 42, Padding = new Padding(6) };
        var cancel = new Button { Text = "Prekliči", AutoSize = true, DialogResult = DialogResult.Cancel };
        var next = new Button { Text = "Naprej (izdaja)", AutoSize = true, DialogResult = DialogResult.OK };
        bottom.Controls.Add(cancel);
        bottom.Controls.Add(next);
        bottom.Controls.Add(new Label { Text = $"Kontrolni seznam v{ChangeChecklist.Version} (osnutek za preizkus).", AutoSize = true, Padding = new Padding(0, 8, 20, 0) });
        Controls.Add(scroll);
        Controls.Add(bottom);
        CancelButton = cancel;

        next.Click += (_, _) =>
        {
            var errors = Input().Validate();
            if (errors.Count == 0 && !_interchangeable.Checked && !_nonInterchangeable.Checked)
                errors = ["Izberi odločitev."];
            if (errors.Count > 0)
            {
                Dialogs.Warning(string.Join(Environment.NewLine, errors));
                DialogResult = DialogResult.None;
            }
        };
        UpdateProposal();
    }

    public ChangeInput Input() => new(
        (_reason.SelectedItem as string) ?? "",
        _description.Text,
        _answers.ToDictionary(a => a.Key, a =>
            a.Value.No.Checked ? ChangeAnswer.No : a.Value.Yes.Checked ? ChangeAnswer.Yes : a.Value.Unknown.Checked ? ChangeAnswer.Unknown : ChangeAnswer.Unanswered),
        _nonInterchangeable.Checked ? ChangeKind.NonInterchangeable : ChangeKind.Interchangeable,
        _justification.Text,
        _stock.SelectedItem as string,
        _customerImpact.Text,
        _customerApproval.Text,
        _verification.Text);

    private void UpdateProposal()
    {
        var proposed = Input().Proposed;
        _proposal.Text = proposed is null ? "– (odgovori na vsa vprašanja)" : ChangeChecklist.KindText(proposed.Value);
        _proposal.ForeColor = proposed == ChangeKind.NonInterchangeable ? Color.DarkRed : SystemColors.ControlText;
        if (proposed is not null && !_decisionTouched)
        {
            _interchangeable.Checked = proposed == ChangeKind.Interchangeable;
            _nonInterchangeable.Checked = proposed == ChangeKind.NonInterchangeable;
        }
    }

    private static TextBox Multi() => new() { Multiline = true, Height = 48, Width = 440, ScrollBars = ScrollBars.Vertical };
    private static TextBox Single() => new() { Width = 440 };
}
