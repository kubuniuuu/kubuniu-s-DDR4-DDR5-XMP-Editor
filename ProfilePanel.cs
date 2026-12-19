using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace KubuniusXmpEditor;

/// <summary>One tab (SPD / XMP 1 / XMP 2): frequency, CAS latencies and timings.</summary>
public sealed class ProfilePanel : IProfileView
{
    private sealed class Row
    {
        public required TimingDef Def { get; init; }
        public required NumericUpDown Ticks { get; init; }
    }

    private static readonly byte[] Empty = new byte[Spd.Size];
    private const double RowHeight = 26;

    private readonly ProfileLayout _l;
    private readonly Func<byte[]?> _data;
    private readonly Action _changed;

    private readonly NumericUpDown _freq, _freqOff;
    private readonly NumericUpDown? _volt;
    private readonly TextBox _ns, _mhz;
    private readonly CheckBox[] _cl = new CheckBox[24];
    private readonly List<Row> _rows = new();

    public FrameworkElement Root { get; }

    public ProfilePanel(ProfileLayout layout, Func<byte[]?> data, Action changed)
    {
        _l = layout; _data = data; _changed = changed;
        var root = new StackPanel { Margin = new Thickness(2) };

        // ---- Frequency (and voltage) -----------------------------------------
        var fg = new Grid { Margin = new Thickness(2) };
        fg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        fg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        fg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
        fg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(98) });
        int fRows = layout.VoltageAddr is null ? 2 : 3;
        for (int i = 0; i < fRows; i++)
            fg.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowHeight) });

        _freq = new NumericUpDown { Maximum = layout.Tck.Max };
        _freqOff = new NumericUpDown { Minimum = -128, Maximum = 127 };
        _ns = ReadOnlyBox();
        _mhz = ReadOnlyBox();
        Place(fg, Lbl("Frequency:"), 0, 0);
        Place(fg, _freq, 0, 1);
        Place(fg, _ns, 0, 2);
        Place(fg, _mhz, 0, 3);
        Place(fg, Lbl("Frequency Offset (ps):"), 1, 0);
        Place(fg, _freqOff, 1, 1, 3);

        if (layout.VoltageAddr is not null)
        {
            _volt = new NumericUpDown
            {
                Maximum = 227,
                Formatter = v => (v / 100.0).ToString("0.00", Spd.Inv) + " V",
                Parser = ParseVolt,
            };
            Place(fg, Lbl("Voltage:"), 2, 0);
            Place(fg, _volt, 2, 1, 3);
            _volt.ValueChanged += v => Edit(d => d[_l.VoltageAddr!.Value] = Spd.EncodeVoltage(v));
        }

        _freq.ValueChanged += v => Edit(d => _l.Tck.Set(d, v));
        _freqOff.ValueChanged += v => Edit(d => d[_l.TckFine] = unchecked((byte)(sbyte)v));

        root.Children.Add(new GroupBox
        {
            Header = layout.IsXmp ? "Frequency and Voltage" : "Frequency",
            Content = fg,
            Margin = new Thickness(0, 0, 0, 2),
        });

        // ---- CAS latencies ---------------------------------------------------
        var cg = new UniformGrid { Columns = 6, Margin = new Thickness(4, 2, 4, 2) };
        for (int i = 0; i < _cl.Length; i++)
        {
            int idx = i;
            var cb = new CheckBox
            {
                Content = (7 + i).ToString(CultureInfo.InvariantCulture),
                Margin = new Thickness(0, 1, 0, 1),
            };
            cb.Click += (_, _) => Edit(d =>
            {
                int addr = _l.ClStart + idx / 8, mask = 1 << (idx % 8);
                d[addr] = cb.IsChecked == true ? (byte)(d[addr] | mask) : (byte)(d[addr] & ~mask);
            });
            _cl[i] = cb;
            cg.Children.Add(cb);
        }
        root.Children.Add(new GroupBox { Header = "Supported CAS Latencies", Content = cg, Margin = new Thickness(0, 0, 0, 2) });

        // ---- Timings ---------------------------------------------------------
        var tg = new Grid { Margin = new Thickness(2) };
        tg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        tg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        tg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tg.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });
        var hName = Lbl("Name");
        hName.FontWeight = FontWeights.Bold;
        Place(tg, hName, 0, 0);
        var hTicks = Lbl("Ticks");
        hTicks.FontWeight = FontWeights.Bold;
        hTicks.HorizontalContentAlignment = HorizontalAlignment.Center;
        Place(tg, hTicks, 0, 1);

        int r = 1;
        foreach (var def in layout.Timings)
        {
            tg.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowHeight) });
            var row = new Row
            {
                Def = def,
                Ticks = new NumericUpDown { Maximum = 99999 },
            };
            row.Ticks.ValueChanged += t => Edit(d => SetTicks(d, def, t));

            Place(tg, Lbl(def.Name + ":"), r, 0);
            Place(tg, row.Ticks, r, 1);
            _rows.Add(row);
            r++;
        }
        root.Children.Add(new GroupBox { Header = "Timings", Content = tg });

        Root = root;
        Refresh();
    }

    public void SetActive(bool on) => Root.IsEnabled = on;

    public void Refresh()
    {
        var d = _data() ?? Empty;
        int tck = TckPs(d);

        _freq.Value = _l.Tck.Get(d);
        _freqOff.Value = (sbyte)d[_l.TckFine];
        _ns.Text = Ns(tck);
        _mhz.Text = tck > 0 ? (1_000_000.0 / tck).ToString("F2", Spd.Inv) + "MHz" : "MHz";
        if (_volt is not null) _volt.Value = Spd.GetVoltage(d[_l.VoltageAddr!.Value]);

        for (int i = 0; i < _cl.Length; i++)
            _cl[i].IsChecked = ((d[_l.ClStart + i / 8] >> (i % 8)) & 1) != 0;

        foreach (var row in _rows)
        {
            int ps = Spd.TimePs(d, row.Def.Mtb, row.Def.Fine);
            if (tck > 0)
            {
                row.Ticks.Blank = false;
                row.Ticks.IsEnabled = true;
                row.Ticks.Value = ps <= 0 ? 0 : (ps + tck - 1) / tck;
            }
            else
            {
                row.Ticks.Blank = true;
                row.Ticks.IsEnabled = false;
            }
        }
    }

    private void Edit(Action<byte[]> apply)
    {
        var d = _data();
        if (d is null) return;
        apply(d);
        Refresh();
        _changed();
    }

    private int TckPs(byte[] d) => Spd.TimePs(d, _l.Tck, _l.TckFine);

    /// <summary>
    /// Stores the timing so that it reads back as exactly <paramref name="ticks"/> cycles at the current tCK.
    /// With a fine offset the time is exact (ticks × tCK); without one the MTB value is chosen
    /// so that ceil(MTB × 125 / tCK) == ticks.
    /// </summary>
    private void SetTicks(byte[] d, TimingDef def, int ticks)
        => Spd.SetTicks(d, def.Mtb, def.Fine, TckPs(d), ticks);

    private static string Ns(int ps) => (ps / 1000.0).ToString("F3", Spd.Inv) + "ns";

    private static int? ParseVolt(string s)
    {
        s = s.Replace("V", "", StringComparison.OrdinalIgnoreCase).Replace(',', '.').Trim();
        if (!double.TryParse(s, NumberStyles.Float, Spd.Inv, out var v)) return null;
        // "1.35" -> 135; "135" -> 135
        return v < 3 ? (int)Math.Round(v * 100) : (int)Math.Round(v);
    }

    private static Label Lbl(string text) => new()
    {
        Content = text,
        Padding = new Thickness(2, 0, 2, 0),
        VerticalContentAlignment = VerticalAlignment.Center,
    };

    private static TextBox ReadOnlyBox() => new()
    {
        IsReadOnly = true,
        Margin = new Thickness(1),
        VerticalContentAlignment = VerticalAlignment.Center,
        IsTabStop = false,
    };

    private static void Place(Grid g, UIElement e, int row, int col, int span = 1)
    {
        Grid.SetRow(e, row);
        Grid.SetColumn(e, col);
        if (span > 1) Grid.SetColumnSpan(e, span);
        g.Children.Add(e);
    }
}
