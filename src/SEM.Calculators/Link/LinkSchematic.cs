namespace SEM.Calculators.Link;

/// <summary>Pogled sheme: XZ (vodoravno X) ali YZ (vodoravno Y); navpično vedno Z.</summary>
public enum SchematicView { XZ, YZ }

/// <summary>Smer kote: vodoravna (meri vodoravno razdaljo) ali navpična (meri Z).</summary>
public enum DimensionDirection { Horizontal, Vertical }

/// <summary>
/// Lik sheme (obris telesa, slot, limiter, V-slot, referenčna točka). Koordinate v KS člena [mm].
/// <see cref="Group"/>: "Body" ali Id kontakta (SL01, VS02 …).
/// </summary>
public sealed record SchematicShape(SchematicView View, (double H, double V)[] Points, bool Closed, string Group,
    bool Filled = false, bool Marker = false, bool Reference = false);

/// <summary>
/// Kota kot na risbi: meri razdaljo med točkama A in B (KS člena) v smeri <see cref="Direction"/>; kotna črta leži na
/// koordinati <see cref="Line"/> (pri vodoravni koti V, pri navpični H), pomožne črte vodijo od A in B do nje.
/// <see cref="Overview"/> = kota položaja kontakta (Ref) – riše se v pregledu, ne v detajlu.
/// <see cref="TextOnly"/> = mera brez geometrije (samo napis ob A).
/// </summary>
public sealed record SchematicDimension(SchematicView View, string Group, (double H, double V) A, (double H, double V) B,
    DimensionDirection Direction, double Line, string Parameter, double Value, bool Overview = false, bool TextOnly = false);

/// <summary>
/// Kotirana skica linka za pomočnika kot (D40): telo (profil XZ P1..P6 in YZ) ter kontakti na mestu prve instance,
/// vse v koordinatnem sistemu člena z izhodiščem na sredini (Excel V8.38 Geometry_3D / Calculator). Položaji
/// (Z_*, Ref_X, Ref_Z) se merijo od izhodišča; mere kontakta od njegove referenčne točke R.
/// </summary>
public sealed record LinkSchematic(IReadOnlyList<SchematicShape> Shapes, IReadOnlyList<SchematicDimension> Dimensions)
{
    public static LinkSchematic Build(LinkInputDocument doc)
    {
        var shapes = new List<SchematicShape>();
        var dims = new List<SchematicDimension>();
        var b = doc.Body;
        var t = Math.Max(Math.Abs(b.HeightZ), 1) * 0.07; // razmik nivojev kotnih črt telesa
        const SchematicView XZ = SchematicView.XZ, YZ = SchematicView.YZ;
        const DimensionDirection Hor = DimensionDirection.Horizontal, Ver = DimensionDirection.Vertical;

        // Telo XZ
        shapes.Add(new(XZ, b.ProfileXZ(), true, "Body"));
        var hw = b.WidthX / 2;
        var thw = b.TopWidthX / 2;
        dims.Add(new(XZ, "Body", (-hw, b.ZBottom), (hw, b.ZBottom), Hor, b.ZBottom - t, "Body_W_X", b.WidthX));
        dims.Add(new(XZ, "Body", (-thw, b.ZTop), (thw, b.ZTop), Hor, b.ZTop + t, "Top_W_X", b.TopWidthX));
        dims.Add(new(XZ, "Body", (hw, b.ZTaperXZ), (thw, b.ZTop), Ver, hw + t, "Top_Taper_H_XZ", b.TopTaperHeightXZ));
        dims.Add(new(XZ, "Body", (hw, b.ZBottom), (thw, b.ZTop), Ver, hw + 2 * t, "Body_H_Z", b.HeightZ));
        dims.Add(new(XZ, "Body", (0, 0), (-hw, b.ZBottom), Ver, -hw - t, "Z_Bottom", b.ZBottom));
        dims.Add(new(XZ, "Body", (0, 0), (-hw, b.ZTaperXZ), Ver, -hw - 2 * t, "Z_Taper_XZ", b.ZTaperXZ));
        dims.Add(new(XZ, "Body", (0, 0), (-thw, b.ZTop), Ver, -hw - 3 * t, "Z_Top", b.ZTop));

        // Telo YZ (spodaj polna širina, od Z_Taper_YZ linearno do vrha)
        var wy = b.WidthY / 2;
        var ty = b.TopWidthY / 2;
        shapes.Add(new(YZ, [(-wy, b.ZBottom), (wy, b.ZBottom), (wy, b.ZTaperYZ), (ty, b.ZTop), (-ty, b.ZTop), (-wy, b.ZTaperYZ)], true, "Body"));
        dims.Add(new(YZ, "Body", (-wy, b.ZBottom), (wy, b.ZBottom), Hor, b.ZBottom - t, "Body_W_Y", b.WidthY));
        dims.Add(new(YZ, "Body", (-ty, b.ZTop), (ty, b.ZTop), Hor, b.ZTop + t, "Top_W_Y", b.TopWidthY));
        dims.Add(new(YZ, "Body", (0, 0), (-wy, b.ZTaperYZ), Ver, -wy - t, "Z_Taper_YZ", b.ZTaperYZ));

        var thickness = doc.SlotLimiters.FirstOrDefault(s => s.Id == "SL01") ?? doc.SlotLimiters.FirstOrDefault();
        if (thickness is not null)
            dims.Add(new(YZ, "Body", (wy, (b.ZBottom + b.ZTaperYZ) / 2), (wy, (b.ZBottom + b.ZTaperYZ) / 2), Hor, b.ZBottom, "Thickness", thickness.Thickness, TextOnly: true));

        foreach (var s in doc.SlotLimiters)
        {
            var (rx, rz) = Reference(doc, s.Id);
            AddReference(s.Id, rx, rz);
            var (sx, sz) = (rx + s.SlotOffsetX, rz + s.SlotOffsetZ);
            var (lx, lz) = (rx + s.LimiterOffsetX, rz + s.LimiterOffsetZ);
            shapes.Add(new(XZ, Rect(sx, sz, s.SlotX, s.SlotZ), true, s.Id));
            shapes.Add(new(XZ, Rect(lx, lz, s.LimiterX, s.LimiterZ), true, s.Id, Filled: true));
            var span = new[] { Math.Abs(s.SlotOffsetX) + s.SlotX / 2, Math.Abs(s.LimiterOffsetX) + s.LimiterX / 2, s.SlotZ, s.LimiterZ }.Max();
            var c = Math.Max(span, 1) * 0.22; // razmik nivojev v detajlu
            var top = Math.Max(sz + s.SlotZ / 2, lz + s.LimiterZ / 2);
            var bottom = Math.Min(sz - s.SlotZ / 2, lz - s.LimiterZ / 2);
            dims.Add(new(XZ, s.Id, (sx - s.SlotX / 2, sz + s.SlotZ / 2), (sx + s.SlotX / 2, sz + s.SlotZ / 2), Hor, top + c, $"{s.Id}_Slot_X", s.SlotX));
            dims.Add(new(XZ, s.Id, (sx + s.SlotX / 2, sz - s.SlotZ / 2), (sx + s.SlotX / 2, sz + s.SlotZ / 2), Ver, sx + s.SlotX / 2 + c, $"{s.Id}_Slot_Z", s.SlotZ));
            dims.Add(new(XZ, s.Id, (rx, rz), (sx, sz), Hor, bottom - c, $"{s.Id}_Slot_Off_X", s.SlotOffsetX));
            dims.Add(new(XZ, s.Id, (rx, rz), (sx, sz), Ver, sx + s.SlotX / 2 + 2 * c, $"{s.Id}_Slot_Off_Z", s.SlotOffsetZ));
            dims.Add(new(XZ, s.Id, (lx - s.LimiterX / 2, lz + s.LimiterZ / 2), (lx + s.LimiterX / 2, lz + s.LimiterZ / 2), Hor, top + 2 * c, $"{s.Id}_Lim_X", s.LimiterX));
            dims.Add(new(XZ, s.Id, (lx - s.LimiterX / 2, lz - s.LimiterZ / 2), (lx - s.LimiterX / 2, lz + s.LimiterZ / 2), Ver, Math.Min(lx - s.LimiterX / 2, rx) - c, $"{s.Id}_Lim_Z", s.LimiterZ));
            dims.Add(new(XZ, s.Id, (rx, rz), (lx, lz), Hor, bottom - 2 * c, $"{s.Id}_Lim_Off_X", s.LimiterOffsetX));
            dims.Add(new(XZ, s.Id, (rx, rz), (lx, lz), Ver, Math.Min(lx - s.LimiterX / 2, rx) - 2 * c, $"{s.Id}_Lim_Off_Z", s.LimiterOffsetZ));
            AddDY(s.Id, rz, s.DY);
        }

        foreach (var v in doc.VSlots)
        {
            var (rx, rz) = Reference(doc, v.Id);
            AddReference(v.Id, rx, rz);
            var (ox, oz) = (rx + v.OuterX, rz + v.OuterZ);
            var (ix, iz) = (rx + v.InnerX, rz + v.InnerZ);
            shapes.Add(new(XZ, [(ox, oz), (ix, iz)], false, v.Id));
            shapes.Add(new(XZ, [(ox, oz)], false, v.Id, Marker: true));
            shapes.Add(new(XZ, [(ix, iz)], false, v.Id, Marker: true));
            var c = Math.Max(new[] { Math.Abs(v.OuterX), Math.Abs(v.OuterZ), Math.Abs(v.InnerX), Math.Abs(v.InnerZ) }.Max(), 1) * 0.15;
            var top = Math.Max(Math.Max(oz, iz), rz);
            var bottom = Math.Min(Math.Min(oz, iz), rz);
            var right = Math.Max(Math.Max(ox, ix), rx);
            var left = Math.Min(Math.Min(ox, ix), rx);
            dims.Add(new(XZ, v.Id, (rx, rz), (ox, oz), Hor, top + c, $"{v.Id}_Outer_X", v.OuterX));
            dims.Add(new(XZ, v.Id, (rx, rz), (ox, oz), Ver, right + c, $"{v.Id}_Outer_Z", v.OuterZ));
            dims.Add(new(XZ, v.Id, (rx, rz), (ix, iz), Hor, bottom - c, $"{v.Id}_Inner_X", v.InnerX));
            dims.Add(new(XZ, v.Id, (rx, rz), (ix, iz), Ver, left - c, $"{v.Id}_Inner_Z", v.InnerZ));
            dims.Add(new(XZ, v.Id, (ix, iz), (ix, iz), Hor, iz, $"{v.Id}_Inner_Dist", v.InnerDistance, TextOnly: true));
            AddDY(v.Id, rz, v.DY);
        }
        return new(shapes, dims);

        void AddReference(string id, double rx, double rz)
        {
            shapes.Add(new(XZ, [(rx, rz)], false, id, Marker: true, Reference: true));
            dims.Add(new(XZ, id, (0, 0), (rx, rz), Hor, rz + t / 2, $"{id}_Ref_X", rx, Overview: true));
            dims.Add(new(XZ, id, (0, 0), (rx, rz), Ver, b.WidthX / 2 + 3 * t, $"{id}_Ref_Z", rz, Overview: true));
        }

        void AddDY(string id, double rz, double dy)
        {
            var edge = b.HalfWidthYAt(rz);
            shapes.Add(new(YZ, [(edge - dy, rz)], false, id, Marker: true));
            dims.Add(new(YZ, id, (edge, rz), (edge - dy, rz), Hor, rz + t / 2, $"{id}_dY", dy));
        }
    }

    /// <summary>Referenca kontakta: prva instanca z definicijo (aktivna prednostno), sicer izhodišče.</summary>
    private static (double X, double Z) Reference(LinkInputDocument doc, string id)
    {
        var inst = doc.Instances.FirstOrDefault(i => i.DefinitionId == id && i.Active) ?? doc.Instances.FirstOrDefault(i => i.DefinitionId == id);
        return inst is null ? (0, 0) : (inst.RefX, inst.RefZ);
    }

    private static (double, double)[] Rect(double cx, double cz, double w, double h) =>
        [(cx - w / 2, cz - h / 2), (cx + w / 2, cz - h / 2), (cx + w / 2, cz + h / 2), (cx - w / 2, cz + h / 2)];
}
