using System.Windows;
using Velopack;

namespace FlightStudio.Desktop;

/// <summary>
/// Custom entry point so Velopack can run its install/update hooks before WPF starts
/// (required for the installer and one-click updates).
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
