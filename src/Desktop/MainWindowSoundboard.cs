using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FlightStudio.Audio;
using FlightStudio.Core.Soundboard;
using FlightStudio.Core.Telemetry;
using Microsoft.Win32;

namespace FlightStudio.Desktop;

/// <summary>
/// Soundboard Studio: pads play local files/folders in place (no importing),
/// triggered by click, global hotkey (Stream Deck), HTTP API or flight events.
/// </summary>
public partial class MainWindow
{
    private SoundboardStore _soundStore = null!;
    private SoundboardEngine _soundEngine = null!;
    private HotkeyManager _hotkeys = null!;
    private readonly FlightEventDetector _eventDetector = new();
    private SoundPad? _selPad;

    private static readonly (FlightEventType Type, string Label)[] TriggerOptions =
    [
        (FlightEventType.SeatbeltSignOn, "Seatbelt sign ON"),
        (FlightEventType.SeatbeltSignOff, "Seatbelt sign OFF"),
        (FlightEventType.GearDown, "Gear down"),
        (FlightEventType.GearUp, "Gear up"),
        (FlightEventType.EngineStart, "Engine start"),
        (FlightEventType.EngineShutdown, "Engine shutdown"),
        (FlightEventType.ParkingBrakeSet, "Parking brake set"),
        (FlightEventType.ParkingBrakeReleased, "Parking brake released"),
        (FlightEventType.Takeoff, "Takeoff"),
        (FlightEventType.Touchdown, "Touchdown"),
    ];

    private void InitSoundboard()
    {
        _soundStore = new SoundboardStore();
        _soundEngine = new SoundboardEngine(_soundStore);
        _hotkeys = new HotkeyManager(this, padId => _soundEngine.PlayPad(padId));

        // Local HTTP trigger API (Stream Deck Companion / web-request plugins).
        _overlayServer.PlaySoundPad = id => _soundEngine.PlayPad(id);
        _overlayServer.StopAllSounds = () => _soundEngine.StopAll();
        _overlayServer.ListSoundPads = () => _soundStore.Pads
            .Select(p => new { p.Id, p.Name, p.Hotkey, PlayUrl = $"/api/soundboard/play/{p.Id}" });

        _suppressUi = true;
        foreach (var mode in Enum.GetValues<PlaybackMode>())
        {
            PadModeCombo.Items.Add(mode.ToString());
        }

        MasterVolumeSlider.Value = _soundStore.MasterVolume;
        MasterVolumeText.Text = $"{_soundStore.MasterVolume:P0}";
        _suppressUi = false;

        RefreshPadButtons();

        Loaded += (_, _) => RefreshHotkeys();
        Closed += (_, _) =>
        {
            _hotkeys.Dispose();
            _soundEngine.Dispose();
        };
    }

    /// <summary>Called from the telemetry pipeline: fires pads bound to flight events.</summary>
    private void HandleSoundTriggers(TelemetrySnapshot snapshot)
    {
        var events = _eventDetector.Update(snapshot);
        if (events.Count == 0)
        {
            return;
        }

        foreach (var pad in _soundStore.Pads)
        {
            if (pad.Triggers.Any(events.Contains))
            {
                _soundEngine.PlayPad(pad.Id);
            }
        }
    }

    private void RefreshHotkeys()
    {
        _hotkeys.ReplaceAll(_soundStore.Pads
            .Where(p => !string.IsNullOrWhiteSpace(p.Hotkey))
            .Select(p => (p.Id, p.Hotkey!)));
    }

    // ----- Pads -----

    private void RefreshPadButtons()
    {
        PadsPanel.Children.Clear();

        foreach (var pad in _soundStore.Pads)
        {
            bool selected = pad.Id == _selPad?.Id;
            int fileCount = pad.Sources.Count(s => s.Type == SoundSourceType.File);
            int folderCount = pad.Sources.Count(s => s.Type == SoundSourceType.Folder);
            string subtitle = !string.IsNullOrWhiteSpace(pad.Hotkey)
                ? pad.Hotkey!
                : folderCount > 0
                    ? $"{folderCount} folder(s)" + (fileCount > 0 ? $" + {fileCount} file(s)" : string.Empty)
                    : $"{fileCount} file(s)";

            var button = new Button
            {
                Margin = new Thickness(0, 0, 10, 10),
                Padding = new Thickness(18, 12, 18, 12),
                MinWidth = 120,
                Background = selected
                    ? (Brush)FindResource("Brush.Accent")
                    : (Brush)FindResource("Brush.PanelBorder"),
                Tag = pad,
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock
                        {
                            Text = $"▶  {pad.Name}",
                            FontSize = 14,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = Brushes.White,
                            HorizontalAlignment = HorizontalAlignment.Center,
                        },
                        new TextBlock
                        {
                            Text = subtitle,
                            FontSize = 11,
                            Foreground = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)),
                            HorizontalAlignment = HorizontalAlignment.Center,
                        },
                    },
                },
            };

            button.Click += (_, _) =>
            {
                _selPad = pad;
                _soundEngine.PlayPad(pad.Id);
                LoadPadEditor();
                RefreshPadButtons();
            };

            PadsPanel.Children.Add(button);
        }
    }

    private void OnAddPad(object sender, RoutedEventArgs e)
    {
        var pad = new SoundPad { Name = $"Pad {_soundStore.Pads.Count + 1}" };
        _soundStore.AddPad(pad);
        _selPad = pad;
        RefreshPadButtons();
        LoadPadEditor();
    }

    private void OnDeletePad(object sender, RoutedEventArgs e)
    {
        if (_selPad is null)
        {
            return;
        }

        var result = MessageBox.Show(this, $"Delete pad \"{_selPad.Name}\"?",
            "FLYmate Studio", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        _soundStore.RemovePad(_selPad.Id);
        _selPad = null;
        PadEditor.IsEnabled = false;
        RefreshPadButtons();
        RefreshHotkeys();
    }

    private void LoadPadEditor()
    {
        if (_selPad is null)
        {
            PadEditor.IsEnabled = false;
            return;
        }

        var pad = _soundStore.FindPad(_selPad.Id) ?? _selPad;
        _selPad = pad;

        PadEditor.IsEnabled = true;
        _suppressUi = true;

        PadNameBox.Text = pad.Name;
        PadModeCombo.SelectedIndex = (int)pad.Mode;
        PadHotkeyBox.Text = string.IsNullOrWhiteSpace(pad.Hotkey) ? "click, then press keys…" : pad.Hotkey;
        PadVolumeSlider.Value = pad.Volume;
        PadVolumeText.Text = $"{pad.Volume:P0}";
        PadUrlBox.Text = $"http://127.0.0.1:{_overlayServer.Port}/api/soundboard/play/{pad.Id}";

        RefreshPadSources();

        PadTriggersPanel.Items.Clear();
        foreach (var (type, label) in TriggerOptions)
        {
            var check = new CheckBox
            {
                Content = label,
                Tag = type,
                IsChecked = pad.Triggers.Contains(type),
            };
            check.Checked += OnPadTriggerToggled;
            check.Unchecked += OnPadTriggerToggled;
            PadTriggersPanel.Items.Add(check);
        }

        _suppressUi = false;
    }

    private void RefreshPadSources()
    {
        PadSourcesList.Items.Clear();
        if (_selPad is null)
        {
            return;
        }

        foreach (var source in _selPad.Sources)
        {
            bool exists = source.Type == SoundSourceType.File
                ? File.Exists(source.Path)
                : Directory.Exists(source.Path);

            string label = source.Type == SoundSourceType.Folder
                ? $"📁  {source.Path}"
                : $"🎵  {System.IO.Path.GetFileName(source.Path)}";

            PadSourcesList.Items.Add(new ListBoxItem
            {
                Content = label + (exists ? string.Empty : "   ⚠ missing"),
                Tag = source,
                ToolTip = source.Path,
            });
        }
    }

    // ----- Source handlers -----

    private void OnAddPadFiles(object sender, RoutedEventArgs e)
    {
        if (_selPad is null)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Choose sound files (played from their current location)",
            Filter = "Audio files (*.mp3;*.wav;*.aiff;*.wma;*.m4a)|*.mp3;*.wav;*.aiff;*.aif;*.wma;*.m4a",
            Multiselect = true,
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        foreach (var path in dialog.FileNames)
        {
            if (!_selPad.Sources.Any(s => s.Type == SoundSourceType.File
                && string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                _selPad.Sources.Add(new SoundSource { Type = SoundSourceType.File, Path = path });
            }
        }

        _soundStore.Save();
        RefreshPadSources();
        RefreshPadButtons();
    }

    private void OnAddPadFolder(object sender, RoutedEventArgs e)
    {
        if (_selPad is null)
        {
            return;
        }

        var dialog = new OpenFolderDialog
        {
            Title = "Choose a folder — every audio file inside will be played",
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        if (!_selPad.Sources.Any(s => s.Type == SoundSourceType.Folder
            && string.Equals(s.Path, dialog.FolderName, StringComparison.OrdinalIgnoreCase)))
        {
            _selPad.Sources.Add(new SoundSource { Type = SoundSourceType.Folder, Path = dialog.FolderName });
        }

        _soundStore.Save();
        RefreshPadSources();
        RefreshPadButtons();
    }

    private void OnRemovePadSource(object sender, RoutedEventArgs e)
    {
        if (_selPad is null || PadSourcesList.SelectedItem is not ListBoxItem { Tag: SoundSource source })
        {
            return;
        }

        _selPad.Sources.Remove(source);
        _soundStore.Save();
        RefreshPadSources();
        RefreshPadButtons();
    }

    // ----- Pad editor handlers -----

    private void OnPadNameChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUi || _selPad is null)
        {
            return;
        }

        _selPad.Name = PadNameBox.Text;
        _soundStore.Save();
        RefreshPadButtons();
    }

    private void OnPadModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi || _selPad is null || PadModeCombo.SelectedIndex < 0)
        {
            return;
        }

        _selPad.Mode = (PlaybackMode)PadModeCombo.SelectedIndex;
        _soundStore.Save();
    }

    private void OnPadVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (PadVolumeText is not null)
        {
            PadVolumeText.Text = $"{e.NewValue:P0}";
        }

        if (_suppressUi || _selPad is null)
        {
            return;
        }

        _selPad.Volume = Math.Round(e.NewValue, 2);
        _soundStore.Save();
    }

    private void OnHotkeyCapture(object sender, KeyEventArgs e)
    {
        if (_selPad is null)
        {
            return;
        }

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            return;
        }

        var gesture = HotkeyManager.FormatKeyGesture(key, Keyboard.Modifiers);
        if (gesture is null)
        {
            return; // modifier-only press
        }

        _selPad.Hotkey = gesture;
        PadHotkeyBox.Text = gesture;
        _soundStore.Save();
        RefreshHotkeys();
        RefreshPadButtons();
    }

    private void OnClearHotkey(object sender, RoutedEventArgs e)
    {
        if (_selPad is null)
        {
            return;
        }

        _selPad.Hotkey = null;
        PadHotkeyBox.Text = "click, then press keys…";
        _soundStore.Save();
        RefreshHotkeys();
        RefreshPadButtons();
    }

    private void OnPadTriggerToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressUi || _selPad is null)
        {
            return;
        }

        _selPad.Triggers = [.. PadTriggersPanel.Items
            .OfType<CheckBox>()
            .Where(c => c.IsChecked == true)
            .Select(c => (FlightEventType)c.Tag)];
        _soundStore.Save();
    }

    private void OnTestPad(object sender, RoutedEventArgs e)
    {
        if (_selPad is not null)
        {
            _soundEngine.PlayPad(_selPad.Id);
        }
    }

    private void OnCopyPadUrl(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(PadUrlBox.Text))
        {
            Clipboard.SetText(PadUrlBox.Text);
        }
    }

    // ----- Master controls -----

    private void OnMasterVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (MasterVolumeText is not null)
        {
            MasterVolumeText.Text = $"{e.NewValue:P0}";
        }

        if (_suppressUi || _soundStore is null)
        {
            return;
        }

        _soundStore.MasterVolume = Math.Round(e.NewValue, 2);
        _soundStore.Save();
    }

    private void OnStopAllSounds(object sender, RoutedEventArgs e) => _soundEngine.StopAll();
}
