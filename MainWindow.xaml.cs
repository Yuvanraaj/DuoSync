using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DualBluetoothAudio.Audio;
using DualBluetoothAudio.Models;
using NAudio.CoreAudioApi;

namespace DualBluetoothAudio;

public partial class MainWindow : Window
{
    private readonly AudioEngine _engine = new();
    private List<AudioDeviceInfo> _devices = new();
    private int _outputCount = 2;
    private readonly Queue<float> _waveformHistory = new();
    private const int WaveformBars = 18;
    private List<Rectangle> _waveformRects = new();

    public MainWindow()
    {
        InitializeComponent();
        _engine.StatusChanged += msg => Dispatch(() => SetStatus(msg, isError: false));
        _engine.ErrorOccurred  += msg => Dispatch(() => SetStatus(msg, isError: true));
        _engine.LevelChanged   += level => Dispatch(() => { LevelMeter.Value = level * 100; UpdateWaveform(level); });
        LoadDevices();
        InitWaveform();
        NavigateTo("Dashboard");
    }

    // ── Waveform ──────────────────────────────────────────────────────────────

    private void InitWaveform()
    {
        _waveformRects.Clear();
        WaveformCanvas.Children.Clear();

        for (int i = 0; i < WaveformBars; i++)
        {
            var rect = new Rectangle
            {
                Width = 8,
                Height = 4,
                RadiusX = 2,
                RadiusY = 2,
                Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1A3A5A"))
            };
            Canvas.SetLeft(rect, i * 11);
            Canvas.SetTop(rect, 24); // 28 - 4
            WaveformCanvas.Children.Add(rect);
            _waveformRects.Add(rect);
        }
    }

    private void UpdateWaveform(float level)
    {
        _waveformHistory.Enqueue(level);
        while (_waveformHistory.Count > WaveformBars)
            _waveformHistory.Dequeue();

        var history = _waveformHistory.ToArray();
        for (int i = 0; i < _waveformRects.Count; i++)
        {
            var rect = _waveformRects[i];
            float val = i < history.Length ? history[i] : 0f;
            double height = Math.Max(4, val * 24);
            rect.Height = height;

            Color color;
            if (val < 0.5f)
                color = (Color)ColorConverter.ConvertFromString("#4D9FFF");
            else if (val < 0.75f)
                color = (Color)ColorConverter.ConvertFromString("#2ECC94");
            else
                color = (Color)ColorConverter.ConvertFromString("#FF9F43");

            rect.Fill = new SolidColorBrush(color);
            Canvas.SetTop(rect, 28 - height);
        }
    }

    // ── Navigation ────────────────────────────────────────────────────────────

    private void NavBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
            NavigateTo(tag);
    }

    private void NavigateTo(string page)
    {
        // Show/hide pages
        PageDashboard.Visibility = page == "Dashboard" ? Visibility.Visible : Visibility.Collapsed;
        PageDevices.Visibility   = page == "Devices"   ? Visibility.Visible : Visibility.Collapsed;
        PageSync.Visibility      = page == "Sync"      ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility  = page == "Settings"  ? Visibility.Visible : Visibility.Collapsed;
        PagePresets.Visibility   = page == "Presets"   ? Visibility.Visible : Visibility.Collapsed;
        PageAbout.Visibility     = page == "About"     ? Visibility.Visible : Visibility.Collapsed;

        // Update header title
        if (HeaderTitle != null)
            HeaderTitle.Text = page;

        // Update nav button visual states
        var navBtns = new[] { NavDashboard, NavDevices, NavSync, NavSettings, NavPresets, NavAbout };
        foreach (var btn in navBtns)
        {
            if (btn == null) continue;
            bool selected = btn.Tag?.ToString() == page;
            btn.Background = selected
                ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0F1828"))
                : Brushes.Transparent;
            btn.Foreground = selected
                ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4D9FFF"))
                : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3A5070"));
        }
    }

    // ── Device loading ────────────────────────────────────────────────────────

    private void LoadDevices()
    {
        try
        {
            _devices = _engine.GetOutputDevices();

            SourceCombo.ItemsSource  = _devices;
            Device1Combo.ItemsSource = _devices;
            Device2Combo.ItemsSource = _devices;
            Device3Combo.ItemsSource = _devices;
            Device4Combo.ItemsSource = _devices;

            string defaultId = GetDefaultDeviceId();
            int defaultIdx = _devices.FindIndex(d => d.Id == defaultId);
            SourceCombo.SelectedIndex = defaultIdx >= 0 ? defaultIdx : ((_devices.Count > 0) ? 0 : -1);

            var nonSource = _devices.Where(d => d.Id != (SourceCombo.SelectedItem as AudioDeviceInfo)?.Id).ToList();
            if (nonSource.Count >= 1) Device1Combo.SelectedIndex = _devices.IndexOf(nonSource[0]);
            if (nonSource.Count >= 2) Device2Combo.SelectedIndex = _devices.IndexOf(nonSource[1]);
            if (nonSource.Count >= 3) Device3Combo.SelectedIndex = _devices.IndexOf(nonSource[2]);
            if (nonSource.Count >= 4) Device4Combo.SelectedIndex = _devices.IndexOf(nonSource[3]);

            UpdateDefaultDeviceLabel();
            SetStatus($"{_devices.Count} device(s) found. Select a capture source and outputs, then press Start Sharing.", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"Could not enumerate devices: {ex.Message}", isError: true);
        }
    }

    private static string GetDefaultDeviceId() => AudioPolicyConfig.GetDefaultDeviceId() ?? string.Empty;

    private void UpdateDefaultDeviceLabel()
    {
        if (CurrentDefaultLabel == null) return;
        string? defaultId = AudioPolicyConfig.GetDefaultDeviceId();
        var device = _devices.FirstOrDefault(d => d.Id == defaultId);
        CurrentDefaultLabel.Text = $"Windows default: {device?.FriendlyName ?? "unknown"}";
    }

    // ── Refresh ───────────────────────────────────────────────────────────────

    private void RefreshBtn_Click(object sender, RoutedEventArgs e)
    {
        if (IsStreaming()) return;
        LoadDevices();
    }

    // ── Windows Default ───────────────────────────────────────────────────────

    private void SetAsDefaultBtn_Click(object sender, RoutedEventArgs e)
    {
        if (SourceCombo.SelectedItem is not AudioDeviceInfo info) return;
        string? err = AudioPolicyConfig.SetDefaultDevice(info.Id);
        if (err == null)
        {
            UpdateDefaultDeviceLabel();
            SetStatus($"Windows default audio output → \"{info.FriendlyName}\"", isError: false);
        }
        else
        {
            SetStatus($"Could not change Windows default: {err}", isError: true);
        }
    }

    // ── Add / Remove device cards ─────────────────────────────────────────────

    private void AddDeviceBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_outputCount >= 4) return;
        _outputCount++;
        UpdateDeviceSection();
    }

    private void RemoveDevice3Btn_Click(object sender, RoutedEventArgs e)
    {
        _outputCount = 2;
        UpdateDeviceSection();
    }

    private void RemoveDevice4Btn_Click(object sender, RoutedEventArgs e)
    {
        _outputCount = 3;
        UpdateDeviceSection();
    }

    private void UpdateDeviceSection()
    {
        Device3Card.Visibility = _outputCount >= 3 ? Visibility.Visible : Visibility.Collapsed;
        Device4Card.Visibility = _outputCount >= 4 ? Visibility.Visible : Visibility.Collapsed;
        AddDeviceBtn.IsEnabled = _outputCount < 4;
        AddDeviceBtn.Content   = _outputCount >= 4 ? "Max Devices Reached" : "+ Add Device";
        UpdateStartButtonState();
    }

    // ── Test tones ────────────────────────────────────────────────────────────

    private void TestDevice1Btn_Click(object sender, RoutedEventArgs e)
    {
        if (Device1Combo.SelectedItem is AudioDeviceInfo info)
        {
            SetStatus($"Playing test tone on: {info.FriendlyName}", isError: false);
            _engine.PlayTestTone(info.Id);
        }
    }

    private void TestDevice2Btn_Click(object sender, RoutedEventArgs e)
    {
        if (Device2Combo.SelectedItem is AudioDeviceInfo info)
        {
            SetStatus($"Playing test tone on: {info.FriendlyName}", isError: false);
            _engine.PlayTestTone(info.Id);
        }
    }

    private void TestDevice3Btn_Click(object sender, RoutedEventArgs e)
    {
        if (Device3Combo.SelectedItem is AudioDeviceInfo info)
        {
            SetStatus($"Playing test tone on: {info.FriendlyName}", isError: false);
            _engine.PlayTestTone(info.Id);
        }
    }

    private void TestDevice4Btn_Click(object sender, RoutedEventArgs e)
    {
        if (Device4Combo.SelectedItem is AudioDeviceInfo info)
        {
            SetStatus($"Playing test tone on: {info.FriendlyName}", isError: false);
            _engine.PlayTestTone(info.Id);
        }
    }

    // ── Delay sliders ─────────────────────────────────────────────────────────

    private void DelaySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is not Slider slider) return;
        int ms = (int)e.NewValue;

        if (slider.Tag is string tagStr && int.TryParse(tagStr, out int outputIndex))
        {
            _engine.SetDelayMs(outputIndex, ms);

            // Update the corresponding label
            if (outputIndex == 1 && DelayLabel2 != null) DelayLabel2.Text = $"{ms} ms";
            else if (outputIndex == 2 && DelayLabel3 != null) DelayLabel3.Text = $"{ms} ms";
            else if (outputIndex == 3 && DelayLabel4 != null) DelayLabel4.Text = $"{ms} ms";
        }
    }

    private void ResetDelay_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;
        if (btn.Tag is string tagStr && int.TryParse(tagStr, out int sliderNum))
        {
            if (sliderNum == 2) DelaySlider2.Value = 0;
            else if (sliderNum == 3) DelaySlider3.Value = 0;
            else if (sliderNum == 4) DelaySlider4.Value = 0;
        }
    }

    // ── Start / Stop ──────────────────────────────────────────────────────────

    private void StartBtn_Click(object sender, RoutedEventArgs e)
    {
        if (SourceCombo.SelectedItem is not AudioDeviceInfo source)
        {
            SetStatus("Select a capture source before starting.", isError: true);
            return;
        }
        if (Device1Combo.SelectedItem is not AudioDeviceInfo dev1)
        {
            SetStatus("Select Device 1 before starting.", isError: true);
            return;
        }
        if (Device2Combo.SelectedItem is not AudioDeviceInfo dev2)
        {
            SetStatus("Select Device 2 before starting.", isError: true);
            return;
        }

        // Collect active output combos
        var activeInfos = new List<(AudioDeviceInfo info, int delayMs)>();
        activeInfos.Add((dev1, 0));
        activeInfos.Add((dev2, (int)DelaySlider2.Value));
        if (_outputCount >= 3 && Device3Combo.SelectedItem is AudioDeviceInfo dev3)
            activeInfos.Add((dev3, (int)DelaySlider3.Value));
        if (_outputCount >= 4 && Device4Combo.SelectedItem is AudioDeviceInfo dev4)
            activeInfos.Add((dev4, (int)DelaySlider4.Value));

        // Validate source != any output
        if (activeInfos.Any(x => x.info.Id == source.Id))
        {
            SetStatus("Capture source cannot be the same as an output device — this causes echo.", isError: true);
            return;
        }

        // Validate all active outputs are unique among themselves
        var outputIds = activeInfos.Select(x => x.info.Id).ToList();
        if (outputIds.Distinct().Count() != outputIds.Count)
        {
            SetStatus("All active output devices must be different.", isError: true);
            return;
        }

        var configs = activeInfos
            .Select(x => new OutputDeviceConfig(x.info.Device, x.delayMs))
            .ToList();

        SetStreamingState(true);
        _engine.Start(source.Device, configs);
        UpdateStats();
    }

    private void StopBtn_Click(object sender, RoutedEventArgs e)
    {
        _engine.Stop();
        SetStreamingState(false);
        ResetStats();
    }

    // ── UI state helpers ──────────────────────────────────────────────────────

    private void DeviceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateStartButtonState();
        if (TestDevice1Btn != null)
            TestDevice1Btn.IsEnabled = Device1Combo.SelectedItem != null && !IsStreaming();
        if (TestDevice2Btn != null)
            TestDevice2Btn.IsEnabled = Device2Combo.SelectedItem != null && !IsStreaming();
        if (TestDevice3Btn != null)
            TestDevice3Btn.IsEnabled = Device3Combo.SelectedItem != null && !IsStreaming();
        if (TestDevice4Btn != null)
            TestDevice4Btn.IsEnabled = Device4Combo.SelectedItem != null && !IsStreaming();
    }

    private void UpdateStartButtonState()
    {
        if (StartBtn == null) return;
        StartBtn.IsEnabled = !IsStreaming()
                             && SourceCombo.SelectedItem  != null
                             && Device1Combo.SelectedItem != null
                             && Device2Combo.SelectedItem != null;
    }

    private void SetStreamingState(bool streaming)
    {
        StartBtn.IsEnabled     = !streaming && SourceCombo.SelectedItem != null
                                            && Device1Combo.SelectedItem != null
                                            && Device2Combo.SelectedItem != null;
        StopBtn.IsEnabled         = streaming;
        RefreshBtn.IsEnabled      = !streaming;
        SourceCombo.IsEnabled     = !streaming;
        Device1Combo.IsEnabled    = !streaming;
        Device2Combo.IsEnabled    = !streaming;
        Device3Combo.IsEnabled    = !streaming;
        Device4Combo.IsEnabled    = !streaming;
        SetAsDefaultBtn.IsEnabled = !streaming;
        AddDeviceBtn.IsEnabled    = !streaming && _outputCount < 4;
        TestDevice1Btn.IsEnabled  = !streaming && Device1Combo.SelectedItem != null;
        TestDevice2Btn.IsEnabled  = !streaming && Device2Combo.SelectedItem != null;
        TestDevice3Btn.IsEnabled  = !streaming && Device3Combo.SelectedItem != null;
        TestDevice4Btn.IsEnabled  = !streaming && Device4Combo.SelectedItem != null;
        RemoveDevice3Btn.IsEnabled = !streaming;
        RemoveDevice4Btn.IsEnabled = !streaming;

        // Update sidebar status
        if (streaming)
        {
            SidebarStatusText.Text       = "Active";
            SidebarStatusText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2ECC94"));
            SidebarStatusDot.Fill        = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2ECC94"));
            SidebarStatusSubText.Text    = "Audio is streaming to devices";
        }
        else
        {
            SidebarStatusText.Text       = "Stopped";
            SidebarStatusText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF6B84"));
            SidebarStatusDot.Fill        = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF4D68"));
            SidebarStatusSubText.Text    = "Click 'Start Sharing' to begin";
            UpdateDefaultDeviceLabel();
        }
    }

    private bool IsStreaming() => StopBtn?.IsEnabled == true;

    private void UpdateStats()
    {
        if (_engine.ActiveFormat is { } fmt)
            StatSampleRate.Text = $"{fmt.SampleRate:N0} Hz";
        else
            StatSampleRate.Text = "—";

        int delay2Ms = (int)DelaySlider2.Value;
        StatLatency1.Text = "200 ms";
        StatLatency2.Text = $"{200 + delay2Ms} ms";
        StatDrift.Text    = "Active";
    }

    private void ResetStats()
    {
        StatSampleRate.Text = "—";
        StatLatency1.Text   = "—";
        StatLatency2.Text   = "—";
        StatDrift.Text      = "Inactive";
    }

    private void SetStatus(string message, bool isError)
    {
        // The old status panel is gone; just update sidebar sub text when idle
        if (isError)
        {
            SidebarStatusSubText.Text = message.Length > 80 ? message[..80] + "…" : message;
        }
        else if (!IsStreaming())
        {
            SidebarStatusSubText.Text = message.Length > 80 ? message[..80] + "…" : message;
        }
    }

    private void Dispatch(Action action)
    {
        if (Dispatcher.CheckAccess()) action();
        else Dispatcher.Invoke(action);
    }

    // ── Cleanup ───────────────────────────────────────────────────────────────

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        this.Activate();
        this.Focus();
        if (this.Top  < 0) this.Top  = 10;
        if (this.Left < 0) this.Left = 10;
    }

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        _engine.Dispose();
    }
}
