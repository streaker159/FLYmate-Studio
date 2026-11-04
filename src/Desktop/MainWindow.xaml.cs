using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FlightStudio.Core;
using FlightStudio.Core.FlightPhases;
using FlightStudio.Core.Licensing;
using FlightStudio.Core.Overlays;
using FlightStudio.Core.Simulator;
using FlightStudio.Core.Telemetry;
using FlightStudio.LocalServer;
using FlightStudio.SimConnectAdapter;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace FlightStudio.Desktop;

public partial class MainWindow : Window
{
    private readonly OverlayConfigStore _configStore = new();
    private readonly OverlayServer _overlayServer;
    private readonly FlightPhaseEngine _phaseEngine = new();
    private ISimulatorClient? _client;

    // Overlay Studio state
    private OverlayConfig? _selOverlay;
    private PanelConfig? _selPanel;
    private bool _suppressUi;
    private DispatcherTimer? _applyTimer;
    private bool _previewReady;

    private static readonly (string Label, int W, int H)[] SizePresets =
    [
        ("1920 × 1080 (Full HD)", 1920, 1080),
        ("2560 × 1440 (QHD)", 2560, 1440),
        ("3840 × 2160 (4K)", 3840, 2160),
    ];

    private static readonly (string Label, PanelAnchor Anchor)[] AnchorOptions =
    [
        ("Top left", PanelAnchor.TopLeft),
        ("Top centre", PanelAnchor.TopCenter),
        ("Top right", PanelAnchor.TopRight),
        ("Middle left", PanelAnchor.MiddleLeft),
        ("Centre", PanelAnchor.MiddleCenter),
        ("Middle right", PanelAnchor.MiddleRight),
        ("Bottom left", PanelAnchor.BottomLeft),
        ("Bottom centre", PanelAnchor.BottomCenter),
        ("Bottom right", PanelAnchor.BottomRight),
    ];

    private static readonly string[] ColorPalette =
    [
        "#FFFFFF", "#EAF1FF", "#8FA8CC", "#0C1018", "#000000",
        "#F25F5F", "#F2B04F", "#F7E34F", "#4FD58A", "#4FC9F7",
        "#4F8DF7", "#B14FF7", "#F74FD0",
    ];

    public MainWindow()
    {
        InitializeComponent();
        _overlayServer = new OverlayServer(_configStore);
        _overlayServer.StateChanged += (_, _) => Dispatcher.BeginInvoke(UpdateOverlayStatus);

        InitStudioCombos();
        LoadOverlayList();
        InitSoundboard();
        InitChat();

        Loaded += OnLoaded;
        Closed += async (_, _) =>
        {
            if (_client is not null)
            {
                await _client.StopAsync();
            }

            await _overlayServer.StopAsync();
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Start the loopback-only overlay server automatically so OBS can connect
        // without extra clicks. Creators can still stop it from the dashboard.
        try
        {
            await _overlayServer.StartAsync();
        }
        catch (Exception ex)
        {
            OverlayStatusText.Text = "Failed";
            OverlayClientsText.Text = ex.Message;
        }

        UpdateOverlayStatus();
        await InitPreviewAsync();

        // Silent update check at startup (prompts only when an update exists).
        VersionText.Text = $"v{UpdateService.CurrentVersion}";
        _ = UpdateService.CheckAndUpdateAsync(this, interactive: false);
    }

    private void OnProfile(object sender, RoutedEventArgs e)
    {
        if (!BetaAccess.TryGetActivation(out var activation) || activation is null)
        {
            MessageBox.Show(this, "No activated account on this device.", "Profile");
            return;
        }

        var reveal = MessageBox.Show(this,
            "Your account email is hidden. Show it on screen?", "Profile",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (reveal == MessageBoxResult.Yes)
        {
            MessageBox.Show(this, activation.Email, "Profile");
        }
    }

    private async void OnCheckForUpdates(object sender, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        UpdateButton.Content = "Checking…";
        try
        {
            var status = await UpdateService.CheckAndUpdateAsync(this, interactive: true);
            UpdateButton.Content = string.IsNullOrEmpty(status) ? "Check for updates" : status;
        }
        finally
        {
            UpdateButton.IsEnabled = true;
        }
    }

    private async Task InitPreviewAsync()
    {
        try
        {
            PreviewWeb.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 20, 26, 40);
            await PreviewWeb.EnsureCoreWebView2Async();
            PreviewWeb.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            PreviewWeb.CoreWebView2.Settings.IsZoomControlEnabled = false;
            PreviewWeb.CoreWebView2.WebMessageReceived += OnPreviewMessage;
            _previewReady = true;
            UpdatePreview();
        }
        catch (Exception ex)
        {
            PreviewHint.Text = $"preview unavailable: {ex.Message}";
        }
    }

    private void UpdatePreview()
    {
        if (!_previewReady || _selOverlay is null || !_overlayServer.IsRunning)
        {
            return;
        }

        UpdatePreviewAspect();

        var url = _overlayServer.OverlayUrl(_selOverlay.Id) + "?edit=1&sample=1";
        if (PreviewWeb.Source?.ToString() != url)
        {
            PreviewWeb.Source = new Uri(url);
        }
    }

    private void OnPreviewFrameSizeChanged(object sender, SizeChangedEventArgs e) => UpdatePreviewAspect();

    /// <summary>
    /// Suspends the preview browser while other tabs are active — it holds the
    /// most memory in the app and is only useful inside Overlay Studio.
    /// </summary>
    private async void OnMainTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_previewReady || e.Source != MainTabs)
        {
            return;
        }

        bool onStudio = MainTabs.SelectedIndex == 1;

        try
        {
            if (onStudio)
            {
                PreviewWeb.Visibility = Visibility.Visible;
                PreviewWeb.CoreWebView2?.Resume();
            }
            else if (PreviewWeb.CoreWebView2 is { } core)
            {
                PreviewWeb.Visibility = Visibility.Hidden;
                await core.TrySuspendAsync();
            }
        }
        catch (Exception)
        {
            // Suspension is a best-effort optimisation.
        }
    }

    /// <summary>
    /// Keeps the preview window at the canvas aspect ratio (e.g. 16:9 for 1080p)
    /// so the visible area exactly matches the screen boundaries.
    /// </summary>
    private void UpdatePreviewAspect()
    {
        if (_selOverlay is null || PreviewFrame.ActualWidth <= 0 || _selOverlay.Width <= 0)
        {
            return;
        }

        double h = PreviewFrame.ActualWidth * _selOverlay.Height / _selOverlay.Width;
        PreviewWeb.Height = Math.Clamp(h, 120, 330);
    }

    /// <summary>
    /// Receives drag/resize/select interactions from the live preview
    /// (the overlay page posts messages in edit mode).
    /// </summary>
    private void OnPreviewMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            var type = root.GetProperty("type").GetString();
            var panelId = root.GetProperty("panelId").GetString();
            var panel = _selOverlay?.Panels.FirstOrDefault(p => p.Id == panelId);
            if (panel is null)
            {
                return;
            }

            switch (type)
            {
                case "select":
                    SelectPanelInList(panel);
                    break;

                case "move":
                    panel.OffsetX = root.GetProperty("offsetX").GetInt32();
                    panel.OffsetY = root.GetProperty("offsetY").GetInt32();
                    if (panel == _selPanel)
                    {
                        _suppressUi = true;
                        OffsetXBox.Text = panel.OffsetX.ToString();
                        OffsetYBox.Text = panel.OffsetY.ToString();
                        _suppressUi = false;
                    }

                    ScheduleLiveApply();
                    break;

                case "resize":
                    if (root.TryGetProperty("scale", out var scale))
                    {
                        panel.Scale = Math.Round(scale.GetDouble(), 2);
                        if (panel == _selPanel)
                        {
                            _suppressUi = true;
                            ScaleSlider.Value = panel.Scale;
                            ScaleValueText.Text = $"{panel.Scale:P0}";
                            _suppressUi = false;
                        }
                    }

                    if (root.TryGetProperty("width", out var width))
                    {
                        panel.ImageWidthPx = width.GetInt32();
                        if (panel == _selPanel)
                        {
                            _suppressUi = true;
                            ImageWidthBox.Text = panel.ImageWidthPx.ToString();
                            _suppressUi = false;
                        }
                    }

                    ScheduleLiveApply();
                    break;
            }
        }
        catch (Exception)
        {
            // Malformed preview message — ignore.
        }
    }

    private void SelectPanelInList(PanelConfig panel)
    {
        foreach (var obj in PanelList.Items)
        {
            if (obj is ListBoxItem item && ReferenceEquals(item.Tag, panel))
            {
                if (!ReferenceEquals(PanelList.SelectedItem, item))
                {
                    PanelList.SelectedItem = item;
                }

                return;
            }
        }
    }

    /// <summary>
    /// Debounced live apply: edits broadcast to the preview and all connected
    /// overlays ~250 ms after the last change. Save &amp; Apply persists to disk.
    /// </summary>
    private void ScheduleLiveApply()
    {
        if (_applyTimer is null)
        {
            _applyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _applyTimer.Tick += (_, _) =>
            {
                _applyTimer!.Stop();
                BroadcastConfigs();
            };
        }

        _applyTimer.Stop();
        _applyTimer.Start();
    }

    // ----- Simulator source control -----

    private async void OnStartMock(object sender, RoutedEventArgs e)
    {
        await SwitchClientAsync(new MockSimulatorClient());
    }

    private async void OnConnectSim(object sender, RoutedEventArgs e)
    {
        var client = new SimConnectClient();
        await SwitchClientAsync(client);

        if (client.ConnectionState == SimulatorConnectionState.Failed && client.LastError is { } error)
        {
            SimSourceText.Text = error;
        }
    }

    private async void OnStop(object sender, RoutedEventArgs e)
    {
        if (_client is not null)
        {
            await _client.StopAsync();
            _client.TelemetryReceived -= OnTelemetry;
            _client.ConnectionStateChanged -= OnConnectionStateChanged;
            _client = null;
        }

        UpdateSimStatus(SimulatorConnectionState.Disconnected, null);
    }

    private async Task SwitchClientAsync(ISimulatorClient client)
    {
        if (_client is not null)
        {
            await _client.StopAsync();
            _client.TelemetryReceived -= OnTelemetry;
            _client.ConnectionStateChanged -= OnConnectionStateChanged;
        }

        _client = client;
        client.TelemetryReceived += OnTelemetry;
        client.ConnectionStateChanged += OnConnectionStateChanged;
        await client.StartAsync();
        UpdateSimStatus(client.ConnectionState, client.Name);
    }

    private void OnConnectionStateChanged(object? sender, SimulatorConnectionState state)
    {
        Dispatcher.BeginInvoke(() => UpdateSimStatus(state, (sender as ISimulatorClient)?.Name));
    }

    private void OnTelemetry(object? sender, TelemetrySnapshot snapshot)
    {
        var phase = _phaseEngine.Update(snapshot);
        var sourceName = (sender as ISimulatorClient)?.Name ?? "unknown";

        // Push to overlays off the UI thread; update UI on the dispatcher.
        _overlayServer.Publish(snapshot, phase, sourceName);

        // Automatic soundboard triggers (seatbelt sign, gear, touchdown, …).
        HandleSoundTriggers(snapshot);

        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => UpdateTelemetryUi(snapshot, phase));
    }

    // ----- Overlay server control -----

    private async void OnToggleOverlay(object sender, RoutedEventArgs e)
    {
        OverlayToggleButton.IsEnabled = false;
        try
        {
            if (_overlayServer.IsRunning)
            {
                await _overlayServer.StopAsync();
            }
            else
            {
                await _overlayServer.StartAsync();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Overlay server error: {ex.Message}", "FLYmate Studio",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            OverlayToggleButton.IsEnabled = true;
            UpdateOverlayStatus();
        }
    }

    private void OnCopyUrl(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(_overlayServer.FullOverlayUrl);
        CopyUrlButton.Content = "Copied ✓";
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            CopyUrlButton.Content = "Copy Overlay URL";
            timer.Stop();
        };
        timer.Start();
    }

    private void OnDisableViewerControls_Removed()
    {
        // Replaced by the chat-store-backed implementation in MainWindowChat.cs.
    }

    // ----- Dashboard UI updates -----

    private void UpdateSimStatus(SimulatorConnectionState state, string? sourceName)
    {
        SimStatusText.Text = state switch
        {
            SimulatorConnectionState.Connected => "Connected",
            SimulatorConnectionState.Connecting => "Connecting…",
            SimulatorConnectionState.Reconnecting => "Reconnecting…",
            SimulatorConnectionState.Failed => "Unavailable",
            _ => "Disconnected",
        };
        SimStatusText.Foreground = state switch
        {
            SimulatorConnectionState.Connected => (Brush)FindResource("Brush.Good"),
            SimulatorConnectionState.Failed => (Brush)FindResource("Brush.Bad"),
            SimulatorConnectionState.Disconnected => (Brush)FindResource("Brush.TextMuted"),
            _ => (Brush)FindResource("Brush.Warn"),
        };
        SimSourceText.Text = sourceName ?? string.Empty;

        if (state == SimulatorConnectionState.Disconnected)
        {
            AircraftText.Text = "—";
            PhaseText.Text = string.Empty;
            AltText.Text = IasText.Text = GsText.Text = VsText.Text = HdgText.Text = FuelText.Text = "—";
        }
    }

    private void UpdateTelemetryUi(TelemetrySnapshot s, FlightPhase phase)
    {
        AircraftText.Text = s.AircraftTitle.HasValue ? s.AircraftTitle.Value : "—";
        PhaseText.Text = phase == FlightPhase.Unknown ? string.Empty : $"Phase: {Humanize(phase)}";

        AltText.Text = Format(s.IndicatedAltitudeFeet, "N0");
        IasText.Text = Format(s.IndicatedAirspeedKnots, "N0");
        GsText.Text = Format(s.GroundSpeedKnots, "N0");
        VsText.Text = Format(s.VerticalSpeedFpm, "N0");
        HdgText.Text = Format(s.MagneticHeadingDegrees, "N0");
        FuelText.Text = Format(s.FuelPercent, "N1");
    }

    private void UpdateOverlayStatus()
    {
        bool running = _overlayServer.IsRunning;
        OverlayStatusText.Text = running ? "Running" : "Stopped";
        OverlayStatusText.Foreground = running
            ? (Brush)FindResource("Brush.Good")
            : (Brush)FindResource("Brush.TextMuted");
        OverlayClientsText.Text = running
            ? $"{_configStore.Overlays.Count} overlay(s)   •   {_overlayServer.ConnectedClientCount} connected client(s)"
            : string.Empty;
        OverlayToggleButton.Content = running ? "Stop Overlay Server" : "Start Overlay Server";
        CopyUrlButton.IsEnabled = running;
        UpdateStudioUrl();
        UpdatePreview();
    }

    private static string Format(TelemetryValue<double> v, string format) =>
        v.HasValue ? v.Value.ToString(format) : "—";

    private static string Humanize(FlightPhase phase) => phase switch
    {
        FlightPhase.TaxiOut => "Taxi out",
        FlightPhase.TakeoffRoll => "Takeoff roll",
        FlightPhase.InitialClimb => "Initial climb",
        FlightPhase.FinalApproach => "Final approach",
        FlightPhase.TaxiIn => "Taxi in",
        _ => phase.ToString(),
    };

    // ================= OVERLAY STUDIO =================

    private void InitStudioCombos()
    {
        foreach (var (label, _, _) in SizePresets)
        {
            SizePresetCombo.Items.Add(label);
        }

        SizePresetCombo.Items.Add("Custom");

        foreach (var (label, _) in AnchorOptions)
        {
            AnchorCombo.Items.Add(label);
        }

        OrientationCombo.Items.Add("Horizontal");
        OrientationCombo.Items.Add("Vertical");
    }

    private void LoadOverlayList(string? selectId = null)
    {
        _suppressUi = true;
        OverlayList.Items.Clear();

        foreach (var overlay in _configStore.Overlays)
        {
            OverlayList.Items.Add(new ListBoxItem { Content = overlay.Name, Tag = overlay });
        }

        _suppressUi = false;

        if (OverlayList.Items.Count > 0)
        {
            int index = 0;
            if (selectId is not null)
            {
                for (int i = 0; i < OverlayList.Items.Count; i++)
                {
                    if (((OverlayConfig)((ListBoxItem)OverlayList.Items[i]).Tag).Id == selectId)
                    {
                        index = i;
                        break;
                    }
                }
            }

            OverlayList.SelectedIndex = index;
        }
        else
        {
            _selOverlay = null;
            EditorRoot.IsEnabled = false;
        }
    }

    private void OnOverlaySelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi || OverlayList.SelectedItem is not ListBoxItem item)
        {
            return;
        }

        _selOverlay = (OverlayConfig)item.Tag;
        EditorRoot.IsEnabled = true;
        LoadOverlayEditor();
        UpdatePreview();
    }

    private void LoadOverlayEditor()
    {
        if (_selOverlay is null)
        {
            return;
        }

        _suppressUi = true;
        OverlayNameBox.Text = _selOverlay.Name;
        UseManualRouteBox.IsChecked = _selOverlay.UseManualRoute;
        ShowRouteCitiesBox.IsChecked = _selOverlay.ShowRouteCities;
        DepartureCodeBox.Text = _selOverlay.DepartureCode;
        DestinationCodeBox.Text = _selOverlay.DestinationCode;
        DepartureCityBox.Text = _selOverlay.DepartureCity;
        DestinationCityBox.Text = _selOverlay.DestinationCity;
        WidthBox.Text = _selOverlay.Width.ToString();
        HeightBox.Text = _selOverlay.Height.ToString();
        SyncSizePreset();
        UpdateStudioUrl();

        PanelList.Items.Clear();
        foreach (var panel in _selOverlay.Panels)
        {
            PanelList.Items.Add(new ListBoxItem { Content = panel.Name, Tag = panel });
        }

        _suppressUi = false;

        if (PanelList.Items.Count > 0)
        {
            PanelList.SelectedIndex = 0;
        }
        else
        {
            _selPanel = null;
            PanelEditor.IsEnabled = false;
        }
    }

    private void OnPanelSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi || PanelList.SelectedItem is not ListBoxItem item)
        {
            return;
        }

        _selPanel = (PanelConfig)item.Tag;
        PanelEditor.IsEnabled = true;
        LoadPanelEditor();
    }

    private void LoadPanelEditor()
    {
        if (_selPanel is null)
        {
            return;
        }

        _suppressUi = true;
        PanelNameBox.Text = _selPanel.Name;
        AnchorCombo.SelectedIndex = Array.FindIndex(AnchorOptions, o => o.Anchor == _selPanel.Anchor);
        OrientationCombo.SelectedIndex = _selPanel.Orientation == PanelOrientation.Vertical ? 1 : 0;
        OffsetXBox.Text = _selPanel.OffsetX.ToString();
        OffsetYBox.Text = _selPanel.OffsetY.ToString();
        ScaleSlider.Value = _selPanel.Scale;
        OpacitySlider.Value = _selPanel.BackgroundOpacity;
        ScaleValueText.Text = $"{_selPanel.Scale:P0}";
        OpacityValueText.Text = $"{_selPanel.BackgroundOpacity:P0}";
        ShowLabelsCheck.IsChecked = _selPanel.ShowLabels;
        ShowBorderCheck.IsChecked = _selPanel.ShowBorder;
        RadiusSlider.Value = _selPanel.CornerRadius;
        RadiusValueText.Text = $"{_selPanel.CornerRadius} px";

        // Image panels show image controls; field panels show the field toggles.
        bool isImage = _selPanel.Kind == PanelKind.Image;
        ImageSection.Visibility = isImage ? Visibility.Visible : Visibility.Collapsed;
        FieldsHeader.Visibility = isImage ? Visibility.Collapsed : Visibility.Visible;
        FieldsPanel.Visibility = isImage ? Visibility.Collapsed : Visibility.Visible;

        UpdateProgressSection();

        if (isImage)
        {
            ImageFileText.Text = _selPanel.ImageFile ?? "(no image chosen)";
            ImageWidthBox.Text = _selPanel.ImageWidthPx.ToString();
            ImageOpacitySlider.Value = _selPanel.ImageOpacity;
            ImageOpacityText.Text = $"{_selPanel.ImageOpacity:P0}";
        }

        BuildColorEditors();

        FieldsPanel.Items.Clear();
        foreach (var def in TelemetryFieldCatalogue.All)
        {
            var check = new CheckBox
            {
                Content = def.Label,
                Tag = def.Key,
                IsChecked = _selPanel.Fields.Contains(def.Key),
            };
            check.Checked += OnFieldToggled;
            check.Unchecked += OnFieldToggled;
            FieldsPanel.Items.Add(check);
        }

        _suppressUi = false;
    }

    private void UpdateStudioUrl()
    {
        if (OverlayUrlBox is null)
        {
            return;
        }

        OverlayUrlBox.Text = _selOverlay is null
            ? string.Empty
            : _overlayServer.OverlayUrl(_selOverlay.Id);
    }

    private void SyncSizePreset()
    {
        int match = Array.FindIndex(SizePresets, p => p.W == _selOverlay!.Width && p.H == _selOverlay.Height);
        SizePresetCombo.SelectedIndex = match >= 0 ? match : SizePresets.Length; // last = Custom
    }

    // ----- Overlay settings handlers -----

    private void OnRouteChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressUi || _selOverlay is null) return;
        _selOverlay.UseManualRoute = UseManualRouteBox.IsChecked == true;
        _selOverlay.ShowRouteCities = ShowRouteCitiesBox.IsChecked == true;
        _selOverlay.DepartureCode = DepartureCodeBox.Text.Trim();
        _selOverlay.DestinationCode = DestinationCodeBox.Text.Trim();
        _selOverlay.DepartureCity = DepartureCityBox.Text.Trim();
        _selOverlay.DestinationCity = DestinationCityBox.Text.Trim();
        ScheduleLiveApply();
    }

    private void OnOverlayNameChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUi || _selOverlay is null)
        {
            return;
        }

        _selOverlay.Name = OverlayNameBox.Text;

        if (OverlayList.SelectedItem is ListBoxItem item)
        {
            item.Content = _selOverlay.Name;
        }

        ScheduleLiveApply();
    }

    private void OnSizePresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi || _selOverlay is null || SizePresetCombo.SelectedIndex < 0
            || SizePresetCombo.SelectedIndex >= SizePresets.Length)
        {
            return;
        }

        var (_, w, h) = SizePresets[SizePresetCombo.SelectedIndex];
        _selOverlay.Width = w;
        _selOverlay.Height = h;

        _suppressUi = true;
        WidthBox.Text = w.ToString();
        HeightBox.Text = h.ToString();
        _suppressUi = false;
        UpdatePreviewAspect();
        ScheduleLiveApply();
    }

    private void OnSizeBoxChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUi || _selOverlay is null)
        {
            return;
        }

        if (int.TryParse(WidthBox.Text, out int w) && w > 0)
        {
            _selOverlay.Width = w;
        }

        if (int.TryParse(HeightBox.Text, out int h) && h > 0)
        {
            _selOverlay.Height = h;
        }

        _suppressUi = true;
        SyncSizePreset();
        _suppressUi = false;
        UpdatePreviewAspect();
        ScheduleLiveApply();
    }

    private void OnCopyStudioUrl(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(OverlayUrlBox.Text))
        {
            Clipboard.SetText(OverlayUrlBox.Text);
            SaveHintText.Text = "URL copied — add it as a Browser Source in OBS or Streamlabs.";
        }
    }

    // ----- Overlay list buttons -----

    private void OnAddOverlay(object sender, RoutedEventArgs e)
    {
        var overlay = new OverlayConfig
        {
            Name = $"Overlay {_configStore.Overlays.Count + 1}",
            Panels =
            [
                new PanelConfig
                {
                    Name = "Panel 1",
                    Fields = ["indicatedAltitudeFeet", "indicatedAirspeedKnots", "groundSpeedKnots"],
                },
            ],
        };
        _configStore.Add(overlay);
        LoadOverlayList(overlay.Id);
        BroadcastConfigs();
    }

    private void OnDuplicateOverlay(object sender, RoutedEventArgs e)
    {
        if (_selOverlay is null)
        {
            return;
        }

        var copy = _selOverlay.Clone();
        copy.Name = $"{_selOverlay.Name} copy";
        _configStore.Add(copy);
        LoadOverlayList(copy.Id);
        BroadcastConfigs();
    }

    private void OnDeleteOverlay(object sender, RoutedEventArgs e)
    {
        if (_selOverlay is null)
        {
            return;
        }

        var result = MessageBox.Show(this,
            $"Delete overlay \"{_selOverlay.Name}\"? Browser sources using its URL will stop displaying data.",
            "FLYmate Studio", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        _configStore.Remove(_selOverlay.Id);
        _selOverlay = null;
        LoadOverlayList();
        BroadcastConfigs();
    }

    // ----- Panel buttons -----

    private void OnAddPanel(object sender, RoutedEventArgs e)
    {
        if (_selOverlay is null)
        {
            return;
        }

        var panel = new PanelConfig
        {
            Name = $"Panel {_selOverlay.Panels.Count + 1}",
            Fields = ["indicatedAltitudeFeet", "indicatedAirspeedKnots"],
        };
        _selOverlay.Panels.Add(panel);
        _configStore.Save();

        var item = new ListBoxItem { Content = panel.Name, Tag = panel };
        PanelList.Items.Add(item);
        PanelList.SelectedItem = item;
        ScheduleLiveApply();
    }

    private void OnDuplicatePanel(object sender, RoutedEventArgs e)
    {
        if (_selOverlay is null || _selPanel is null)
        {
            return;
        }

        var copy = _selPanel.Clone();
        copy.Name = $"{_selPanel.Name} copy";
        copy.OffsetX += 20;
        copy.OffsetY += 20;
        _selOverlay.Panels.Add(copy);
        _configStore.Save();

        var item = new ListBoxItem { Content = copy.Name, Tag = copy };
        PanelList.Items.Add(item);
        PanelList.SelectedItem = item;
        ScheduleLiveApply();
    }

    private void OnDeletePanel(object sender, RoutedEventArgs e)
    {
        if (_selOverlay is null || _selPanel is null)
        {
            return;
        }

        _selOverlay.Panels.Remove(_selPanel);
        _selPanel = null;
        _configStore.Save();
        LoadOverlayEditor();
        ScheduleLiveApply();
    }

    /// <summary>Right-click selects the panel under the cursor before the menu opens.</summary>
    private void OnPanelListRightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(PanelList, (DependencyObject)e.OriginalSource) is ListBoxItem item)
        {
            item.IsSelected = true;
        }
    }

    private void OnAddImagePanel(object sender, RoutedEventArgs e)
    {
        if (_selOverlay is null)
        {
            return;
        }

        var file = ImportImage();
        if (file is null)
        {
            return;
        }

        var panel = new PanelConfig
        {
            Name = "Logo",
            Kind = PanelKind.Image,
            ImageFile = file.StoredName,
            ImageWidthPx = 300,
            Anchor = PanelAnchor.MiddleCenter,
            OffsetX = 0,
            OffsetY = 0,
            BackgroundOpacity = 0,
            ShowBorder = false,
            ShowLabels = false,
        };
        _selOverlay.Panels.Add(panel);

        var item = new ListBoxItem { Content = panel.Name, Tag = panel };
        PanelList.Items.Add(item);
        PanelList.SelectedItem = item;
        ScheduleLiveApply();
    }

    private void OnChooseImage(object sender, RoutedEventArgs e)
    {
        if (_selPanel is null || _selPanel.Kind != PanelKind.Image)
        {
            return;
        }

        var file = ImportImage();
        if (file is null)
        {
            return;
        }

        _selPanel.ImageFile = file.StoredName;
        ImageFileText.Text = file.DisplayName;
        ScheduleLiveApply();
    }

    private sealed record ImportedImage(string StoredName, string DisplayName);

    /// <summary>Copies a creator-chosen image into the app media library.</summary>
    private ImportedImage? ImportImage()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a logo or image",
            Filter = "Images (*.png;*.jpg;*.jpeg;*.webp;*.gif)|*.png;*.jpg;*.jpeg;*.webp;*.gif",
        };

        if (dialog.ShowDialog(this) != true)
        {
            return null;
        }

        try
        {
            Directory.CreateDirectory(AppPaths.ImagesDirectory);
            var ext = System.IO.Path.GetExtension(dialog.FileName).ToLowerInvariant();
            var storedName = $"{OverlayConfig.NewId()}{ext}";
            File.Copy(dialog.FileName, System.IO.Path.Combine(AppPaths.ImagesDirectory, storedName));
            return new ImportedImage(storedName, System.IO.Path.GetFileName(dialog.FileName));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not import the image: {ex.Message}", "FLYmate Studio",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }

    private void OnImageWidthChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUi || _selPanel is null)
        {
            return;
        }

        if (int.TryParse(ImageWidthBox.Text, out int w) && w > 0)
        {
            _selPanel.ImageWidthPx = w;
            ScheduleLiveApply();
        }
    }

    private void OnImageOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ImageOpacityText is not null)
        {
            ImageOpacityText.Text = $"{e.NewValue:P0}";
        }

        if (_suppressUi || _selPanel is null)
        {
            return;
        }

        _selPanel.ImageOpacity = Math.Round(e.NewValue, 2);
        ScheduleLiveApply();
    }

    // ----- Panel settings handlers -----

    private void OnPanelNameChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUi || _selPanel is null)
        {
            return;
        }

        _selPanel.Name = PanelNameBox.Text;

        if (PanelList.SelectedItem is ListBoxItem item)
        {
            item.Content = _selPanel.Name;
        }
    }

    private void OnPanelSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressUi || _selPanel is null)
        {
            return;
        }

        if (AnchorCombo.SelectedIndex >= 0)
        {
            _selPanel.Anchor = AnchorOptions[AnchorCombo.SelectedIndex].Anchor;
        }

        _selPanel.Orientation = OrientationCombo.SelectedIndex == 1
            ? PanelOrientation.Vertical
            : PanelOrientation.Horizontal;

        _selPanel.ShowLabels = ShowLabelsCheck.IsChecked == true;
        _selPanel.ShowBorder = ShowBorderCheck.IsChecked == true;
        ScheduleLiveApply();
    }

    private void OnRadiusChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (RadiusValueText is not null)
        {
            RadiusValueText.Text = $"{(int)e.NewValue} px";
        }

        if (_suppressUi || _selPanel is null)
        {
            return;
        }

        _selPanel.CornerRadius = (int)e.NewValue;
        ScheduleLiveApply();
    }

    // ----- Colour editors -----

    private void BuildColorEditors()
    {
        ColorsPanel.Children.Clear();

        if (_selPanel is null)
        {
            return;
        }

        AddColorRow("Text", () => _selPanel.TextColor, v => _selPanel.TextColor = v);
        AddColorRow("Labels", () => _selPanel.LabelColor, v => _selPanel.LabelColor = v);
        AddColorRow("Background", () => _selPanel.BackgroundColor, v => _selPanel.BackgroundColor = v);
        AddColorRow("Border", () => _selPanel.BorderColor, v => _selPanel.BorderColor = v);
        AddColorRow("Accent / bar", () => _selPanel.AccentColor, v => _selPanel.AccentColor = v);
        AddColorRow("Bar track", () => _selPanel.ProgressTrackColor, v => _selPanel.ProgressTrackColor = v);
    }

    private void AddColorRow(string label, Func<string> get, Action<string> set)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };

        row.Children.Add(new TextBlock
        {
            Text = label,
            Width = 86,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)FindResource("Brush.TextMuted"),
            FontSize = 12,
        });

        var preview = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(4),
            BorderBrush = (Brush)FindResource("Brush.PanelBorder"),
            BorderThickness = new Thickness(1),
            Background = ToBrush(get()),
            Margin = new Thickness(0, 0, 8, 0),
        };
        row.Children.Add(preview);

        var hexBox = new TextBox { Text = get(), Width = 78, Margin = new Thickness(0, 0, 10, 0) };
        hexBox.TextChanged += (_, _) =>
        {
            if (_suppressUi)
            {
                return;
            }

            var hex = hexBox.Text.Trim();
            if (IsValidHex(hex))
            {
                set(hex);
                preview.Background = ToBrush(hex);
                ScheduleLiveApply();
            }
        };
        row.Children.Add(hexBox);

        foreach (var swatchHex in ColorPalette)
        {
            var swatch = new Button
            {
                Width = 20,
                Height = 20,
                Margin = new Thickness(2, 0, 2, 0),
                Padding = new Thickness(0),
                Background = ToBrush(swatchHex),
                Tag = swatchHex,
                ToolTip = swatchHex,
            };
            swatch.Click += (_, _) => hexBox.Text = swatchHex;
            row.Children.Add(swatch);
        }

        ColorsPanel.Children.Add(row);
    }

    private static bool IsValidHex(string hex) =>
        hex.Length == 7 && hex[0] == '#' && hex.Skip(1).All(Uri.IsHexDigit);

    private static SolidColorBrush ToBrush(string hex)
    {
        try
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }
        catch
        {
            return new SolidColorBrush(Colors.Transparent);
        }
    }

    private void OnOffsetChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUi || _selPanel is null)
        {
            return;
        }

        if (int.TryParse(OffsetXBox.Text, out int x))
        {
            _selPanel.OffsetX = x;
        }

        if (int.TryParse(OffsetYBox.Text, out int y))
        {
            _selPanel.OffsetY = y;
        }

        ScheduleLiveApply();
    }

    private void OnScaleChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ScaleValueText is not null)
        {
            ScaleValueText.Text = $"{e.NewValue:P0}";
        }

        if (_suppressUi || _selPanel is null)
        {
            return;
        }

        _selPanel.Scale = Math.Round(e.NewValue, 2);
        ScheduleLiveApply();
    }

    private void OnOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OpacityValueText is not null)
        {
            OpacityValueText.Text = $"{e.NewValue:P0}";
        }

        if (_suppressUi || _selPanel is null)
        {
            return;
        }

        _selPanel.BackgroundOpacity = Math.Round(e.NewValue, 2);
        ScheduleLiveApply();
    }

    private void OnFieldToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressUi || _selPanel is null)
        {
            return;
        }

        var selected = FieldsPanel.Items
            .OfType<CheckBox>()
            .Where(c => c.IsChecked == true)
            .Select(c => (string)c.Tag)
            .ToHashSet();

        // Keep catalogue order for a consistent layout.
        _selPanel.Fields = [.. TelemetryFieldCatalogue.All
            .Where(d => selected.Contains(d.Key))
            .Select(d => d.Key)];

        UpdateProgressSection();
        ScheduleLiveApply();
    }

    // ----- Progress bar settings -----

    /// <summary>Shows the progress-bar options only when the panel includes the bar.</summary>
    private void UpdateProgressSection()
    {
        if (_selPanel is null)
        {
            return;
        }

        bool hasBar = _selPanel.Kind == PanelKind.Fields
            && _selPanel.Fields.Contains("flightProgressBar");
        ProgressSection.Visibility = hasBar ? Visibility.Visible : Visibility.Collapsed;

        if (!hasBar)
        {
            return;
        }

        _suppressUi = true;
        ProgressWidthBox.Text = _selPanel.ProgressBarWidthPx.ToString();
        ProgressHeightSlider.Value = _selPanel.ProgressBarHeightPx;
        ProgressHeightText.Text = $"{_selPanel.ProgressBarHeightPx} px";
        ProgressPlaneCheck.IsChecked = _selPanel.ProgressShowPlane;
        ProgressPercentCheck.IsChecked = _selPanel.ProgressShowPercent;
        ProgressEndpointsCheck.IsChecked = _selPanel.ProgressShowEndpoints;
        _suppressUi = false;
    }

    private void OnProgressWidthChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUi || _selPanel is null)
        {
            return;
        }

        if (int.TryParse(ProgressWidthBox.Text, out int w) && w >= 40)
        {
            _selPanel.ProgressBarWidthPx = w;
            ScheduleLiveApply();
        }
    }

    private void OnProgressHeightChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ProgressHeightText is not null)
        {
            ProgressHeightText.Text = $"{(int)e.NewValue} px";
        }

        if (_suppressUi || _selPanel is null)
        {
            return;
        }

        _selPanel.ProgressBarHeightPx = (int)e.NewValue;
        ScheduleLiveApply();
    }

    private void OnProgressToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressUi || _selPanel is null)
        {
            return;
        }

        _selPanel.ProgressShowPlane = ProgressPlaneCheck.IsChecked == true;
        _selPanel.ProgressShowPercent = ProgressPercentCheck.IsChecked == true;
        _selPanel.ProgressShowEndpoints = ProgressEndpointsCheck.IsChecked == true;
        ScheduleLiveApply();
    }

    // ----- Save -----

    private void OnSaveApply(object sender, RoutedEventArgs e)
    {
        _configStore.Save();
        BroadcastConfigs();
        SaveHintText.Text = $"Saved ✓ — applied live to {_overlayServer.ConnectedClientCount} connected overlay(s).";
    }

    private void BroadcastConfigs()
    {
        if (_overlayServer.IsRunning)
        {
            _overlayServer.NotifyConfigsChanged();
        }

        UpdateOverlayStatus();
    }
}


