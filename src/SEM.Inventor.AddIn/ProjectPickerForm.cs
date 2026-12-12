using System.Drawing;
using System.Windows.Forms;
using SEM.Database;

namespace SEM.Inventor.AddIn;

/// <summary>Izbira projekta iz registra (03b): iskanje po številki, nazivu, stranki; zaključeni na zahtevo.</summary>
internal sealed class ProjectPickerForm : Form
{
    private readonly Func<bool, IReadOnlyList<ProjectListRow>> _load;
    private readonly string? _activeProjectId;
    private readonly TextBox _search = new() { Dock = DockStyle.Fill, PlaceholderText = "Išči po številki, nazivu ali stranki" };
    private readonly CheckBox _closed = new() { Text = "Prikaži zaključene in arhivirane", AutoSize = true, Dock = DockStyle.Right };
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, GridLines = true,
    };
    private readonly Button _open = new() { Text = "Odpri projekt", AutoSize = true, DialogResult = DialogResult.OK, Enabled = false };
    private IReadOnlyList<ProjectListRow> _projects = [];

    public ProjectPickerForm(Func<bool, IReadOnlyList<ProjectListRow>> load, string? activeProjectId)
    {
        _load = load;
        _activeProjectId = activeProjectId;
        Text = "SVAROX – Odpri projekt";
        Size = new Size(900, 560);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;

        _list.Columns.Add("Številka", 100);
        _list.Columns.Add("Naziv", 300);
        _list.Columns.Add("Skupina", 120);
        _list.Columns.Add("Stranka", 180);
        _list.Columns.Add("Status", 110);

        var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 34, ColumnCount = 2, Padding = new Padding(6, 6, 6, 0) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(_search, 0, 0);
        top.Controls.Add(_closed, 1, 0);

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 42, Padding = new Padding(6) };
        var cancel = new Button { Text = "Prekliči", AutoSize = true, DialogResult = DialogResult.Cancel };
        bottom.Controls.Add(cancel);
        bottom.Controls.Add(_open);
        var note = new Label
        {
            Text = "Aktivacija zahteva, da so v Inventorju zaprti vsi dokumenti. Privzeti projekt Inventorja se ne spremeni.",
            AutoSize = true, Padding = new Padding(0, 8, 20, 0),
        };
        bottom.Controls.Add(note);

        var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6) };
        middle.Controls.Add(_list);
        Controls.Add(middle);
        Controls.Add(top);
        Controls.Add(bottom);
        AcceptButton = _open;
        CancelButton = cancel;

        _search.TextChanged += (_, _) => Fill();
        _closed.CheckedChanged += (_, _) => Reload();
        _list.SelectedIndexChanged += (_, _) => _open.Enabled = _list.SelectedItems.Count == 1;
        _list.DoubleClick += (_, _) => { if (_list.SelectedItems.Count == 1) { DialogResult = DialogResult.OK; Close(); } };
        Reload();
    }

    public ProjectListRow? Selected => _list.SelectedItems.Count == 1 ? (ProjectListRow)_list.SelectedItems[0].Tag! : null;

    private void Reload()
    {
        _projects = _load(_closed.Checked);
        Fill();
    }

    private void Fill()
    {
        var q = _search.Text.Trim();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var p in _projects.Where(p => q.Length == 0
                     || p.ProjectNumber.Contains(q, StringComparison.OrdinalIgnoreCase)
                     || p.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                     || (p.CustomerName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)))
        {
            var item = new ListViewItem([p.ProjectNumber, p.Title, $"{p.GroupCode} {p.GroupName}", p.CustomerName ?? "", p.StatusName]) { Tag = p };
            if (p.ProjectID == _activeProjectId)
            {
                item.Font = new Font(_list.Font, FontStyle.Bold);
                item.SubItems[4].Text += " (aktiven v Inventorju)";
            }
            _list.Items.Add(item);
        }
        _list.EndUpdate();
        _open.Enabled = false;
    }
}
