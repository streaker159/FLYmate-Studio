using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FlightStudio.Chat;
using FlightStudio.Core.Chat;
using FlightStudio.Core.Diagnostics;

namespace FlightStudio.Desktop;

/// <summary>Chat &amp; Commands: Twitch connection, viewer command engine, toggles.</summary>
public partial class MainWindow
{
    private ChatStore _chatStore = null!;
    private CommandEngine _commandEngine = null!;
    private TwitchChatClient? _twitch;
    private YouTubeChatClient? _youtube;
    private ChatCommand? _selCommand;

    private static readonly string[] ActionLabels = ["Do nothing", "Play sound pad", "Camera view"];
    private static readonly string[] CameraLabels =
        ["1 — Cockpit", "2 — External", "3 — Drone", "4 — Fixed", "5 — Environment"];

    private void InitChat()
    {
        _chatStore = new ChatStore();
        _commandEngine = new CommandEngine(_chatStore);

        _suppressUi = true;
        foreach (var label in ActionLabels)
        {
            CmdActionCombo.Items.Add(label);
        }

        var settings = _chatStore.Settings;
        TwitchChannelBox.Text = settings.TwitchChannel;
        YouTubeApiKeyBox.Text = settings.YouTubeApiKey;
        YouTubeVideoBox.Text = settings.YouTubeVideoUrl;
        AllCommandsCheck.IsChecked = settings.CommandsEnabled;
        SoundCommandsCheck.IsChecked = settings.SoundCommandsEnabled;
        CameraCommandsCheck.IsChecked = settings.CameraCommandsEnabled;
        _suppressUi = false;

        RefreshCommandList();
        UpdateKillSwitchUi();

        if (settings.AutoConnectTwitch && settings.TwitchChannel.Length > 0)
        {
            Loaded += async (_, _) => await ConnectTwitchAsync();
        }

        Closed += async (_, _) =>
        {
            if (_twitch is not null)
            {
                await _twitch.StopAsync();
            }

            if (_youtube is not null)
            {
                await _youtube.StopAsync();
            }
        };
    }

    // ----- YouTube connection -----

    private async void OnYouTubeConnect(object sender, RoutedEventArgs e)
    {
        if (_youtube is not null)
        {
            await _youtube.StopAsync();
            _youtube = null;
            YouTubeConnectButton.Content = "Connect";
            YouTubeStatusText.Text = "Not connected";
            return;
        }

        var apiKey = YouTubeApiKeyBox.Text.Trim();
        var videoUrl = YouTubeVideoBox.Text.Trim();

        if (apiKey.Length == 0)
        {
            YouTubeStatusText.Text = "Enter your API key first (see note below)";
            return;
        }

        if (videoUrl.Length == 0)
        {
            YouTubeStatusText.Text = "Paste your live stream's URL first";
            return;
        }

        var settings = _chatStore.Settings;
        settings.YouTubeApiKey = apiKey;
        settings.YouTubeVideoUrl = videoUrl;
        _chatStore.Save();

        _youtube = new YouTubeChatClient();
        _youtube.StatusChanged += (_, status) =>
            Dispatcher.BeginInvoke(() => YouTubeStatusText.Text = status);
        _youtube.MessageReceived += OnChatMessage;

        YouTubeConnectButton.Content = "Disconnect";
        await _youtube.StartAsync(apiKey, videoUrl);
    }

    // ----- Twitch connection -----

    private async void OnTwitchConnect(object sender, RoutedEventArgs e)
    {
        if (_twitch is not null)
        {
            await _twitch.StopAsync();
            _twitch = null;
            TwitchConnectButton.Content = "Connect";
            TwitchStatusText.Text = "Not connected";
            return;
        }

        await ConnectTwitchAsync();
    }

    private async Task ConnectTwitchAsync()
    {
        var channel = TwitchChannelBox.Text.Trim().TrimStart('#');
        if (channel.Length == 0)
        {
            TwitchStatusText.Text = "Enter your channel name first";
            return;
        }

        var settings = _chatStore.Settings;
        settings.TwitchChannel = channel;
        settings.AutoConnectTwitch = true;
        _chatStore.Save();

        _twitch = new TwitchChatClient();
        _twitch.StatusChanged += (_, status) =>
            Dispatcher.BeginInvoke(() => TwitchStatusText.Text = status);
        _twitch.MessageReceived += OnChatMessage;

        TwitchConnectButton.Content = "Disconnect";
        await _twitch.StartAsync(channel);
    }

    /// <summary>Runs on the chat thread: match and execute viewer commands.</summary>
    private void OnChatMessage(object? sender, ChatMessage message)
    {
        var match = _commandEngine.Process(message, DateTimeOffset.UtcNow);
        if (match is null)
        {
            return;
        }

        var command = match.Command;
        Log.Info("Commands", $"{message.User} triggered {command.Trigger}");

        switch (command.ActionType)
        {
            case CommandActionType.PlaySoundPad when command.SoundPadId is not null:
                _soundEngine.PlayPad(command.SoundPadId);
                break;

            case CommandActionType.CameraView:
                _client?.TrySetCameraView(command.CameraView);
                break;
        }
    }

    // ----- Kill switch (header button) + master toggles -----

    private void UpdateKillSwitchUi()
    {
        bool enabled = _chatStore.Settings.CommandsEnabled;
        DisableViewerControlsButton.Content = enabled
            ? "Viewer Commands: ENABLED"
            : "Viewer Commands: DISABLED";
        DisableViewerControlsButton.Background = enabled
            ? (Brush)FindResource("Brush.Good")
            : (Brush)FindResource("Brush.Bad");

        if (AllCommandsCheck.IsChecked != enabled)
        {
            _suppressUi = true;
            AllCommandsCheck.IsChecked = enabled;
            _suppressUi = false;
        }
    }

    private void OnDisableViewerControls(object sender, RoutedEventArgs e)
    {
        var settings = _chatStore.Settings;
        settings.CommandsEnabled = !settings.CommandsEnabled;
        _chatStore.Save();
        UpdateKillSwitchUi();
    }

    private void OnMasterTogglesChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressUi)
        {
            return;
        }

        var settings = _chatStore.Settings;
        settings.CommandsEnabled = AllCommandsCheck.IsChecked == true;
        settings.SoundCommandsEnabled = SoundCommandsCheck.IsChecked == true;
        settings.CameraCommandsEnabled = CameraCommandsCheck.IsChecked == true;
        _chatStore.Save();
        UpdateKillSwitchUi();
    }

    // ----- Command list / editor -----

    private void RefreshCommandList(string? selectId = null)
    {
        _suppressUi = true;
        CommandList.Items.Clear();

        foreach (var command in _chatStore.Settings.Commands)
        {
            CommandList.Items.Add(new ListBoxItem
            {
                Content = command.Trigger + (command.Enabled ? string.Empty : "   (off)"),
                Tag = command,
            });
        }

        _suppressUi = false;

        if (selectId is not null)
        {
            foreach (var obj in CommandList.Items)
            {
                if (obj is ListBoxItem item && ((ChatCommand)item.Tag).Id == selectId)
                {
                    CommandList.SelectedItem = item;
                    break;
                }
            }
        }
    }

    private void OnCommandSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi || CommandList.SelectedItem is not ListBoxItem item)
        {
            return;
        }

        _selCommand = (ChatCommand)item.Tag;
        LoadCommandEditor();
    }

    private void LoadCommandEditor()
    {
        if (_selCommand is null)
        {
            CommandEditor.IsEnabled = false;
            return;
        }

        CommandEditor.IsEnabled = true;
        _suppressUi = true;

        CmdTriggerBox.Text = _selCommand.Trigger;
        CmdEnabledCheck.IsChecked = _selCommand.Enabled;
        CmdActionCombo.SelectedIndex = (int)_selCommand.ActionType;
        CmdCooldownBox.Text = _selCommand.CooldownSeconds.ToString();

        LoadCommandTargetCombo();

        _suppressUi = false;
    }

    /// <summary>Fills the target dropdown according to the action type (pads or camera views).</summary>
    private void LoadCommandTargetCombo()
    {
        if (_selCommand is null)
        {
            return;
        }

        CmdTargetCombo.Items.Clear();

        switch (_selCommand.ActionType)
        {
            case CommandActionType.PlaySoundPad:
                CmdTargetLabel.Text = "Sound pad";
                CmdTargetLabel.Visibility = CmdTargetCombo.Visibility = Visibility.Visible;

                int selectedIndex = 0, i = 0;
                foreach (var pad in _soundStore.Pads)
                {
                    CmdTargetCombo.Items.Add(new ComboBoxItem { Content = pad.Name, Tag = pad.Id });
                    if (pad.Id == _selCommand.SoundPadId)
                    {
                        selectedIndex = i;
                    }

                    i++;
                }

                if (CmdTargetCombo.Items.Count > 0)
                {
                    CmdTargetCombo.SelectedIndex = selectedIndex;
                }

                break;

            case CommandActionType.CameraView:
                CmdTargetLabel.Text = "Camera view";
                CmdTargetLabel.Visibility = CmdTargetCombo.Visibility = Visibility.Visible;

                foreach (var label in CameraLabels)
                {
                    CmdTargetCombo.Items.Add(new ComboBoxItem { Content = label });
                }

                CmdTargetCombo.SelectedIndex = Math.Clamp(_selCommand.CameraView - 1, 0, 4);
                break;

            default:
                CmdTargetLabel.Visibility = CmdTargetCombo.Visibility = Visibility.Collapsed;
                break;
        }
    }

    private void OnAddCommand(object sender, RoutedEventArgs e)
    {
        var command = new ChatCommand { Trigger = $"!command{_chatStore.Settings.Commands.Count + 1}" };
        _chatStore.Settings.Commands.Add(command);
        _chatStore.Save();
        _selCommand = command;
        RefreshCommandList(command.Id);
        LoadCommandEditor();
    }

    private void OnDeleteCommand(object sender, RoutedEventArgs e)
    {
        if (_selCommand is null)
        {
            return;
        }

        _chatStore.Settings.Commands.Remove(_selCommand);
        _chatStore.Save();
        _selCommand = null;
        CommandEditor.IsEnabled = false;
        RefreshCommandList();
    }

    private void OnCmdTriggerChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUi || _selCommand is null)
        {
            return;
        }

        _selCommand.Trigger = CmdTriggerBox.Text.Trim();
        _chatStore.Save();

        if (CommandList.SelectedItem is ListBoxItem item)
        {
            item.Content = _selCommand.Trigger + (_selCommand.Enabled ? string.Empty : "   (off)");
        }
    }

    private void OnCmdActionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUi || _selCommand is null || CmdActionCombo.SelectedIndex < 0)
        {
            return;
        }

        _selCommand.ActionType = (CommandActionType)CmdActionCombo.SelectedIndex;
        _suppressUi = true;
        LoadCommandTargetCombo();
        _suppressUi = false;
        _chatStore.Save();
    }

    private void OnCmdSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressUi || _selCommand is null)
        {
            return;
        }

        _selCommand.Enabled = CmdEnabledCheck.IsChecked == true;

        if (_selCommand.ActionType == CommandActionType.PlaySoundPad
            && CmdTargetCombo.SelectedItem is ComboBoxItem { Tag: string padId })
        {
            _selCommand.SoundPadId = padId;
        }
        else if (_selCommand.ActionType == CommandActionType.CameraView
            && CmdTargetCombo.SelectedIndex >= 0)
        {
            _selCommand.CameraView = CmdTargetCombo.SelectedIndex + 1;
        }

        _chatStore.Save();

        if (CommandList.SelectedItem is ListBoxItem item)
        {
            item.Content = _selCommand.Trigger + (_selCommand.Enabled ? string.Empty : "   (off)");
        }
    }

    private void OnCmdCooldownChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUi || _selCommand is null)
        {
            return;
        }

        if (int.TryParse(CmdCooldownBox.Text, out int seconds) && seconds >= 0)
        {
            _selCommand.CooldownSeconds = seconds;
            _chatStore.Save();
        }
    }
}
