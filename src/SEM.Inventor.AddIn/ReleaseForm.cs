using System.Drawing;
using System.Windows.Forms;
using SEM.Database;
using SEM.Projects.Documents;

namespace SEM.Inventor.AddIn;

/// <summary>Okno izdaje kosa (04b, D32): povzetek, preverjanja, potrjevalec in opis izdaje.</summary>
internal sealed class ReleaseForm : Form
{
    private readonly ComboBox _approver = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly ComboBox _mfg = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly TextBox _description = new() { Dock = DockStyle.Fill, Multiline = true, Height = 54, ScrollBars = ScrollBars.Vertical };
    private readonly Button _release = new() { Text = "Izdaj v knjižnico", AutoSize = true, DialogResult = DialogResult.OK };

    public ReleaseForm(ReleasePlan plan, IReadOnlyList<UserRow> approvers, IReadOnlyList<string> mfgApprovers, string currentUser, string currentUserName,
        ChangeInput? change = null)
    {
        Text = "SVAROX – Izdaja v knjižnico";
        Size = new Size(780, 680);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;

        var doc = plan.Document;
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(10) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Row(string name, string value)
        {
            grid.Controls.Add(new Label { Text = name, AutoSize = true, ForeColor = SystemColors.GrayText, Padding = new Padding(0, 3, 0, 3) });
            grid.Controls.Add(new Label { Text = value, AutoSize = true, MaximumSize = new Size(560, 0), Padding = new Padding(0, 3, 0, 3) });
        }
        Row("Razvojni kos", doc is null ? "–" : $"{doc.DocumentNumber}   {doc.Description_SLO}");
        Row("Projekt", plan.Project is null ? "–" : $"{plan.Project.ProjectNumber} – {plan.Project.Title}");
        var current = plan.CurrentRelease;
        var interchangeable = change?.Decision == ChangeKind.Interchangeable && current is not null;
        var erp = interchangeable ? current!.ErpNumber : plan.NextErp;
        if (current is not null && change is not null)
            Row("Sprememba", $"{ChangeChecklist.KindText(change.Decision)}   (veljavna izdaja {current.DocumentNumber} rev. {current.RevisionNumber})");
        Row("ERP številka", erp is null ? "–" : interchangeable
            ? $"{erp}   rev. {current!.RevisionNumber + 1}   (prejšnja revizija → _Revizije\\{erp}_R{current.RevisionNumber}.ipt/.idw)"
            : $"{erp}   rev. 1   (predlog – dokončno se dodeli ob izdaji)" + (current is null ? "" : $"   nadomešča {current.DocumentNumber} (ta se zaklene za nove projekte)"));
        Row("Model v knjižnico", plan.TargetFolder is null || erp is null ? "–" : Path.Combine(plan.TargetFolder, erp + ".ipt"));
        Row("Risba v knjižnico", plan.SourceDrawing is null || plan.TargetFolder is null ? "– (kos nima risbe)" : Path.Combine(plan.TargetFolder, erp + ".idw"));
        if (change is not null) Row("Zapis o spremembi", "SP-nnnn (številka se dodeli ob izdaji)");
        Row("V kopiji se nastavi", "Part Number = ERP, ERP_koda = ERP, Razvojna_stevilka = razvojna številka, Revision Number = 1; " +
                                   "Status: Released, Design State = Released, imena in datumi izdaje");
        Row("Izdal (Checked By)", string.IsNullOrWhiteSpace(currentUserName) ? "– (nastavi User name v Inventorju)" : currentUserName);

        grid.Controls.Add(new Label { Text = "Potrjevalec (Eng.)", AutoSize = true, Padding = new Padding(0, 8, 0, 0) });
        grid.Controls.Add(_approver);
        grid.Controls.Add(new Label { Text = "Proizvodnja (Mfg.)", AutoSize = true, Padding = new Padding(0, 8, 0, 0) });
        grid.Controls.Add(_mfg);
        grid.Controls.Add(new Label { Text = "Opis izdaje", AutoSize = true, Padding = new Padding(0, 8, 0, 0) });
        grid.Controls.Add(_description);

        foreach (var u in approvers) _approver.Items.Add(new ApproverItem(u));
        _approver.SelectedItem = _approver.Items.Cast<ApproverItem>().FirstOrDefault(i => string.Equals(i.User.WindowsAccount, currentUser, StringComparison.OrdinalIgnoreCase));
        foreach (var m in mfgApprovers) _mfg.Items.Add(m);
        if (_mfg.Items.Count > 0) _mfg.SelectedIndex = 0;
        _description.Text = change?.Description.Trim() is { Length: > 0 } d ? d : "Prva izdaja";

        var checks = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9f),
            Text = string.Join(Environment.NewLine,
                plan.Errors.Select(e => "[NAPAKA] " + e)
                    .Concat(plan.Warnings.Select(w => "[OPOZ.]  " + w))
                    .DefaultIfEmpty("[OK]     Vsa preverjanja so uspešna.")),
        };
        if (plan.Errors.Count > 0) checks.ForeColor = Color.DarkRed;
        var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 0, 10, 0) };
        middle.Controls.Add(checks);

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 42, Padding = new Padding(6) };
        var cancel = new Button { Text = "Prekliči", AutoSize = true, DialogResult = DialogResult.Cancel };
        bottom.Controls.Add(cancel);
        bottom.Controls.Add(_release);
        bottom.Controls.Add(new Label { Text = "Razvojne datoteke se ne spremenijo.", AutoSize = true, Padding = new Padding(0, 8, 20, 0) });

        Controls.Add(middle);
        Controls.Add(grid);
        Controls.Add(bottom);
        CancelButton = cancel;

        _release.Enabled = plan.CanRelease;
        _release.Click += (_, _) =>
        {
            if (Approver is null || MfgApprover is null || string.IsNullOrWhiteSpace(ChangeDescription))
            {
                Dialogs.Warning("Izberi potrjevalca, proizvodnega potrjevalca in vpiši opis izdaje.");
                DialogResult = DialogResult.None;
            }
        };
    }

    public string? Approver => (_approver.SelectedItem as ApproverItem)?.User.WindowsAccount;
    public string? ApproverName => (_approver.SelectedItem as ApproverItem)?.User.DisplayName;
    public string? MfgApprover => _mfg.SelectedItem as string;
    public string ChangeDescription => _description.Text.Trim();

    private sealed record ApproverItem(UserRow User)
    {
        public override string ToString() => $"{User.DisplayName}  ({User.WindowsAccount})";
    }
}
