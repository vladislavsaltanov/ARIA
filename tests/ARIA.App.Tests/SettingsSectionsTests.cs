namespace Aria.App.Tests;

using Aria.App.Views.SettingsSections;

public sealed class SettingsSectionsTests
{
    [Fact]
    public void Registry_HasTwelveSections_InOrder()
    {
        var titles = SettingsSectionRegistry.All.Select(s => s.Title).ToArray();

        Assert.Equal(["Воспроизведение", "Часы", "Формат строк", "Жесты", "MIDI", "Интерфейс", "Звук", "Экстра", "Мониторы", "Пульт", "Движок", "Журнал"], titles);
    }

    [Fact]
    public void Registry_KeysAreUnique_AndFactoriesCreateControls()
    {
        var keys = SettingsSectionRegistry.All.Select(s => s.Key).ToArray();

        Assert.Equal(keys.Length, keys.Distinct().Count());
        foreach (var section in SettingsSectionRegistry.All)
        {
            Assert.NotNull(section.Create);
        }
    }
}
