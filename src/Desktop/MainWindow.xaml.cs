using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FlightStudio.Core.FlightPhases;
using FlightStudio.Core.Simulator;
using FlightStudio.Core.Telemetry;
using FlightStudio.LocalServer;
using FlightStudio.SimConnectAdapter;

namespace FlightStudio.Desktop;

public partial class MainWindow : Window
{
    private readonly OverlayServer _overlayServer = new();
    private readonly FlightPhaseEngine _phaseEngine = new();
    private ISimulatorClient? _client;
    private bool _viewerControlsEnabled = true;

    public MainWindow()
    {
        InitializeComponent();
        _overlayServer.StateChanged += (_, _) => Dispatcher.BeginInvoke(UpdateOverlayStatus);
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
            MessageBox.Show(this, $"Overlay server error: {ex.Message}", "Flight Studio",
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

    private void OnDisableViewerControls(object sender, RoutedEventArgs e)
    {
        // Global kill switch (spec §2/§9). Command engine arrives in Phase 3;
        // the switch state is maintained now so the engine can honour it.
        _viewerControlsEnabled = !_viewerControlsEnabled;
        DisableViewerControlsButton.Content = _viewerControlsEnabled
            ? "Disable All Viewer Controls"
            : "Viewer Controls DISABLED — click to re-enable";
        DisableViewerControlsButton.Background = _viewerControlsEnabled
            ? (Brush)FindResource("Brush.Bad")
            : (Brush)FindResource("Brush.Warn");
    }

    // ----- UI updates -----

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
            ? $"{_overlayServer.FullOverlayUrl}   •   {_overlayServer.ConnectedClientCount} client(s)"
            : string.Empty;
        OverlayToggleButton.Content = running ? "Stop Overlay Server" : "Start Overlay Server";
        CopyUrlButton.IsEnabled = running;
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
}
