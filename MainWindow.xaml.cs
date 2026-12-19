using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace KubuniusXmpEditor;

public partial class MainWindow : Window
{
    private const string AppTitle = "kubuniu's DDR4/DDR5 XMP Editor v1.1.0";
    private const string FileFilter = "SPD dump (*.bin;*.spd)|*.bin;*.spd|All files (*.*)|*.*";

    /// <summary>One profile tab and everything the window needs to drive it.</summary>
    private sealed class ProfileTab
    {
        public required string Header { get; init; }
        public required IProfileView View { get; init; }
        public required Func<byte[], bool> Active { get; init; }
        public Func<byte[], bool>? CanToggle { get; init; }
        public Action<byte[], bool>? Toggle { get; init; }
        public required Func<byte[], double, IReadOnlyDictionary<string, int>, List<string>> Apply { get; init; }
        public required IReadOnlyList<string> TimingNames { get; init; }
        public CheckBox? Box { get; set; }
    }

    private byte[]? _data;
    private string? _path;
    private bool _dirty;
    private bool _ddr5;
    private string? _source;

    private readonly ProfileLayout _lSpd = ProfileLayout.Spd;
    private readonly ProfileLayout _lX1 = ProfileLayout.Xmp(1);
    private readonly ProfileLayout _lX2 = ProfileLayout.Xmp(2);
    private readonly List<ProfileTab> _tabs = new();
    private readonly MiscPanel _misc;

    public MainWindow()
    {
        InitializeComponent();
        Theme.Attach(this);

        _misc = new MiscPanel(() => _data, OnChanged, CopyProfile, FixCrcNow, ReadFromPc, ReadSpdFromPc);
        BuildTabs(ddr5: false);

        PreviewKeyDown += OnKeys;
        DragOver += OnDragOver;
        Drop += OnDrop;
        Closing += OnClosing;
        // Size the window to the tallest tab, then keep it fixed (the user cannot resize it).
        ContentRendered += (_, _) => FitToTallestTab();

        RefreshAll();

        var args = Environment.GetCommandLineArgs();
        if (args.Length > 1 && File.Exists(args[1])) Load(args[1]);
    }

    // ---- tabs for DDR4 / DDR5 ----------------------------------------------------------
    private void BuildTabs(bool ddr5)
    {
        _ddr5 = ddr5;
        foreach (var item in Tabs.Items.OfType<TabItem>()) item.Content = null;   // release panels
        Tabs.Items.Clear();
        ProfileChecks.Children.Clear();
        _tabs.Clear();

        if (!ddr5)
        {
            foreach (var (layout, n) in new[] { (_lSpd, 0), (_lX1, 1), (_lX2, 2) })
            {
                var l = layout;
                int idx = n;
                _tabs.Add(new ProfileTab
                {
                    Header = idx == 0 ? "SPD" : $"XMP {idx}",
                    View = new ProfilePanel(l, () => _data, OnChanged),
                    Active = d => idx == 0 || Spd.XmpEnabled(d, idx),
                    Toggle = idx == 0 ? null : (Action<byte[], bool>)((d, on) => Spd.SetXmpEnabled(d, idx, on)),
                    Apply = (d, rate, t) => Spd.ApplyTimings(d, l, rate, t),
                    TimingNames = l.Timings.Select(x => x.Name).ToList(),
                });
            }
        }
        else
        {
            var profiles = new List<Profile5> { Profile5.Jedec, Profile5.Xmp(1), Profile5.Xmp(2), Profile5.Xmp(3), Profile5.Expo(1), Profile5.Expo(2) };
            foreach (var p in profiles)
            {
                var prof = p;
                _tabs.Add(new ProfileTab
                {
                    Header = prof.Title,
                    View = new Ddr5Panel(prof, () => _data, OnChanged),
                    Active = d => Ddr5.ProfileEnabled(d, prof),
                    CanToggle = d => Ddr5.CanToggle(d, prof),
                    Toggle = prof.Kind == Kind5.Jedec ? null : (Action<byte[], bool>)((d, on) => Ddr5.SetProfileEnabled(d, prof, on)),
                    Apply = (d, rate, t) => Ddr5.ApplyTimings(d, prof, rate, t),
                    TimingNames = prof.Timings.Where(x => x.ImcKey is not null).Select(x => x.Name).ToList(),
                });
            }
        }

        foreach (var tab in _tabs)
        {
            Tabs.Items.Add(new TabItem { Header = tab.Header, Content = tab.View.Root });
            if (tab.Toggle is null) continue;

            var t = tab;
            var box = new CheckBox { VerticalAlignment = VerticalAlignment.Center };
            box.Click += (_, _) => ToggleProfile(t, box.IsChecked == true);
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 2) };
            sp.Children.Add(new TextBlock { Text = tab.Header + " enabled:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            sp.Children.Add(box);
            ProfileChecks.Children.Add(sp);
            tab.Box = box;
        }
        Tabs.Items.Add(new TabItem { Header = "Misc", Content = _misc.Root });
        Tabs.SelectedIndex = 0;

        // The window cannot be resized by the user, so fit its height to the new set of tabs.
        if (IsLoaded)
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(FitToTallestTab));
    }

    /// <summary>Makes the window tall enough for every tab (DDR5 XMP tabs are the tallest).</summary>
    private void FitToTallestTab()
    {
        int selected = Math.Max(0, Tabs.SelectedIndex);
        Tabs.MinHeight = 0;
        SizeToContent = SizeToContent.Height;

        double tallest = 0;
        for (int i = 0; i < Tabs.Items.Count; i++)
        {
            Tabs.SelectedIndex = i;
            UpdateLayout();
            tallest = Math.Max(tallest, Tabs.ActualHeight);
        }
        Tabs.SelectedIndex = selected;
        Tabs.MinHeight = tallest;
        UpdateLayout();
        SizeToContent = SizeToContent.Manual;
    }

    // ---- state ------------------------------------------------------------------
    private void OnChanged()
    {
        _dirty = true;
        _misc.Refresh();
        UpdateTitle();
    }

    private void RefreshAll()
    {
        var d = _data;
        bool has = d is not null;
        foreach (var tab in _tabs)
        {
            bool active = has && tab.Active(d!);
            tab.View.SetActive(active);
            tab.View.Refresh();
            if (tab.Box is not null)
            {
                tab.Box.IsChecked = active;
                tab.Box.IsEnabled = has && (tab.CanToggle?.Invoke(d!) ?? true);
            }
        }
        _misc.Refresh();

        string name = _path is not null ? Path.GetFileName(_path) : _source ?? "";
        FileBox.Text = name.Length == 0 ? "" : name + (has ? (_ddr5 ? "  (DDR5)" : "  (DDR4)") : "");
        SaveItem.IsEnabled = has;
        SaveAsItem.IsEnabled = has;
        UpdateTitle();
    }

    private void UpdateTitle() => Title = AppTitle + (_dirty ? " *" : "");

    private void ToggleProfile(ProfileTab tab, bool on)
    {
        if (_data is null || tab.Toggle is null) return;
        tab.Toggle(_data, on);
        _dirty = true;
        RefreshAll();
    }

    private void CopyProfile(int what)
    {
        if (_data is null || _ddr5) return;
        switch (what)
        {
            case 0: Spd.CopyProfile(_data, _lSpd, _lX1); break;
            case 1: Spd.CopyProfile(_data, _lSpd, _lX2); break;
            case 2: Spd.CopyProfile(_data, _lX1, _lX2); break;
        }
        _dirty = true;
        RefreshAll();
    }

    // ---- current timings via PawnIO ---------------------------------------------------
    private bool _pcBusy;

    private async void ReadFromPc()
    {
        if (_pcBusy) return;
        _pcBusy = true;
        try
        {
            if (!await PreparePawnIoAsync(ImcReader.RequiredModule())) return;
        }
        finally
        {
            _pcBusy = false;
            _misc.SetStatus(null);
            Mouse.OverrideCursor = null;
        }

        ImcResult r;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            r = ImcReader.Read();
        }
        catch (PawnIoException ex) when (ex.AccessDenied)
        {
            Mouse.OverrideCursor = null;
            var q = MessageBox.Show(this,
                "Reading memory timings needs administrator rights.\n\nRestart the program as administrator now?",
                AppTitle, MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (q == MessageBoxResult.Yes) RestartElevated();
            return;
        }
        catch (Exception ex)
        {
            Mouse.OverrideCursor = null;
            MessageBox.Show(this, ex.Message, "Cannot read memory timings", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }

        var w = new CurrentTimingsWindow(r, _tabs.Select(t => t.Header).ToList(), _data is not null, ApplyFromPc) { Owner = this };
        w.ShowDialog();
    }

    /// <summary>Reads the SPD of the installed modules over SMBus and opens the chosen one in the editor.</summary>
    private async void ReadSpdFromPc()
    {
        if (_pcBusy) return;
        _pcBusy = true;
        List<DimmSpd>? dimms = null;
        try
        {
            if (!await PreparePawnIoAsync(SpdReader.RequiredModule())) return;
            Mouse.OverrideCursor = Cursors.Wait;
            var progress = new Progress<string>(s => _misc.SetStatus(s));
            dimms = await Task.Run(() => SpdReader.ReadAll(progress));
        }
        catch (PawnIoException ex) when (ex.AccessDenied)
        {
            Mouse.OverrideCursor = null;
            var q = MessageBox.Show(this,
                "Reading the SPD needs administrator rights.\n\nRestart the program as administrator now?",
                AppTitle, MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (q == MessageBoxResult.Yes) RestartElevated();
            return;
        }
        catch (Exception ex)
        {
            Mouse.OverrideCursor = null;
            MessageBox.Show(this, ex.Message, "Cannot read the installed memory", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        finally
        {
            _pcBusy = false;
            _misc.SetStatus(null);
            Mouse.OverrideCursor = null;
        }

        var w = new InstalledRamWindow(dimms!) { Owner = this };
        if (w.ShowDialog() != true || w.Selected is null) return;
        if (!ConfirmDiscard()) return;
        var dimm = w.Selected;
        LoadBytes(dimm.Data, null, $"DIMM {dimm.Slot}");
    }

    /// <summary>Installs PawnIO (after asking) and downloads the CPU's module when missing. False = stop.</summary>
    private async Task<bool> PreparePawnIoAsync(string? module)
    {
        var progress = new Progress<string>(s => _misc.SetStatus(s));
        try
        {
            if (!PawnIo.IsInstalled())
            {
                var dlg = new InstallPawnIoDialog { Owner = this };
                if (dlg.ShowDialog() != true) return false;

                Mouse.OverrideCursor = Cursors.Wait;
                await PawnIoSetup.InstallAsync(progress);
                if (!PawnIo.IsInstalled())
                    throw new PawnIoException("PawnIO was installed, but its library still cannot be found. Restart the computer and try again.");
            }

            if (module is not null && !PawnIo.HasModule(module))
            {
                Mouse.OverrideCursor = Cursors.Wait;
                await PawnIoSetup.EnsureModuleAsync(module, progress);
            }
            return true;
        }
        catch (Exception ex)
        {
            Mouse.OverrideCursor = null;
            MessageBox.Show(this, ex.Message, "PawnIO", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private string? ApplyFromPc(int target, double dataRate, IReadOnlyDictionary<string, int> ticks)
    {
        if (_data is null || target < 0 || target >= _tabs.Count) return null;
        var tab = _tabs[target];
        bool enabled = false;
        if (tab.Toggle is not null && !tab.Active(_data) && (tab.CanToggle?.Invoke(_data) ?? true))
        {
            tab.Toggle(_data, true);
            enabled = true;
        }
        var applied = tab.Apply(_data, dataRate, ticks);
        _dirty = true;
        RefreshAll();
        Tabs.SelectedIndex = target;

        var skipped = tab.TimingNames.Where(n => !applied.Contains(n)).ToList();
        string msg = $"Applied to {tab.Header} at {dataRate:0} MT/s:\n{string.Join(", ", applied)}";
        if (enabled) msg += $"\n\n{tab.Header} has been enabled.";
        if (skipped.Count > 0) msg += $"\n\nNot read on this platform (left unchanged): {string.Join(", ", skipped)}";
        return msg;
    }

    private void RestartElevated()
    {
        if (_dirty && !ConfirmDiscard()) return;
        try
        {
            string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "KubuniusXmpEditor.exe");
            var psi = new System.Diagnostics.ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Verb = "runas",
            };
            if (_path is not null) psi.Arguments = "\"" + _path + "\"";
            System.Diagnostics.Process.Start(psi);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return; // user cancelled the UAC prompt
        }
        _dirty = false;
        Close();
    }

    private void FixCrcNow()
    {
        if (_data is null) return;
        if (_ddr5) Ddr5.FixCrc(_data); else Spd.FixCrc(_data);
        _dirty = true;
        RefreshAll();
    }

    // ---- file I/O -----------------------------------------------------------------
    private void Load(string path)
    {
        if (!ConfirmDiscard()) return;
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Open failed", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        LoadBytes(bytes, path, null);
    }

    /// <summary>Puts SPD bytes into the editor. <paramref name="path"/> is null for data not read from a file.</summary>
    private void LoadBytes(byte[] bytes, string? path, string? sourceLabel)
    {
        bool ddr5 = bytes.Length > 2 && bytes[2] == Ddr5.DeviceType;
        int size = ddr5 ? Ddr5.Size : Spd.Size;
        if (bytes.Length < size)
        {
            MessageBox.Show(this, $"The file has {bytes.Length} bytes – a {(ddr5 ? "DDR5" : "DDR4")} SPD dump must have {size} bytes.",
                "Invalid SPD file", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (!ddr5 && bytes[2] != 0x0C && bytes[2] != 0x0E)
        {
            var r = MessageBox.Show(this, $"DRAM type byte is 0x{bytes[2]:X2} – neither DDR4 (0x0C) nor DDR5 (0x12).\nOpen it as DDR4 anyway?",
                "Unknown SPD type", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r != MessageBoxResult.Yes) return;
        }

        var data = new byte[size];
        Array.Copy(bytes, data, size);
        _data = data;
        _path = path;
        _source = sourceLabel;
        _dirty = sourceLabel is not null;   // read from the PC: not saved anywhere yet
        if (ddr5 != _ddr5) BuildTabs(ddr5);
        RefreshAll();
    }

    private bool SaveTo(string path)
    {
        if (_data is null) return false;
        try
        {
            if (_misc.AutoFixCrc) { if (_ddr5) Ddr5.FixCrc(_data); else Spd.FixCrc(_data); }
            File.WriteAllBytes(path, _data);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Save failed", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        _path = path;
        _source = null;
        _dirty = false;
        RefreshAll();
        return true;
    }

    private bool Save() => _path is null ? SaveAs() : SaveTo(_path);

    private bool SaveAs()
    {
        if (_data is null) return false;
        var dlg = new SaveFileDialog
        {
            Filter = FileFilter,
            FileName = _path is null ? "spd.bin" : Path.GetFileName(_path),
            InitialDirectory = _path is null ? "" : Path.GetDirectoryName(_path) ?? "",
        };
        return dlg.ShowDialog(this) == true && SaveTo(dlg.FileName);
    }

    private bool ConfirmDiscard()
    {
        if (!_dirty || _data is null) return true;
        var r = MessageBox.Show(this, "Save changes to the current SPD file?", AppTitle,
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return r switch
        {
            MessageBoxResult.Yes => Save(),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    // ---- UI events ---------------------------------------------------------------
    private void Open_Click(object sender, RoutedEventArgs e) => OpenDialog();
    private void Save_Click(object sender, RoutedEventArgs e) => Save();
    private void SaveAs_Click(object sender, RoutedEventArgs e) => SaveAs();
    private void Exit_Click(object sender, RoutedEventArgs e) => Close();
    private void FileBox_Click(object sender, MouseButtonEventArgs e) { e.Handled = true; OpenDialog(); }

    private void OpenDialog()
    {
        var dlg = new OpenFileDialog { Filter = FileFilter };
        if (dlg.ShowDialog(this) == true) Load(dlg.FileName);
    }

    private void OnKeys(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        switch (e.Key)
        {
            case Key.O:
                OpenDialog(); e.Handled = true; break;
            case Key.S when _data is not null:
                // move focus out so a value being typed is committed first
                Keyboard.ClearFocus();
                if (shift) SaveAs(); else Save();
                e.Handled = true;
                break;
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            Load(files[0]);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        Keyboard.ClearFocus();
        if (!ConfirmDiscard()) e.Cancel = true;
    }
}
