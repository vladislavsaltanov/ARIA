namespace Aria.App.Tests;

using Aria.App.ViewModels;
using Aria.App.Views;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;

[Collection("headless")]
public sealed class RailImportExportHeadlessTests
{
    private static readonly Track TestTrack = new(
        TrackId.New(), "/audio/confirm.flac", "confirm", TimeSpan.FromMinutes(3), new TrackDefaults());

    private readonly HeadlessUnitTestSession _session;

    public RailImportExportHeadlessTests(HeadlessSessionFixture fixture)
    {
        _session = fixture.Session;
    }

    [Fact]
    public async Task RailProjects_Header_HasImportExportFlyoutButtons()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            var project = new Project(ProjectId.New(), "Main", []);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));
            using var vm = new ProjectsViewModel(bus, () => [TestTrack]);
            var rail = new RailProjects { DataContext = vm };
            var window = new Window { Content = rail, Width = 300, Height = 600 };
            window.Show();
            window.UpdateLayout();

            var importButton = rail.FindControl<Button>("RailImportButton");
            var exportButton = rail.FindControl<Button>("RailExportButton");
            Assert.NotNull(importButton);
            Assert.NotNull(exportButton);
            Assert.Equal("Импорт проекта", ToolTip.GetTip(importButton));
            Assert.Equal("Экспорт проекта", ToolTip.GetTip(exportButton));

            var importFlyout = Assert.IsType<MenuFlyout>(importButton!.Flyout);
            var importItems = importFlyout.Items.OfType<MenuItem>().ToArray();
            Assert.Equal(["Проект одним файлом (ZIP)…", "Файл проекта…", "Папка проекта…"],
                importItems.Select(item => item.Header?.ToString()));
            importFlyout.ShowAt(importButton);
            window.UpdateLayout();
            Assert.Same(vm.ImportZipCommand, importItems[0].Command);
            Assert.Same(vm.ImportProjectCommand, importItems[1].Command);
            Assert.Same(vm.ImportProjectFolderCommand, importItems[2].Command);
            importFlyout.Hide();

            var exportFlyout = Assert.IsType<MenuFlyout>(exportButton!.Flyout);
            var exportItems = exportFlyout.Items.OfType<MenuItem>().ToArray();
            Assert.Equal(["Проект одним файлом (ZIP)…", "Файл проекта…", "Проект в папку…"],
                exportItems.Select(item => item.Header?.ToString()));
            exportFlyout.ShowAt(exportButton);
            window.UpdateLayout();
            Assert.Same(vm.ExportZipCommand, exportItems[0].Command);
            Assert.Same(vm.ExportProjectCommand, exportItems[1].Command);
            Assert.Same(vm.ExportProjectToFolderCommand, exportItems[2].Command);
            exportFlyout.Hide();

            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RailProjects_ProjectNames_AcceptsDrop()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            using var vm = new ProjectsViewModel(bus, () => [TestTrack]);
            var rail = new RailProjects { DataContext = vm };
            var window = new Window { Content = rail, Width = 300, Height = 600 };
            window.Show();

            var list = rail.FindControl<ListBox>("ProjectNames");
            Assert.NotNull(list);
            Assert.True(DragDrop.GetAllowDrop(list!));

            window.Close();
            return 0;
        }, CancellationToken.None);
    }
}
