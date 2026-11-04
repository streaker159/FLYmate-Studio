using FlightStudio.Core.Overlays;
using Xunit;

namespace FlightStudio.Tests.Unit;

public class OverlayConfigStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(
        Path.GetTempPath(), $"flightstudio-test-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        if (File.Exists(_path))
        {
            File.Delete(_path);
        }
    }

    [Fact]
    public void SeedsDefaultOverlayOnFirstRun()
    {
        var store = new OverlayConfigStore(_path);

        var overlay = Assert.Single(store.Overlays);
        Assert.Equal("Main overlay", overlay.Name);
        Assert.Equal(1920, overlay.Width);
        Assert.Equal(3, overlay.Panels.Count);
        Assert.True(File.Exists(_path));
    }

    [Fact]
    public void RoundTripsConfiguration()
    {
        var store = new OverlayConfigStore(_path);
        var overlay = new OverlayConfig
        {
            Name = "Second overlay",
            Width = 2560,
            Height = 1440,
            Panels =
            [
                new PanelConfig
                {
                    Name = "Speed panel",
                    Anchor = PanelAnchor.TopLeft,
                    Scale = 1.5,
                    BackgroundOpacity = 0.4,
                    ShowLabels = false,
                    Fields = ["groundSpeedKnots"],
                },
            ],
        };
        store.Add(overlay);

        // Load a fresh store from the same file.
        var reloaded = new OverlayConfigStore(_path);
        Assert.Equal(2, reloaded.Overlays.Count);

        var loaded = reloaded.Find(overlay.Id);
        Assert.NotNull(loaded);
        Assert.Equal("Second overlay", loaded.Name);
        Assert.Equal(2560, loaded.Width);

        var panel = Assert.Single(loaded.Panels);
        Assert.Equal(PanelAnchor.TopLeft, panel.Anchor);
        Assert.Equal(1.5, panel.Scale);
        Assert.False(panel.ShowLabels);
        Assert.Equal(["groundSpeedKnots"], panel.Fields);
    }

    [Fact]
    public void RemoveDeletesOverlay()
    {
        var store = new OverlayConfigStore(_path);
        var overlay = new OverlayConfig { Name = "Temp" };
        store.Add(overlay);

        Assert.True(store.Remove(overlay.Id));
        Assert.Null(store.Find(overlay.Id));
        Assert.False(store.Remove("missing"));
    }

    [Fact]
    public void CloneCreatesIndependentCopyWithNewIds()
    {
        var original = OverlayConfigStore.CreateDefault();
        var copy = original.Clone();

        Assert.NotEqual(original.Id, copy.Id);
        Assert.Equal(original.Panels.Count, copy.Panels.Count);
        Assert.NotEqual(original.Panels[0].Id, copy.Panels[0].Id);

        copy.Panels[0].Fields.Add("gearDown");
        Assert.DoesNotContain("gearDown", original.Panels[0].Fields);
    }

    [Fact]
    public void CatalogueKeysAreUnique()
    {
        var keys = TelemetryFieldCatalogue.All.Select(d => d.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }
}
