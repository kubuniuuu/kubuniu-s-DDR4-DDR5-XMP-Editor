using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace KubuniusXmpEditor;

/// <summary>Common shape of a profile tab (DDR4 <see cref="ProfilePanel"/> or DDR5 <see cref="Ddr5Panel"/>).</summary>
public interface IProfileView
{
    FrameworkElement Root { get; }
    void Refresh();
    void SetActive(bool on);
}

/// <summary>DDR5 profile tab: tCK, voltages, CAS latencies and timings entered as clock cycles.</summary>
public sealed class Ddr5Panel : IProfileView
{
    private static readonly byte[] Empty = new byte[Ddr5.Size];
    private const double RowHeight = 26;

    private readonly Profile5 _p;
    private readonly Func<byte[]?> _data;
    private readonly Action _changed;

    private readonly NumericUpDown _tck;
    private readonly TextBox _ns, _rate;
    private readonly List<(NumericUpDown Box, int Off)> _volts = new();
    private readonly CheckBox[]? _cl;
    private readonly List<(Timing5 Def, NumericUpDown Ticks)> _rows = new();

    public FrameworkElement Root { get; }

    public Ddr5Panel(Profile5 p, Func<byte[]?> data, Action changed)
    {
        _p = p; _data = data; _changed = changed;
        var root = new StackPanel { Margin = new Thickness(2) };

        // ---- frequency + voltages ------------------------------------------------
        var fg = new Grid { Margin = new Thickness(2) };
        fg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        fg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        fg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        fg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });

        _tck = new NumericUpDown { Maximum = 0xFFFF };
        _ns = ReadOnlyBox();
        _rate = ReadOnlyBox();
        AddRow(fg, "tCK (ps):", _tck, _ns, _rate);
        _tck.ValueChanged += v => Edit(d => Ddr5.SetWord(d, _p.TckOff, v));

        foreach (var (name, off) in p.Voltages)
        {
            int o = off;
            var box = new NumericUpDown
            {
                Maximum = 855,
                Step = 5,
                Formatter = v => (v / 100.0).ToString("0.00", Spd.Inv) + " V",
                Parser = ParseVolt,
            };
            box.ValueChanged += v => Edit(d => d[o] = Ddr5.EncodeVoltage(v));
            AddRow(fg, name + ":", box);
            _volts.Add((box, o));
        }
        root.Children.Add(new GroupBox
        {
            Header = p.Voltages.Count > 0 ? "Frequency and Voltage" : "Frequency",
            Content = fg,
            Margin = new Thickness(0, 0, 0, 2),
        });

        // ---- CAS latencies (not stored in EXPO profiles) ----------------------------
        if (p.ClOff is int clOff)
        {
            _cl = new CheckBox[Ddr5.ClCount];
            var cg = new UniformGrid { Columns = 8, Margin = new Thickness(4, 2, 4, 2) };
            for (int i = 0; i < _cl.Length; i++)
            {
                int idx = i;
                var cb = new CheckBox { Content = Ddr5.ClValue(i).ToString(CultureInfo.InvariantCulture), Margin = new Thickness(0, 1, 0, 1) };
                cb.Click += (_, _) => Edit(d => Ddr5.SetCl(d, clOff, idx, cb.IsChecked == true));
                _cl[i] = cb;
                cg.Children.Add(cb);
            }
            root.Children.Add(new GroupBox { Header = "Supported CAS Latencies", Content = cg, Margin = new Thickness(0, 0, 0, 2) });
        }

        // ---- timings ---------------------------------------------------------------
        var tg = new Grid { Margin = new Thickness(2) };
        tg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        tg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        tg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tg.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });
        var hn = Lbl("Name"); hn.FontWeight = FontWeights.Bold; Place(tg, hn, 0, 0);
        var ht = Lbl("Ticks"); ht.FontWeight = FontWeights.Bold; ht.HorizontalContentAlignment = HorizontalAlignment.Center; Place(tg, ht, 0, 1);

        int r = 1;
        foreach (var def in p.Timings)
        {
            tg.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowHeight) });
            var box = new NumericUpDown { Maximum = 99999 };
            box.ValueChanged += n => Edit(d => Ddr5.SetTicks(d, def, TckPs(d), n));
            Place(tg, Lbl(def.Name + ":"), r, 0);
            Place(tg, box, r, 1);
            _rows.Add((def, box));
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
        if (d.Length < Ddr5.Size) d = Empty;
        int tck = TckPs(d);

        _tck.Value = tck;
        _ns.Text = (tck / 1000.0).ToString("F3", Spd.Inv) + "ns";
        _rate.Text = tck > 0 ? Math.Round(2_000_000.0 / tck).ToString(Spd.Inv) + " MT/s" : "MT/s";

        foreach (var (box, off) in _volts) box.Value = Ddr5.GetVoltage(d[off]);

        if (_cl is not null && _p.ClOff is int clOff)
            for (int i = 0; i < _cl.Length; i++) _cl[i].IsChecked = Ddr5.ClSupported(d, clOff, i);

        foreach (var (def, box) in _rows)
        {
            if (tck > 0)
            {
                box.Blank = false;
                box.IsEnabled = true;
                box.Value = Ddr5.Ticks(Ddr5.TimePs(d, def), tck);
            }
            else
            {
                box.Blank = true;
                box.IsEnabled = false;
            }
        }
    }

    private int TckPs(byte[] d) => Ddr5.Word(d, _p.TckOff);

    private void Edit(Action<byte[]> apply)
    {
        var d = _data();
        if (d is null || d.Length < Ddr5.Size) return;
        apply(d);
        Refresh();
        _changed();
    }

    private static int? ParseVolt(string s)
    {
        s = s.Replace("V", "", StringComparison.OrdinalIgnoreCase).Replace(',', '.').Trim();
        if (!double.TryParse(s, NumberStyles.Float, Spd.Inv, out var v)) return null;
        return v < 10 ? (int)Math.Round(v * 100) : (int)Math.Round(v);
    }

    private static void AddRow(Grid g, string label, NumericUpDown box, TextBox? a = null, TextBox? b = null)
    {
        int row = g.RowDefinitions.Count;
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowHeight) });
        Place(g, Lbl(label), row, 0);
        if (a is null)
        {
            Place(g, box, row, 1, 3);
            return;
        }
        Place(g, box, row, 1);
        Place(g, a, row, 2);
        if (b is not null) Place(g, b, row, 3);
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
