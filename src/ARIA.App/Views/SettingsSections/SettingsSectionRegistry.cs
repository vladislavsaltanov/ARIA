namespace Aria.App.Views.SettingsSections;

using Avalonia.Controls;

public sealed record SettingsSectionDescriptor(string Key, string Title, string Group, string IconKey, Func<Control> Create);

public static class SettingsSectionRegistry
{
    public static IReadOnlyList<SettingsSectionDescriptor> All { get; } =
    [
        new("playback", "Воспроизведение", "air", "icon_play", () => new PlaybackSection()),
        new("clock", "Часы", "air", "icon_clock_line", () => new ClockSection()),
        new("rowformat", "Формат строк", "air", "icon_rows_line", () => new RowFormatSection()),
        new("hotkeys", "Жесты", "air", "icon_keyboard_line", () => new HotkeysSection()),
        new("midi", "MIDI", "air", "icon_midi_line", () => new MidiSection()),
        new("interface", "Интерфейс", "air", "icon_layout_line", () => new InterfaceSection()),
        new("audio", "Звук", "tech", "icon_sliders_line", () => new AudioSection()),
        new("extra", "Экстра", "tech", "icon_wave_line", () => new ExtraSection()),
        new("monitors", "Мониторы", "tech", "icon_headphones_line", () => new MonitorsSection()),
        new("remote", "Пульт", "tech", "icon_remote_line", () => new RemotePanel()),
        new("engine", "Движок", "tech", "icon_cpu_line", () => new EngineSection()),
        new("log", "Журнал", "tech", "icon_file_line", () => new LogSection()),
    ];
}
