using System.Windows;
using FlightStudio.Core.Licensing;

namespace FlightStudio.Desktop;

/// <summary>Beta activation: email + access code unlocks the app on this PC.</summary>
public partial class ActivationWindow : Window
{
    public ActivationWindow()
    {
        InitializeComponent();
        EmailBox.Focus();
    }

    private void OnActivate(object sender, RoutedEventArgs e)
    {
        var error = BetaAccess.Activate(EmailBox.Text, CodeBox.Text);

        if (error is not null)
        {
            ErrorText.Text = error;
            return;
        }

        DialogResult = true;
        Close();
    }

    private void OnExit(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
