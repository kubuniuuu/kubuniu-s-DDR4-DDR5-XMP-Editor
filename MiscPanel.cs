using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace KubuniusXmpEditor;

/// <summary>Misc tab: module info, part number, CRC and profile copy tools.</summary>
public sealed class MiscPanel
{
    private readonly Func<byte[]?> _data;
    private readonly Action _changed;

    private readonly TextBlock _rev = Val(), _dramType = Val(), _modType = Val(), _org = Val(),
        _capacity = Val(), _mfr = Val(), _dramMfr = Val(), _date = Val(), _serial = Val(),
        _crcBase = Val(), _crcBlock1 = Val(), _xmpInfo = Val(), _die = Val();
    private readonly TextBox _part;
    private readonly CheckBox _autoCrc;
    private readonly StackPanel _content;
    private Label _crcBaseLbl = null!, _crcBlock1Lbl = null!;
    private readonly List<Button> _copyButtons = new();
    private readonly TextBlock _status;

    /// <summary>Progress line under the "Read timings" button; null hides it.</summary>
    public void SetStatus(string? text)
    {
        _status.Text = text ?? "";
        _status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    public FrameworkElement Root { get; }
    public bool AutoFixCrc => _autoCrc.IsChecked == true;

    /// <param name="copy">0 = SPD → XMP 1, 1 = SPD → XMP 2, 2 = XMP 1 → XMP 2</param>
    public MiscPanel(Func<byte[]?> data, Action changed, Action<int> copy, Action fixCrc, Action readPc, Action readSpd)
    {
        _data = data; _changed = changed;
        var outer = new StackPanel { Margin = new Thickness(2) };

        // ---- Current timings from this PC (works without an SPD file) ------------------
        var ps = new StackPanel { Margin = new Thickness(4, 2, 4, 4) };
        ps.Children.Add(new TextBlock
        {
            Text = "\u2022 Timings: what the memory controller is running right now.\n" +
                   "\u2022 SPD: reads the chip of each installed module and opens it in the editor.\n" +
                   "Uses the PawnIO driver (installed automatically if missing) and needs administrator rights.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4),
        });
        var readBtn = new Button { Content = "Read timings from this PC…", Padding = new Thickness(8, 1, 8, 1), HorizontalAlignment = HorizontalAlignment.Left };
        readBtn.Click += (_, _) => readPc();
        var spdBtn = new Button { Content = "Read SPD from installed RAM…", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 0, 0, 0) };
        spdBtn.Click += (_, _) => readSpd();
        var btnRow = new WrapPanel();
        btnRow.Children.Add(readBtn);
        btnRow.Children.Add(spdBtn);
        ps.Children.Add(btnRow);
        _status = new TextBlock { Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
        Theme.Color(_status, "Theme.GrayText");
        ps.Children.Add(_status);
        outer.Children.Add(new GroupBox { Header = "This PC (PawnIO)", Content = ps, Margin = new Thickness(0, 0, 0, 2) });

        var root = new StackPanel();
        _content = root;
        outer.Children.Add(root);

        // ---- Module ---------------------------------------------------------
        _part = new TextBox { MaxLength = Spd.PartLen, Margin = new Thickness(0, 1, 0, 1), FontFamily = new FontFamily("Consolas") };
        _part.LostKeyboardFocus += (_, _) => CommitPart();
        _part.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) CommitPart(); };

        var mg = NewGrid();
        AddRow(mg, "SPD revision:", _rev);
        AddRow(mg, "DRAM type:", _dramType);
        AddRow(mg, "Module type:", _modType);
        AddRow(mg, "Organization:", _org);
        AddRow(mg, "Capacity:", _capacity);
        AddRow(mg, "Module vendor:", _mfr);
        AddRow(mg, "DRAM vendor:", _dramMfr);
        AddRow(mg, "Die type:", _die);
        _die.FontWeight = FontWeights.Bold;
        AddRow(mg, "Manufactured:", _date);
        AddRow(mg, "Serial number:", _serial);
        AddRow(mg, "Part number:", _part);
        root.Children.Add(new GroupBox { Header = "Module", Content = mg, Margin = new Thickness(0, 0, 0, 2) });

        // ---- CRC --------------------------------------------------------------
        var cg = NewGrid();
        _crcBaseLbl = AddRow(cg, "Base (0-125):", _crcBase);
        _crcBlock1Lbl = AddRow(cg, "Block 1 (128-253):", _crcBlock1);
        var fixBtn = new Button { Content = "Fix CRC now", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 4, 0, 2), HorizontalAlignment = HorizontalAlignment.Left };
        fixBtn.Click += (_, _) => fixCrc();
        _autoCrc = new CheckBox { Content = "Fix CRC automatically on save", IsChecked = true, Margin = new Thickness(0, 2, 0, 2) };
        var cs = new StackPanel { Margin = new Thickness(4, 2, 4, 2) };
        cs.Children.Add(cg);
        cs.Children.Add(fixBtn);
        cs.Children.Add(_autoCrc);
        root.Children.Add(new GroupBox { Header = "CRC", Content = cs, Margin = new Thickness(0, 0, 0, 2) });

        // ---- XMP tools ------------------------------------------------------
        var xs = new StackPanel { Margin = new Thickness(4, 2, 4, 2) };
        _xmpInfo.Margin = new Thickness(0, 0, 0, 4);
        xs.Children.Add(_xmpInfo);
        string[] labels = { "Copy SPD timings → XMP 1", "Copy SPD timings → XMP 2", "Copy XMP 1 → XMP 2" };
        for (int i = 0; i < labels.Length; i++)
        {
            int idx = i;
            var b = new Button { Content = labels[i], Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 1, 0, 1), HorizontalAlignment = HorizontalAlignment.Left };
            b.Click += (_, _) => copy(idx);
            xs.Children.Add(b);
            _copyButtons.Add(b);
        }
        root.Children.Add(new GroupBox { Header = "XMP / EXPO", Content = xs });

        Root = outer;
        Refresh();
    }

    public void Refresh()
    {
        var d = _data();
        _content.IsEnabled = d is not null;
        if (d is null)
        {
            foreach (var t in new[] { _rev, _dramType, _modType, _org, _capacity, _mfr, _dramMfr, _die, _date, _serial, _crcBase, _crcBlock1, _xmpInfo })
            {
                t.Text = "—";
                Theme.Color(t, "Theme.GrayText");
            }
            _part.Text = "";
            return;
        }

        foreach (var t in new[] { _rev, _dramType, _modType, _org, _capacity, _mfr, _dramMfr, _die, _date, _serial, _xmpInfo })
            t.ClearValue(TextBlock.ForegroundProperty);

        _die.Text = DieGuesser.Guess(d);

        bool ddr5 = Ddr5.IsDdr5(d);
        foreach (var b in _copyButtons) b.Visibility = ddr5 ? Visibility.Collapsed : Visibility.Visible;
        _part.MaxLength = ddr5 ? Ddr5.PartLen : Spd.PartLen;
        if (ddr5) { RefreshDdr5(d); return; }
        _crcBaseLbl.Content = "Base (0-125):";
        _crcBlock1Lbl.Content = "Block 1 (128-253):";

        _rev.Text = $"{d[1] >> 4}.{d[1] & 0x0F}";
        _dramType.Text = d[2] switch
        {
            0x0C => "DDR4 SDRAM",
            0x0E => "DDR4E SDRAM",
            0x10 => "LPDDR4 SDRAM",
            _ => $"Unknown (0x{d[2]:X2})",
        };
        _modType.Text = (d[3] & 0x0F) switch
        {
            1 => "RDIMM",
            2 => "UDIMM",
            3 => "SO-DIMM",
            4 => "LRDIMM",
            5 => "Mini-RDIMM",
            6 => "Mini-UDIMM",
            8 => "72b-SO-RDIMM",
            9 => "72b-SO-UDIMM",
            12 => "16b-SO-DIMM",
            13 => "32b-SO-DIMM",
            _ => $"Unknown (0x{d[3] & 0x0F:X})",
        };

        int[] dens = { 256, 512, 1024, 2048, 4096, 8192, 16384, 32768, 12288, 24576 };
        int di = d[4] & 0x0F;
        int densMb = di < dens.Length ? dens[di] : 0;
        int ranks = ((d[12] >> 3) & 0x07) + 1;
        int width = 4 << (d[12] & 0x07);
        int bus = 8 << (d[13] & 0x07);
        long mb = (long)densMb / 8 * bus / width * ranks;
        _org.Text = string.Format(Spd.Inv, "{0:0.##} Gb x{1}, {2} rank(s), {3}-bit", densMb / 1024.0, width, ranks, bus);
        _capacity.Text = string.Format(Spd.Inv, "{0:0.##} GB", mb / 1024.0);

        _mfr.Text = Spd.Vendor(d[320], d[321]);
        _dramMfr.Text = Spd.Vendor(d[350], d[351]);
        _date.Text = d[323] == 0 && d[324] == 0 ? "—" : $"20{d[323]:X2}, week {d[324]:X2}";
        _serial.Text = $"{d[325]:X2}{d[326]:X2}{d[327]:X2}{d[328]:X2}";
        if (!_part.IsKeyboardFocusWithin) _part.Text = Spd.GetPart(d);

        SetCrc(_crcBase, Spd.StoredCrc(d, 126), Spd.Crc16(d, 0, 126));
        SetCrc(_crcBlock1, Spd.StoredCrc(d, 254), Spd.Crc16(d, 128, 126));

        if (Spd.HasXmpHeader(d))
        {
            int dpc1 = ((d[Spd.XmpEnable] >> 2) & 3) + 1;
            int dpc2 = ((d[Spd.XmpEnable] >> 4) & 3) + 1;
            _xmpInfo.Text = $"XMP header present, revision {d[Spd.XmpRevision] >> 4}.{d[Spd.XmpRevision] & 0x0F}\n" +
                            $"Recommended DIMMs/channel: XMP 1 = {dpc1}, XMP 2 = {dpc2}";
        }
        else
        {
            _xmpInfo.Text = "No XMP header – enabling a profile creates it.";
        }
    }

    private void RefreshDdr5(byte[] d)
    {
        _rev.Text = $"{d[1] >> 4}.{d[1] & 0x0F}";
        _dramType.Text = "DDR5 SDRAM";
        _modType.Text = (d[3] & 0x0F) switch
        {
            1 => "RDIMM",
            2 => "UDIMM",
            3 => "SO-DIMM",
            4 => "LRDIMM",
            5 => "CUDIMM",
            6 => "CSODIMM",
            7 => "MRDIMM",
            8 => "CAMM2",
            10 => "DDIMM",
            11 => "Solder down",
            _ => $"Unknown (0x{d[3] & 0x0F:X})",
        };

        int[] densGb = { 0, 4, 8, 12, 16, 24, 32, 48, 64 };
        int di = d[4] & 0x1F;
        int dens = di < densGb.Length ? densGb[di] : 0;
        int dies = ((d[4] >> 5) & 7) switch { 0 => 1, 2 => 2, 3 => 4, 4 => 8, 5 => 16, _ => 1 };
        int width = 4 << ((d[6] >> 5) & 3);
        int ranks = ((d[234] >> 3) & 7) + 1;
        int subCh = ((d[235] >> 5) & 3) + 1;
        int bus = 8 << (d[235] & 7);
        double gb = dens / 8.0 * dies * (bus / (double)width) * ranks * subCh;
        _org.Text = string.Format(Spd.Inv, "{0} Gb x{1}{2}, {3} rank(s), {4}× {5}-bit", dens, width,
            dies > 1 ? $" ({dies} dies)" : "", ranks, subCh, bus);
        _capacity.Text = string.Format(Spd.Inv, "{0:0.##} GB", gb);

        _mfr.Text = Spd.Vendor(d[512], d[513]);
        _dramMfr.Text = Spd.Vendor(d[552], d[553]);
        _date.Text = d[515] == 0 && d[516] == 0 ? "—" : $"20{d[515]:X2}, week {d[516]:X2}";
        _serial.Text = $"{d[517]:X2}{d[518]:X2}{d[519]:X2}{d[520]:X2}";
        if (!_part.IsKeyboardFocusWithin) _part.Text = Ddr5.GetPart(d);

        _crcBaseLbl.Content = "Base (0-509):";
        var (bs, bc) = Ddr5.CrcState(d, 0, 510);
        SetCrc(_crcBase, bs, bc);

        _crcBlock1Lbl.Content = "XMP / EXPO:";
        var parts = new List<string>();
        bool allOk = true;
        void Check(string name, int start, int len)
        {
            var (st, ca) = Ddr5.CrcState(d, start, len);
            bool ok = st == ca;
            allOk &= ok;
            parts.Add($"{name} {(ok ? "OK" : "BAD")}");
        }
        bool xmp = Ddr5.HasXmp(d), expo = Ddr5.HasExpo(d);
        if (xmp)
        {
            Check("XMP header", Ddr5.XmpHeader, 62);
            for (int p = 1; p <= 3; p++)
                if (!(p == 3 && expo)) Check($"P{p}", Ddr5.XmpProfileBase(p), 62);
        }
        if (expo) Check("EXPO", Ddr5.ExpoBase, 0x7E);
        _crcBlock1.Text = parts.Count == 0 ? "no XMP / EXPO data" : string.Join(", ", parts);
        Theme.Color(_crcBlock1, parts.Count == 0 ? "Theme.GrayText" : allOk ? "Theme.Ok" : "Theme.Bad");

        var info = new List<string>();
        info.Add(xmp ? $"XMP 3.0 header present (version {d[Ddr5.XmpHeader + 2] >> 4}.{d[Ddr5.XmpHeader + 2] & 0x0F})." : "No XMP 3.0 header – enabling an XMP profile creates it.");
        info.Add(expo ? "AMD EXPO block present (it uses the bytes of XMP profile 3)." : "No EXPO block – enabling an EXPO profile creates it.");
        _xmpInfo.Text = string.Join("\n", info);
    }

    private void CommitPart()
    {
        var d = _data();
        if (d is null) return;
        bool ddr5 = Ddr5.IsDdr5(d);
        string current = ddr5 ? Ddr5.GetPart(d) : Spd.GetPart(d);
        if (_part.Text == current) return;
        if (ddr5) Ddr5.SetPart(d, _part.Text); else Spd.SetPart(d, _part.Text);
        _part.Text = ddr5 ? Ddr5.GetPart(d) : Spd.GetPart(d);
        _changed();
    }

    private static void SetCrc(TextBlock t, int stored, int calc)
    {
        bool ok = stored == calc;
        t.Text = $"stored 0x{stored:X4}, calculated 0x{calc:X4} – {(ok ? "OK" : "BAD")}";
        Theme.Color(t, ok ? "Theme.Ok" : "Theme.Bad");
    }

    private static TextBlock Val() => new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };

    private static Grid NewGrid()
    {
        var g = new Grid { Margin = new Thickness(4, 2, 4, 2) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        return g;
    }

    private static Label AddRow(Grid g, string label, FrameworkElement value)
    {
        int r = g.RowDefinitions.Count;
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var l = new Label { Content = label, Padding = new Thickness(0, 2, 8, 2), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(l, r);
        Grid.SetRow(value, r);
        Grid.SetColumn(value, 1);
        g.Children.Add(l);
        g.Children.Add(value);
        return l;
    }
}
