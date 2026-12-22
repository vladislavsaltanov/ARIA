using Aria.App.Services;

namespace Aria.App.Tests;

public sealed class UiScaleSettingsTests
{
    [Theory]
    [InlineData(90, 90)]
    [InlineData(100, 100)]
    [InlineData(110, 110)]
    [InlineData(125, 125)]
    [InlineData(80, 100)]
    [InlineData(130, 100)]
    public void NormalizeUiScale_AllowsOnlySupportedPresets(int input, int expected)
    {
        Assert.Equal(expected, AppSettings.NormalizeUiScale(input));
    }

    [Fact]
    public void Store_RoundTripsUiScalePercent_AndDefaultsInvalidToHundred()
    {
        var path = Path.Combine(Path.GetTempPath(), $"aria-settings-{Guid.NewGuid():N}.json");
        try
        {
            var store = new AppSettingsStore(path);
            Assert.Equal(100, store.Load().UiScalePercent);
            store.Save(AppSettings.Default with { UiScalePercent = 125 });
            Assert.Equal(125, store.Load().UiScalePercent);
            File.WriteAllText(path, File.ReadAllText(path).Replace("125", "999"));
            Assert.Equal(100, store.Load().UiScalePercent);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
