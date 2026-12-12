namespace Aria.App.Tests;

using Aria.App.ViewModels;
using Aria.Audio;
using Aria.Core.Commands;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Platform.Storage;

[Collection("headless")]
public sealed class OsDropReproTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"aria-osdrop-repro-{Guid.NewGuid():N}");
    private readonly HeadlessUnitTestSession _session;

    public OsDropReproTests(HeadlessSessionFixture fixture)
    {
        _session = fixture.Session;
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task DropEvent_WithFilePayload_ImportsEntry()
    {
        var wav = TestWav.Write(_directory, "os-drop.wav");
        await using var host = new AppHost(_directory, null, () => new NullSink(8000, 1), () => new MiniaudioSourceFactory(8000, 1));
        await host.StartAsync();
        host.Submit(new CreateProject("OsDropTarget"));
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && host.Bus.Snapshot().Show.Projects.Length == 0)
        {
            await Task.Delay(25);
        }
        var primer = TestWav.Write(_directory, "primer.wav");
        await host.ImportTracksAsync([primer]);
        Window? window = null;
        ProjectsViewModel? vm = null;
        await _session.Dispatch(() =>
        {
            var sync = SynchronizationContext.Current;
            var projects = new ProjectsViewModel(host.Bus, () => host.Library!.Load().Tracks, sync: sync)
            {
                AudioImport = host.ImportTracksAsync,
            };
            var queue = new QueueViewModel(host.Bus, sync);
            window = new Views.MainWindow(null, projectsViewModel: projects, queueViewModel: queue);
            window.Show();
            window.UpdateLayout();
            vm = projects;
            return 0;
        }, CancellationToken.None);
        deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && vm!.SelectedProject is null)
        {
            await Task.Delay(25);
        }
        Assert.NotNull(vm!.SelectedProject);

        var count = await _session.Dispatch(async () =>
        {
            window!.UpdateLayout();
            var entryList = window.FindControl<Views.ProjectCenter>("ProjectCenter")!.EntryListBox;
            var topLevel = TopLevel.GetTopLevel(entryList);
            Assert.NotNull(topLevel?.StorageProvider);
            var file = topLevel!.StorageProvider.TryGetFileFromPathAsync(new Uri(wav)).GetAwaiter().GetResult();
            Assert.NotNull(file);
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateFile(file));
            entryList.RaiseEvent(new DragEventArgs(DragDrop.DropEvent, transfer, entryList, new Point(10, 10), KeyModifiers.None));
            var dropDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
            var entries = 0;
            while (DateTime.UtcNow < dropDeadline && entries == 0)
            {
                entries = host.Bus.Snapshot().Show.Projects[0].Entries.Length;
                if (entries == 0)
                {
                    await Task.Delay(50);
                }
            }
            return entries;
        }, CancellationToken.None);
        var probe = "not-run";
        if (count == 0)
        {
            probe = await ProbeDirectImportAsync(host, wav);
        }
        var status = string.Empty;
        var trackCount = 0;
        await _session.Dispatch(() =>
        {
            status = vm!.ProjectIoStatus;
            trackCount = host.Library!.Load().Tracks.Length;
            return 0;
        }, CancellationToken.None);
        Assert.True(count == 1, $"entries={count} tracks={trackCount} status='{status}' probe='{probe}' pool='threads={ThreadPool.ThreadCount} pending={ThreadPool.PendingWorkItemCount} done={ThreadPool.CompletedWorkItemCount} cpus={Environment.ProcessorCount}'");
        await _session.Dispatch(() =>
        {
            window!.Close();
            return 0;
        }, CancellationToken.None);
    }

    private static async Task<string> ProbeDirectImportAsync(AppHost host, string wav)
    {
        var exists = File.Exists(wav) ? new FileInfo(wav).Length : -1;
        try
        {
            var report = await host.ImportTracksAsync([wav]).WaitAsync(TimeSpan.FromSeconds(10));
            return $"exists={exists} added={report.Added} skipped={report.Skipped} failed={report.Failed.Length}";
        }
        catch (TimeoutException)
        {
            return $"exists={exists} direct-import-timed-out";
        }
    }
}
