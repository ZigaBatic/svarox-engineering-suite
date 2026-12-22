using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Inventor;
using SEM.Calculators;
using SEM.Calculators.Link;
using SEM.Core;
using SEM.Database;
using SEM.Logging;
using Color = System.Drawing.Color;
using TextBox = System.Windows.Forms.TextBox;
using ModelDimension = SEM.Calculators.Link.ModelDimension;

namespace SEM.Inventor.AddIn;

/// <summary>
/// Pomočnik za povezovanje kot linka s parametri kalkulatorja (05b-2a, D40). Okno je nemodalno (model se lahko vrti),
/// našteje kote (modelne parametre) odprtega kosa/sestava, osvetli izbrano koto, pokaže shemo linka v KS člena
/// z označeno mero, predlaga imena po vrednostih iz izračuna ali Excela in ob potrditvi koto poveže
/// (uporabniški parameter + izraz kote). Dokument se samo posodobi – shrani uporabnik.
/// </summary>
internal static class LinkDimensionCommands
{
    private static LinkDimensionForm? _open;

    public static void Show(AddInContext context)
    {
        var inv = context.Inventor;
        if (_open is { IsDisposed: false })
        {
            _open.Activate();
            return;
        }
        var doc = inv.ActiveDocument;
        if (doc is null || (doc.DocumentType != DocumentTypeEnum.kPartDocumentObject && doc.DocumentType != DocumentTypeEnum.kAssemblyDocumentObject))
        {
            Dialogs.Warning("Odpri kos ali sestav linka (skelet) in poskusi znova.");
            return;
        }
        if (!doc.IsModifiable)
        {
            Dialogs.Warning($"Dokumenta {doc.DisplayName} ni mogoče spreminjati (samo za branje ali knjižnica).");
            return;
        }
        _open = new LinkDimensionForm(context, doc);
        _open.FormClosed += (_, _) => { _open?.Dispose(); _open = null; };
        _open.Show(Dialogs.OwnerOf(inv.MainFrameHWND));
    }

    /// <summary>Kota (modelni parameter z dolžinsko enoto) z mestom uporabe.</summary>
    internal sealed record Dimension(string Name, double ValueMm, double ValueDb, string Expression, string Where,
        PlanarSketch? Sketch, DimensionConstraint? Constraint)
    {
        /// <summary>Ime parametra kalkulatorja, če je kota že povezana (izraz = ime iz D40).</summary>
        public string? LinkedTo => LinkParameterNames.IsKnown(Expression.Trim()) ? Expression.Trim() : null;
    }

    internal static Parameters ParametersOf(Document doc) => doc switch
    {
        PartDocument p => p.ComponentDefinition.Parameters,
        AssemblyDocument a => a.ComponentDefinition.Parameters,
        _ => throw new InvalidOperationException("Ni kos ali sestav."),
    };

    private static PlanarSketches? SketchesOf(Document doc) => doc switch
    {
        PartDocument p => p.ComponentDefinition.Sketches,
        AssemblyDocument a => a.ComponentDefinition.Sketches,
        _ => null,
    };

    /// <summary>Modelni parametri z dolžinsko enoto; kote skic dobijo skico in omejitev (za osvetlitev).</summary>
    internal static List<Dimension> ReadDimensions(Document doc)
    {
        var uom = doc.UnitsOfMeasure;
        var sketchOf = new Dictionary<string, (PlanarSketch Sketch, DimensionConstraint Constraint)>(StringComparer.Ordinal);
        if (SketchesOf(doc) is { } sketches)
            foreach (PlanarSketch s in sketches)
                foreach (DimensionConstraint dc in s.DimensionConstraints)
                {
                    if (dc.Driven) continue; // referenčne kote nimajo modelnega parametra
                    try { sketchOf.TryAdd(dc.Parameter.Name, (s, dc)); } catch { /* kota brez parametra */ }
                }

        var list = new List<Dimension>();
        foreach (Parameter p in ParametersOf(doc).ModelParameters)
        {
            if (LengthMm(uom, p) is not { } mm) continue;
            var found = sketchOf.TryGetValue(p.Name, out var sk);
            list.Add(new(p.Name, mm, Convert.ToDouble(p.Value), p.Expression, found ? $"skica: {sk.Sketch.Name}" : "značilka / omejitev",
                found ? sk.Sketch : null, found ? sk.Constraint : null));
        }
        return list;
    }

    /// <summary>Uporabniški parametri z dolžinsko enoto [mm].</summary>
    internal static Dictionary<string, double> ReadUserParameters(Document doc)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (Parameter p in ParametersOf(doc).UserParameters)
            if (LengthMm(doc.UnitsOfMeasure, p) is { } mm) result[p.Name] = mm;
        return result;
    }

    /// <summary>Vrednost v mm, če ima parameter dolžinsko enoto (sicer null). Value je v enotah baze (cm).</summary>
    private static double? LengthMm(UnitsOfMeasure uom, Parameter p)
    {
        try
        {
            uom.ConvertUnits(1.0, p.get_Units(), "mm"); // izjema, če enota ni dolžina
            return uom.ConvertUnits(Convert.ToDouble(p.Value), UnitsTypeEnum.kDatabaseLengthUnits, UnitsTypeEnum.kMillimeterLengthUnits);
        }
        catch
        {
            return null;
        }
    }

    internal sealed class NullAudit : IAuditTrail
    {
        public static readonly NullAudit Instance = new();
        public void Record(AuditEvent auditEvent) { }
    }
}

/// <summary>Okno pomočnika: seznam kot levo, shema linka desno.</summary>
internal sealed class LinkDimensionForm : Form
{
    private const string Module = AddInContext.Module;
    private readonly AddInContext _context;
    private readonly Document _doc;
    private readonly HighlightSet? _highlight;
    private readonly Dictionary<PlanarSketch, bool> _shownSketches = [];
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
    };
    private readonly SchematicPanel _schematic = new() { Dock = DockStyle.Fill };
    private readonly Label _source = new() { AutoSize = true, Text = "Shema: nevtralni primer. Za predloge naloži izračun ali Excel.", Padding = new Padding(0, 6, 0, 0) };
    private readonly CheckBox _onlyUnlinked = new() { Text = "Samo nepovezane kote", AutoSize = true, Checked = true };
    private readonly CheckBox _showSketch = new() { Text = "Pokaži skico izbrane kote (ob zaprtju se vidnost povrne)", AutoSize = true };
    private readonly Label _status = new() { AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
    private List<LinkDimensionCommands.Dimension> _dims = [];
    private IReadOnlyList<GeometryParameter> _reference = [];
    private IReadOnlyDictionary<string, string> _suggestions = new Dictionary<string, string>();
    private readonly Dictionary<string, string> _targets = new(StringComparer.Ordinal);

    public LinkDimensionForm(AddInContext context, Document doc)
    {
        _context = context;
        _doc = doc;
        Text = $"SVAROX – kote linka: {doc.DisplayName}";
        Size = new Size(1400, 760);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        MinimizeBox = false;
        try
        {
            _highlight = doc.CreateHighlightSet();
            _highlight.Color = context.Inventor.TransientObjects.CreateColor(255, 140, 0);
        }
        catch (Exception ex) { context.Logger.Warning(Module, "LinkDimensions", $"HighlightSet: {ex.Message}"); }

        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "Kota", ReadOnly = true, Width = 70 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Value", HeaderText = "Vrednost [mm]", ReadOnly = true, Width = 90, DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight } });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Where", HeaderText = "Kje", ReadOnly = true, Width = 140 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Linked", HeaderText = "Povezana z", ReadOnly = true, Width = 120 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Suggestion", HeaderText = "Predlog", ReadOnly = true, Width = 120 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Target", HeaderText = "Poveži s parametrom", Width = 130, DefaultCellStyle = { BackColor = Color.FromArgb(255, 252, 230) } });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Description", HeaderText = "Pomen", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _grid.SelectionChanged += (_, _) => SelectionChanged();
        _grid.EditingControlShowing += (_, e) =>
        {
            if (e.Control is TextBox box)
            {
                var names = new AutoCompleteStringCollection();
                names.AddRange(LinkParameterNames.All.Select(n => n.Name).ToArray());
                box.AutoCompleteCustomSource = names;
                box.AutoCompleteSource = AutoCompleteSource.CustomSource;
                box.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            }
        };
        _grid.CellEndEdit += (_, e) =>
        {
            var row = _grid.Rows[e.RowIndex];
            if (row.Cells["Name"].Value is not string name) return;
            var value = (row.Cells["Target"].Value as string)?.Trim() ?? "";
            if (value.Length == 0) _targets.Remove(name); else _targets[name] = value;
            row.Cells["Description"].Value = Describe(ParameterOf(name));
            SelectionChanged();
            UpdateStatus();
        };

        var fromRecord = new Button { Text = "Iz izračuna …", AutoSize = true };
        fromRecord.Click += (_, _) => Guard(LoadFromRecord);
        var fromExcel = new Button { Text = "Iz Excela …", AutoSize = true };
        fromExcel.Click += (_, _) => Guard(LoadFromExcel);
        var take = new Button { Text = "Prevzemi predloge", AutoSize = true };
        take.Click += (_, _) => { foreach (var (d, t) in _suggestions) _targets.TryAdd(d, t); Fill(); };
        var refresh = new Button { Text = "Osveži", AutoSize = true };
        refresh.Click += (_, _) => Guard(Reload);
        _onlyUnlinked.CheckedChanged += (_, _) => Fill();
        _showSketch.CheckedChanged += (_, _) => SelectionChanged();

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6), WrapContents = true };
        top.Controls.AddRange([fromRecord, fromExcel, take, refresh, _source]);
        var options = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 0, 6, 0) };
        options.Controls.AddRange([_onlyUnlinked, _showSketch]);

        var link = new Button { Text = "Poveži", AutoSize = true };
        link.Click += (_, _) => Guard(LinkSelected);
        var close = new Button { Text = "Zapri", AutoSize = true };
        close.Click += (_, _) => Close();
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        bottom.Controls.AddRange([close, link, _status]);

        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 760, FixedPanel = FixedPanel.None };
        split.Panel1.Controls.Add(_grid);
        split.Panel2.Controls.Add(_schematic);
        Controls.Add(split);
        Controls.Add(options);
        Controls.Add(top);
        Controls.Add(bottom);
        Load += (_, _) => split.SplitterDistance = (int)(ClientSize.Width * 0.55);

        _schematic.Document = LinkInputDocument.Example();
        Guard(Reload);
    }

    private static string Describe(string? name) =>
        name is null ? "" : LinkParameterNames.All.FirstOrDefault(n => n.Name == name)?.Description ?? "";

    /// <summary>Ime parametra, ki ga vrstica predstavlja: izbrano za povezavo, obstoječa povezava ali predlog.</summary>
    private string? ParameterOf(string dimension) =>
        _targets.TryGetValue(dimension, out var t) ? t
        : _dims.FirstOrDefault(d => d.Name == dimension)?.LinkedTo
        ?? (_suggestions.TryGetValue(dimension, out var s) ? s : null);

    /// <summary>Ukaz okna; napaka (npr. dokument zaprt) ne sesuje Inventorja.</summary>
    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            _context.Logger.Error(Module, "LinkDimensions", "Napaka v pomočniku kot.", ex);
            Dialogs.Warning($"Napaka: {ex.Message}\n\nJe dokument {Text} še odprt? Zapri okno in ga odpri znova.");
        }
    }

    private void Reload()
    {
        _dims = LinkDimensionCommands.ReadDimensions(_doc);
        _suggestions = _reference.Count == 0
            ? new Dictionary<string, string>()
            : LinkParameterNames.Suggest(_dims.Where(d => d.LinkedTo is null).Select(d => new ModelDimension(d.Name, d.ValueMm)), _reference, [], oneToOne: false);
        Fill();
    }

    private void Fill()
    {
        _grid.Rows.Clear();
        foreach (var d in _dims)
        {
            if (_onlyUnlinked.Checked && d.LinkedTo is not null) continue;
            var suggestion = _suggestions.TryGetValue(d.Name, out var s) ? s : "";
            var target = _targets.TryGetValue(d.Name, out var t) ? t : "";
            var i = _grid.Rows.Add(d.Name, d.ValueMm.ToString("0.####"), d.Where, d.LinkedTo ?? "", suggestion, target, Describe(ParameterOf(d.Name)));
            if (d.LinkedTo is not null) _grid.Rows[i].DefaultCellStyle.ForeColor = Color.DarkGreen;
        }
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        var linked = _dims.Count(d => d.LinkedTo is not null);
        _status.Text = $"Kot: {_dims.Count}, povezanih: {linked}, predlogov: {_suggestions.Count}, za povezavo: {_targets.Count}";
    }

    private void SelectionChanged()
    {
        var name = _grid.CurrentRow?.Cells["Name"].Value as string;
        _schematic.Highlight = name is null ? null : ParameterOf(name);
        if (_highlight is null) return;
        try
        {
            _highlight.Clear();
            var d = name is null ? null : _dims.FirstOrDefault(x => x.Name == name);
            if (d?.Sketch is null || d.Constraint is null) return;
            if (_showSketch.Checked && !d.Sketch.Visible)
            {
                _shownSketches.TryAdd(d.Sketch, false);
                d.Sketch.Visible = true;
            }
            _highlight.AddItem(d.Constraint);
        }
        catch (Exception ex) { _context.Logger.Warning(Module, "LinkDimensions", $"Osvetlitev: {ex.Message}"); }
    }

    private void LoadFromRecord()
    {
        var probe = DatabaseProbe.Probe(_context.DatabaseFile);
        if (!probe.Ok)
        {
            Dialogs.Warning($"Register ni dosegljiv. {probe.Error}");
            return;
        }
        var svc = new CalculationService(new SqliteDatabaseProvider(_context.DatabaseFile, readOnly: true), LinkDimensionCommands.NullAudit.Instance);
        var records = svc.RecordsOf(LinkCalculatorInfo.CalculatorCode);
        if (records.Count == 0)
        {
            Dialogs.Info("V registru ni shranjenih izračunov linka. Shrani izračun v Engineering Managerju ali uporabi »Iz Excela …«.");
            return;
        }
        using var pick = new Form { Text = "Izračun linka", Size = new Size(620, 420), StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false };
        var list = new ListBox { Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f) };
        foreach (var r in records) list.Items.Add($"{r.CalculationNumber,-16} {r.CreatedAt[..Math.Min(16, r.CreatedAt.Length)],-17} {r.Note}");
        list.SelectedIndex = 0;
        var ok = new Button { Text = "Izberi", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom };
        list.DoubleClick += (_, _) => { pick.DialogResult = DialogResult.OK; };
        pick.Controls.Add(list);
        pick.Controls.Add(ok);
        pick.AcceptButton = ok;
        if (pick.ShowDialog(this) != DialogResult.OK || list.SelectedIndex < 0) return;
        var record = records[list.SelectedIndex];
        SetReference(LinkInputDocument.Parse(record.InputsJson ?? "{}"), $"izračun {record.CalculationNumber}");
    }

    private void LoadFromExcel()
    {
        using var dialog = new OpenFileDialog { Filter = "Excel (*.xlsx)|*.xlsx", Title = "Excel generic_3D_link_geometry (samo branje)" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var r = LinkExcelImporter.Read(dialog.FileName);
        if (r.Document is null || r.Errors.Count > 0)
        {
            Dialogs.Warning("Uvoz iz Excela ni uspel:\n" + string.Join("\n", r.Errors));
            return;
        }
        SetReference(r.Document, $"Excel {System.IO.Path.GetFileName(dialog.FileName)}");
    }

    private void SetReference(LinkInputDocument document, string label)
    {
        _reference = LinkCalculation.Geometry(document.ToInput());
        _schematic.Document = document;
        _source.Text = $"Predlogi in shema: {label} ({_reference.Count} parametrov).";
        Reload();
    }

    private void LinkSelected()
    {
        _grid.EndEdit();
        var links = _targets
            .Select(t => (_dims.FirstOrDefault(d => d.Name == t.Key), t.Value))
            .Where(x => x.Item1 is not null && x.Item1.LinkedTo != x.Value)
            .Select(x => (Dim: x.Item1!, Target: x.Value))
            .ToList();
        if (links.Count == 0)
        {
            Dialogs.Info("Ni izbranih povezav. Vpiši ime v stolpec »Poveži s parametrom« ali klikni »Prevzemi predloge«.");
            return;
        }
        var user = LinkDimensionCommands.ReadUserParameters(_doc);
        var errors = LinkParameterNames.ValidateLinks(
            links.Select(l => new DimensionLink(l.Dim.Name, l.Dim.ValueMm, l.Dim.Expression, l.Target)).ToList(),
            user, _dims.Select(d => d.Name));
        if (errors.Count > 0)
        {
            Dialogs.Warning("Povezava ni mogoča:\n\n" + string.Join("\n", errors));
            return;
        }
        var created = links.Select(l => l.Target).Distinct().Where(t => !user.ContainsKey(t)).ToList();
        var text = string.Join("\n", links.Select(l => $"{l.Dim.Name} ({l.Dim.ValueMm:0.####} mm) → {l.Target}{(created.Contains(l.Target) ? "  [nov parameter]" : "")}"));
        if (!Dialogs.Confirm($"Povežem {links.Count} kot v {_doc.DisplayName}?\n\n{text}\n\nVrednosti kot ostanejo enake. Dokument se posodobi, shraniš ga sam. Razveljavitev: Undo v Inventorju."))
            return;

        var inv = _context.Inventor;
        using var op = _context.Logger.BeginOperation(Module, "LinkParameterLink");
        var tx = inv.TransactionManager.StartTransaction((_Document)_doc, "SVAROX: povezovanje kot linka");
        try
        {
            var ps = LinkDimensionCommands.ParametersOf(_doc);
            foreach (var name in created)
            {
                var first = links.First(l => l.Target == name).Dim;
                ps.UserParameters.AddByValue(name, first.ValueDb, "mm");
            }
            foreach (var (dim, target) in links)
                ps.ModelParameters[dim.Name].Expression = target;
            _doc.Update();
            tx.End();
        }
        catch (Exception ex)
        {
            tx.Abort();
            op.Fail(ex.Message);
            Dialogs.Warning($"Povezovanje ni uspelo, spremembe so razveljavljene.\n\n{ex.Message}");
            Reload();
            return;
        }
        var summary = links.Select(l => new { Dimension = l.Dim.Name, l.Target, l.Dim.ValueMm }).ToList();
        op.Complete($"{_doc.FullFileName}: {string.Join(", ", links.Select(l => $"{l.Dim.Name}→{l.Target}"))}; novi: {string.Join(", ", created)}");
        _context.Audit(new AuditEvent(Module, "LINK_PARAM_LINK", "OK")
        {
            EntityType = "Document",
            Details = new { Document = _doc.FullFileName, Links = summary, Created = created },
        });
        _targets.Clear();
        Reload();
        Dialogs.Info($"Povezanih kot: {links.Count}, novih parametrov: {created.Count}. Dokument je posodobljen – shrani ga v Inventorju.");
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        try
        {
            _highlight?.Clear();
            _highlight?.Delete();
            foreach (var (sketch, visible) in _shownSketches) sketch.Visible = visible;
        }
        catch (Exception ex) { _context.Logger.Warning(Module, "LinkDimensions", $"Zapiranje: {ex.Message}"); }
        base.OnFormClosed(e);
    }
}

/// <summary>
/// Kotirana skica linka (D40): kote kot na risbi (pomožne črte, kotne črte s puščicami, ime = vrednost), vse v KS člena
/// z izhodiščem na sredini. Brez izbire ali pri meri telesa: telo XZ in YZ. Pri meri kontakta: položaj kontakta
/// (Ref od izhodišča), detajl kontakta (mere od točke R) in YZ (dY). Izbrana mera je rdeča.
/// </summary>
internal sealed class SchematicPanel : Panel
{
    private LinkSchematic? _schematic;
    private string? _highlight;
    private static readonly Color Ink = Color.FromArgb(55, 55, 55);
    private static readonly Color ContactInk = Color.FromArgb(0, 100, 190);
    private static readonly Color Faint = Color.FromArgb(200, 205, 212);

    public SchematicPanel()
    {
        DoubleBuffered = true;
        BackColor = Color.White;
        ResizeRedraw = true;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public LinkInputDocument? Document
    {
        set { _schematic = value is null ? null : LinkSchematic.Build(value); Invalidate(); }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? Highlight
    {
        get => _highlight;
        set { _highlight = value; Invalidate(); }
    }

    private sealed record Frame(string Title, SchematicView View, List<SchematicShape> Shapes, List<SchematicDimension> Dims,
        List<SchematicShape> Context, bool ShowOrigin, (double H, double V)? LocalOrigin = null);

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        if (_schematic is null) return;
        using var titleFont = new Font("Segoe UI", 10f, FontStyle.Bold);
        using var note = new Font("Segoe UI", 8.5f);

        var dim = _highlight is null ? null : _schematic.Dimensions.FirstOrDefault(d => d.Parameter == _highlight);
        var group = dim?.Group ?? "Body";
        var title = _highlight is null ? "Izberi koto – njena mera se na skici označi rdeče"
            : $"{_highlight}: {LinkParameterNames.All.FirstOrDefault(n => n.Name == _highlight)?.Description}" + (dim is null ? "  (ni na skici)" : "");
        g.DrawString(title, titleFont, Brushes.Black, 8, 6);
        g.DrawString("KS člena: izhodišče 0 na sredini. Položaji (Z_…, Ref_X, Ref_Z) od izhodišča, mere kontakta od njegove točke R. Slot: obris, limiter: poln.",
            note, Brushes.Gray, new RectangleF(8, 26, Width - 16, 34));

        var all = _schematic;
        var body = all.Shapes.Where(s => s.Group == "Body").ToList();
        List<Frame> frames;
        if (group == "Body")
        {
            frames =
            [
                new("Telo – pogled XZ", SchematicView.XZ, body.Where(s => s.View == SchematicView.XZ).ToList(),
                    all.Dimensions.Where(d => d.Group == "Body" && d.View == SchematicView.XZ).ToList(), [], true),
                new("Telo – pogled YZ", SchematicView.YZ, body.Where(s => s.View == SchematicView.YZ).ToList(),
                    all.Dimensions.Where(d => d.Group == "Body" && d.View == SchematicView.YZ).ToList(), [], true),
            ];
        }
        else
        {
            var contact = all.Shapes.Where(s => s.Group == group).ToList();
            var refPoint = contact.FirstOrDefault(s => s.Reference)?.Points[0];
            var origin = all.Dimensions.FirstOrDefault(d => d.Group == group && d.Overview)?.B;
            frames =
            [
                new($"Položaj {group} (XZ)", SchematicView.XZ,
                    body.Where(s => s.View == SchematicView.XZ).Concat(all.Shapes.Where(s => s.Reference)).ToList(),
                    all.Dimensions.Where(d => d.Group == group && d.Overview).ToList(), [], true),
                new($"{group} – detajl (XZ), mere od točke R", SchematicView.XZ, contact.Where(s => s.View == SchematicView.XZ).ToList(),
                    all.Dimensions.Where(d => d.Group == group && !d.Overview && d.View == SchematicView.XZ).ToList(),
                    body.Where(s => s.View == SchematicView.XZ).ToList(), false, origin ?? refPoint),
                new($"{group} – pogled YZ", SchematicView.YZ,
                    body.Where(s => s.View == SchematicView.YZ).Concat(contact.Where(s => s.View == SchematicView.YZ)).ToList(),
                    all.Dimensions.Where(d => (d.Group == group && d.View == SchematicView.YZ) || d.Parameter == "Thickness").ToList(), [], true),
            ];
        }

        var weights = frames.Count == 2 ? new[] { 0.42f, 0.58f } : new[] { 0.26f, 0.46f, 0.28f };
        var area = new RectangleF(6, 62, Width - 12, Height - 68);
        var x = area.X;
        for (var i = 0; i < frames.Count; i++)
        {
            var w = area.Width * weights[i];
            DrawFrame(g, frames[i], new RectangleF(x, area.Y, w - 6, area.Height), group);
            x += w;
        }
    }

    private void DrawFrame(Graphics g, Frame f, RectangleF area, string group)
    {
        using var font = new Font("Segoe UI", 8f);
        using var bold = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        g.DrawString(f.Title, bold, Brushes.Black, area.X, area.Y);
        var inner = new RectangleF(area.X, area.Y + 18, area.Width, area.Height - 18);
        using (var frame = new Pen(Color.FromArgb(225, 225, 225))) g.DrawRectangle(frame, inner.X, inner.Y, inner.Width - 1, inner.Height - 1);

        // obseg: liki, točke kot in kotne črte (ne kontekst)
        var pts = new List<(double H, double V)>();
        pts.AddRange(f.Shapes.SelectMany(s => s.Points));
        foreach (var d in f.Dims)
        {
            pts.Add(d.A); pts.Add(d.B);
            if (!d.TextOnly) pts.Add(d.Direction == DimensionDirection.Horizontal ? (d.A.H, d.Line) : (d.Line, d.A.V));
        }
        if (f.ShowOrigin) pts.Add((0, 0));
        if (f.LocalOrigin is { } lo) pts.Add(lo);
        if (pts.Count == 0) return;
        double minH = pts.Min(p => p.H), maxH = pts.Max(p => p.H), minV = pts.Min(p => p.V), maxV = pts.Max(p => p.V);
        var spanH = Math.Max(maxH - minH, 1e-3);
        var spanV = Math.Max(maxV - minV, 1e-3);
        const float margin = 95; // prostor za napise
        var scale = (float)Math.Min((inner.Width - 2 * margin) / spanH, (inner.Height - 2 * margin) / spanV);
        var ox = inner.X + (inner.Width - (float)spanH * scale) / 2;
        var oy = inner.Y + (inner.Height - (float)spanV * scale) / 2;
        PointF P((double H, double V) p) => new(ox + (float)(p.H - minH) * scale, oy + (float)(maxV - p.V) * scale);

        var state = g.Save();
        g.SetClip(inner);

        // osi skozi izhodišče in lokalna os skozi R
        using (var axisPen = new Pen(Color.FromArgb(140, 150, 255)) { DashStyle = DashStyle.DashDot })
        {
            if (f.ShowOrigin)
            {
                g.DrawLine(axisPen, inner.X, P((0, 0)).Y, inner.Right, P((0, 0)).Y);
                g.DrawLine(axisPen, P((0, 0)).X, inner.Y, P((0, 0)).X, inner.Bottom);
                var o = P((0, 0));
                g.FillEllipse(Brushes.Blue, o.X - 3.5f, o.Y - 3.5f, 7, 7);
                g.DrawString("0", font, Brushes.Blue, o.X + 4, o.Y + 2);
                g.DrawString(f.View == SchematicView.XZ ? "X" : "Y", font, Brushes.Blue, inner.Right - 14, o.Y - 15);
                g.DrawString("Z", font, Brushes.Blue, o.X + 4, inner.Y + 2);
            }
            if (f.LocalOrigin is { } r)
            {
                var rp = P(r);
                g.DrawLine(axisPen, inner.X, rp.Y, inner.Right, rp.Y);
                g.DrawLine(axisPen, rp.X, inner.Y, rp.X, inner.Bottom);
                g.FillEllipse(Brushes.Blue, rp.X - 3.5f, rp.Y - 3.5f, 7, 7);
                g.DrawString("R", bold, Brushes.Blue, rp.X + 4, rp.Y + 2);
            }
        }

        foreach (var s in f.Context) DrawShape(g, s, P, Faint, 1f);
        foreach (var s in f.Shapes)
        {
            var color = s.Group == "Body" ? Color.Black : s.Group == group ? ContactInk : Color.FromArgb(150, 170, 190);
            DrawShape(g, s, P, color, s.Group == group || s.Group == "Body" ? 1.8f : 1f);
            if (s.Reference && s.Group != group)
                g.DrawString(s.Group, font, Brushes.SlateGray, P(s.Points[0]).X + 5, P(s.Points[0]).Y - 6);
        }

        foreach (var d in f.Dims.OrderBy(d => d.Parameter == _highlight))
            DrawDimension(g, d, P, d.Parameter == _highlight, font, bold, inner);
        g.Restore(state);
    }

    private static void DrawShape(Graphics g, SchematicShape s, Func<(double H, double V), PointF> P, Color color, float width)
    {
        var points = s.Points.Select(P).ToArray();
        using var pen = new Pen(color, width);
        using var brush = new SolidBrush(color);
        if (s.Marker) foreach (var m in points) g.FillRectangle(brush, m.X - 3f, m.Y - 3f, 6, 6);
        else if (s.Filled && points.Length > 2) g.FillPolygon(brush, points);
        else if (s.Closed && points.Length > 2) g.DrawPolygon(pen, points);
        else if (points.Length > 1) g.DrawLines(pen, points);
    }

    private static void DrawDimension(Graphics g, SchematicDimension d, Func<(double H, double V), PointF> P, bool selected,
        Font font, Font bold, RectangleF inner)
    {
        var color = selected ? Color.Red : Ink;
        var label = $"{d.Parameter} = {d.Value:0.###}";
        var f = selected ? bold : font;
        using var brush = new SolidBrush(color);
        var size = g.MeasureString(label, f);
        if (d.TextOnly)
        {
            var at = P(d.A);
            DrawLabel(g, label, f, brush, new PointF(at.X + 8, at.Y + 6), size, inner);
            return;
        }
        var horizontal = d.Direction == DimensionDirection.Horizontal;
        var a = P(d.A);
        var b = P(d.B);
        var line = horizontal ? P((0, d.Line)).Y : P((d.Line, 0)).X;
        var a2 = horizontal ? new PointF(a.X, line) : new PointF(line, a.Y);
        var b2 = horizontal ? new PointF(b.X, line) : new PointF(line, b.Y);
        using var thin = new Pen(selected ? Color.Red : Color.FromArgb(150, 150, 150), selected ? 1.2f : 0.8f);
        // pomožne črte (malo čez kotno črto)
        g.DrawLine(thin, a, Beyond(a, a2, 4));
        g.DrawLine(thin, b, Beyond(b, b2, 4));
        var length = horizontal ? Math.Abs(b2.X - a2.X) : Math.Abs(b2.Y - a2.Y);
        using var pen = new Pen(color, selected ? 2f : 1f);
        if (length < 1)
        {
            // ničelna mera: samo napis ob točki
            DrawLabel(g, label, f, brush, new PointF(a2.X - size.Width / 2, a2.Y + (horizontal ? 3 : 8)), size, inner);
            return;
        }
        using var cap = new AdjustableArrowCap(3.5f, 5f);
        if (length > 18) { pen.CustomStartCap = cap; pen.CustomEndCap = cap; }
        g.DrawLine(pen, a2, b2);
        var mid = new PointF((a2.X + b2.X) / 2, (a2.Y + b2.Y) / 2);
        if (horizontal)
            DrawLabel(g, label, f, brush, new PointF(mid.X - size.Width / 2, mid.Y - size.Height - 1), size, inner);
        else if (size.Width > length + 8)
        {
            // kratka navpična kota: napis vodoravno ob kotni črti (na zunanji strani)
            var outside = line >= (a.X + b.X) / 2;
            DrawLabel(g, label, f, brush, new PointF(outside ? mid.X + 5 : mid.X - size.Width - 5, mid.Y - size.Height / 2), size, inner);
        }
        else
        {
            // navpična kota: napis zasukan ob kotni črti
            var st = g.Save();
            g.TranslateTransform(mid.X - 2, mid.Y);
            g.RotateTransform(-90);
            g.DrawString(label, f, brush, -size.Width / 2, -size.Height);
            g.Restore(st);
        }
    }

    private static PointF Beyond(PointF from, PointF to, float extra)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var len = (float)Math.Sqrt(dx * dx + dy * dy);
        return len < 0.5f ? to : new PointF(to.X + dx / len * extra, to.Y + dy / len * extra);
    }

    private static void DrawLabel(Graphics g, string text, Font font, Brush brush, PointF at, SizeF size, RectangleF inner)
    {
        at.X = Math.Max(inner.X + 2, Math.Min(at.X, inner.Right - size.Width - 2));
        at.Y = Math.Max(inner.Y + 2, Math.Min(at.Y, inner.Bottom - size.Height - 2));
        g.FillRectangle(Brushes.White, at.X - 1, at.Y, size.Width + 2, size.Height);
        g.DrawString(text, font, brush, at);
    }
}
