using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace KubuniusXmpEditor;

/// <summary>Simple integer spinner: text box + up/down buttons.</summary>
public sealed class NumericUpDown : Grid
{
    private readonly TextBox _box;
    private int _value;
    private bool _blank;

    public int Minimum { get; set; }
    public int Maximum { get; set; } = 255;
    /// <summary>Amount added by the arrow buttons / keys / wheel.</summary>
    public int Step { get; set; } = 1;
    public Func<int, string> Formatter { get; set; } = v => v.ToString(CultureInfo.InvariantCulture);
    public Func<string, int?> Parser { get; set; } = DefaultParse;

    /// <summary>Raised only for user edits (typing, buttons, keys, wheel).</summary>
    public event Action<int>? ValueChanged;

    public NumericUpDown()
    {
        Margin = new Thickness(1);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition());

        _box = new TextBox
        {
            TextAlignment = TextAlignment.Right,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0, 0, 1, 0),
        };
        SetRowSpan(_box, 2);
        Children.Add(_box);

        var up = MakeButton("▲", 0);
        var down = MakeButton("▼", 1);
        up.Click += (_, _) => StepBy(+1);
        down.Click += (_, _) => StepBy(-1);

        _box.LostKeyboardFocus += (_, _) => Commit();
        _box.PreviewKeyDown += OnKey;
        _box.MouseWheel += (_, e) =>
        {
            if (!_box.IsKeyboardFocusWithin) return;
            Commit();
            StepBy(e.Delta > 0 ? 1 : -1);
            e.Handled = true;
        };

        UpdateText();
    }

    public int Value
    {
        get => _value;
        set => Set(value, false);
    }

    /// <summary>Shows an empty box (e.g. no fine offset for this timing).</summary>
    public bool Blank
    {
        get => _blank;
        set { _blank = value; UpdateText(); }
    }

    private RepeatButton MakeButton(string glyph, int row)
    {
        var b = new RepeatButton
        {
            Content = glyph,
            FontSize = 7,
            Padding = new Thickness(0),
            Focusable = false,
            Delay = 400,
            Interval = 50,
        };
        SetRow(b, row);
        SetColumn(b, 1);
        Children.Add(b);
        return b;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                Commit(); _box.SelectAll(); e.Handled = true; break;
            case Key.Escape:
                UpdateText(); e.Handled = true; break;
            case Key.Up:
                Commit(); StepBy(+1); e.Handled = true; break;
            case Key.Down:
                Commit(); StepBy(-1); e.Handled = true; break;
            case Key.PageUp:
                Commit(); StepBy(+10); e.Handled = true; break;
            case Key.PageDown:
                Commit(); StepBy(-10); e.Handled = true; break;
        }
    }

    private void StepBy(int delta)
    {
        if (_blank) return;
        Set(_value + delta * Step, true);
    }

    private void Commit()
    {
        if (_blank) { UpdateText(); return; }
        if (Parser(_box.Text.Trim()) is int v) Set(v, true);
        else UpdateText();
    }

    private void Set(int v, bool raise)
    {
        v = Math.Clamp(v, Minimum, Maximum);
        bool changed = v != _value;
        _value = v;
        UpdateText();
        if (raise && changed) ValueChanged?.Invoke(v);
    }

    private void UpdateText() => _box.Text = _blank ? "" : Formatter(_value);

    private static int? DefaultParse(string s)
        => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
}
