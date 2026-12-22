namespace Aria.App.ViewModels;

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Aria.App.Services;
using Aria.App.Views;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Playback;
using Aria.Core.Runtime;
using Aria.Core.State;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public enum ProjectSaveKind
{
    File,
    Zip,
    Folder,
}

public sealed partial class ProjectsViewModel : ObservableObject, IDisposable
{
    private readonly ICommandBus _bus;
    private readonly ClientId _client = new("desktop-playlists");
    private readonly Func<ImmutableArray<Track>>? _trackSource;
    private readonly WaveformThumbs? _thumbs;
    private readonly Func<TopLevel?>? _topLevel;
    private readonly Func<Task<IReadOnlyList<string>>>? _folderPicker;
    private Func<IReadOnlyList<string>, IProgress<string>?, Task<ImportReport>>? _audioImport;
    private readonly Func<TrackId, TrackAudioSettings?>? _trackAudio;
    private readonly Func<TrackId, TimeSpan?>? _playingPosition;
    private readonly string? _projectFilesPath;
    private readonly Func<Task<ProjectSaveKind?>>? _saveKindPicker;
    private readonly Func<Task<IReadOnlyList<string>>>? _exportFolderPicker;
    private readonly Dictionary<ProjectId, (ProjectSaveKind Kind, string Path)> _projectFiles = [];
    private readonly SynchronizationContext? _sync;
    private readonly HashSet<TrackId> _faulted = [];
    private readonly Dictionary<TrackId, SourceOpenFault> _faultCauses = [];
    private string? _awaitedProjectName;
    private bool _syncingSelection;
    private bool _rebuilding;
    private readonly Dictionary<ProjectId, string> _projectDirs = [];
    private readonly List<(string Name, string Dir, ProjectSaveKind? Kind, string? LinkPath)> _pendingDirs = [];
    private List<StagedProjectScript>? _pendingProjectScripts;
    private readonly HashSet<(ProjectId, string)> _submittedProjectScripts = [];
    private readonly IDisposable _subscription;
    private readonly HashSet<EntryId> _expandedNotes = [];
    private EntryId? _editingNote;
    private EntryId? _renamingEntry;
    private (ProjectId Project, int Index)? _pendingSelect;
    private ShowState? _lastShow;
    private TrackId? _linkedTrackId;
    private EntryId? _currentEntryId;
    private AppSettings _rowSettings = AppSettings.Default;
    private NumberingMode _globalNumbering = NumberingMode.TracksOnly;
    private const int MaxListedImportErrors = 30;
    private long _seq;
    private string? _lastKey;
    private string? _lastContentKey;
    private readonly TimeSpan _transientStatusTtl;
    private CancellationTokenSource? _statusClear;
    private readonly Dictionary<ProjectId, CancellationTokenSource> _autosaveCts = [];
    private readonly Dictionary<ProjectId, Task> _autosaveTasks = [];
    private readonly object _projectFilesGate = new();
    private bool _disposed;

    private sealed record ProjectFileLinkDto(string Kind, string Path);

    [ObservableProperty]
    private ProjectVm? selectedProject;

    [ObservableProperty]
    private EntryVm? selectedEntry;

    [ObservableProperty]
    private string noteDraft = string.Empty;

    [ObservableProperty]
    private string renameDraft = string.Empty;

    [ObservableProperty]
    private string centerSearchText = string.Empty;

    [ObservableProperty]
    private string entryCountText = string.Empty;

    [ObservableProperty]
    private bool isSelectedProjectEmpty;

    [ObservableProperty]
    private string projectIoStatus = string.Empty;

    [ObservableProperty]
    private string lastImportError = string.Empty;

    public event Action<string>? ImportFailed;

    public event Action<string>? AudioImportIncomplete;

    public event Action<ProjectImportReport>? ProjectImportMissing;

    public event Action<string, string>? ExportSucceeded;

    public event Action<EntryVm>? RevealRequested;

    private ProjectId? _revealProject;

    private List<TrackId>? _revealTracks;

    public Func<IReadOnlyList<string>, IProgress<string>?, Task<ImportReport>>? AudioImport
    {
        get => _audioImport;
        set => _audioImport = value;
    }

    public Func<TrackId, string, Task<bool>>? TrackRelink { get; set; }

    public Func<ProjectVm, Task<bool>>? ConfirmDeleteProject { get; set; }

    public bool IsTrackMissing(EntryVm entry)
    {
        if (_faultCauses.TryGetValue(entry.TrackId, out var cause) && cause is not SourceOpenFault.Unknown)
        {
            return cause == SourceOpenFault.Missing;
        }
        var path = TrackPath(entry.TrackId);
        return path is null || !File.Exists(path);
    }

    public string DescribeFault(EntryVm entry)
    {
        var path = TrackPath(entry.TrackId);
        if (_faultCauses.TryGetValue(entry.TrackId, out var cause))
        {
            if (cause == SourceOpenFault.Missing)
            {
                return MissingMessage(entry, path);
            }
            if (cause == SourceOpenFault.Undecodable)
            {
                return DecodeMessage(entry, path);
            }
        }
        if (path is null || !File.Exists(path))
        {
            return MissingMessage(entry, path);
        }
        return DecodeMessage(entry, path);
    }

    private static string MissingMessage(EntryVm entry, string? path) =>
        path is null
            ? $"Файл не найден.\nТрек «{entry.DisplayName}» не загрузился — файл переместили, переименовали или удалили."
            : $"Файл не найден: {path}\nТрек «{entry.DisplayName}» не загрузился — файл переместили, переименовали или удалили.";

    private static string DecodeMessage(EntryVm entry, string? path) =>
        $"Не удалось декодировать «{entry.DisplayName}».\nФайл на месте ({path}), но движок не смог его открыть — возможно, он повреждён или формат не поддерживается.";

    public async Task<bool> RelinkEntryAsync(EntryVm entry, string newPath)
    {
        var relink = TrackRelink;
        if (relink is null)
        {
            return false;
        }
        var ok = await relink(entry.TrackId, newPath);
        if (ok)
        {
            SetTransientStatus($"трек заменён: {entry.DisplayName}");
        }
        return ok;
    }

    private string? TrackPath(TrackId id)
    {
        foreach (var track in _trackSource?.Invoke() ?? [])
        {
            if (track.Id == id)
            {
                return track.FilePath;
            }
        }
        return null;
    }

    public ObservableCollection<ProjectVm> Projects { get; } = [];

    public ObservableCollection<EntryVm> VisibleEntries { get; } = [];

    public ProjectsViewModel(ICommandBus bus, Func<ImmutableArray<Track>>? trackSource = null, WaveformThumbs? thumbs = null, AppSettings? rowSettings = null, SynchronizationContext? sync = null, Func<TopLevel?>? topLevel = null, Func<IReadOnlyList<string>, IProgress<string>?, Task<ImportReport>>? audioImport = null, TimeSpan? transientStatusTtl = null, Func<TrackId, TrackAudioSettings?>? trackAudio = null, Func<Task<IReadOnlyList<string>>>? folderPicker = null, Func<TrackId, TimeSpan?>? playingPosition = null, string? projectFilesPath = null, Func<Task<ProjectSaveKind?>>? saveKindPicker = null, Func<Task<IReadOnlyList<string>>>? exportFolderPicker = null)
    {
        _bus = bus;
        _trackSource = trackSource;
        _thumbs = thumbs;
        _rowSettings = rowSettings ?? AppSettings.Default;
        _transientStatusTtl = transientStatusTtl ?? TimeSpan.FromSeconds(10);
        _sync = sync;
        _topLevel = topLevel;
        _folderPicker = folderPicker;
        _audioImport = audioImport;
        _trackAudio = trackAudio;
        _playingPosition = playingPosition;
        _projectFilesPath = projectFilesPath;
        _saveKindPicker = saveKindPicker;
        _exportFolderPicker = exportFolderPicker;
        LoadProjectFiles();
        _subscription = bus.Subscribe(Apply);
        var snapshot = bus.Snapshot();
        _globalNumbering = snapshot.Mixer.EffectiveGlobal.Numbering;
        foreach (var id in snapshot.Transport.Faulted)
        {
            _faulted.Add(id);
        }
        MirrorFaultCauses(snapshot.Transport);
        _currentEntryId = snapshot.Transport.Status is TransportStatus.Playing or TransportStatus.Paused
            ? snapshot.Transport.Current?.EntryId
            : null;
        Rebuild(snapshot.Show, _trackSource?.Invoke() ?? []);
    }

    public void UpdateRowSettings(AppSettings settings)
    {
        _rowSettings = settings;
        if (_lastShow is { } show)
        {
            Rebuild(show, _trackSource?.Invoke() ?? [], full: true);
        }
    }

    [RelayCommand]
    private void CreateProject()
    {
        _awaitedProjectName = $"Новый проект {++_newProjectCounter}";
        Submit(new CreateProject(_awaitedProjectName));
    }

    [RelayCommand]
    private void RenameProject(string? name)
    {
        if (SelectedProject is not { } project || string.IsNullOrWhiteSpace(name))
        {
            return;
        }
        Submit(new RenameProject(project.Id, name));
    }

    [RelayCommand]
    private async Task DeleteProjectAsync()
    {
        if (SelectedProject is not { } project)
        {
            return;
        }
        await RequestDeleteProjectAsync(project);
    }

    [RelayCommand]
    private void ActivateProject()
    {
        if (SelectedProject is not { } project)
        {
            return;
        }
        Submit(new SetActiveProject(project.Id));
    }

    [RelayCommand]
    private void RemoveEntry()
    {
        if (SelectedEntry is not { } entry)
        {
            return;
        }
        RemoveEntryAt(entry);
    }

    [RelayCommand]
    private async Task ExportProjectAsync()
    {
        if (SelectedProject is null)
        {
            SetTransientStatus("нет проекта для экспорта");
            return;
        }
        await ExportProjectViaPickerAsync(SelectedProject);
    }

    private async Task ExportProjectViaPickerAsync(ProjectVm target)
    {
        var topLevel = _topLevel?.Invoke();
        if (topLevel is null)
        {
            SetTransientStatus("экспорт недоступен");
            return;
        }
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Экспорт проекта",
            SuggestedFileName = target.Name + ProjectFormat.FileExtension,
            FileTypeChoices =
            [
                new FilePickerFileType("ARIA-проект") { Patterns = [$"*{ProjectFormat.FileExtension}"] },
            ],
        });
        if (file is null)
        {
            return;
        }
        await FinishExportAsync(() => file.OpenWriteAsync(), file.Name, Path.GetDirectoryName(file.Path.LocalPath), target.Id, file.Path.LocalPath);
    }

    internal async Task<bool> TryExportAsync(Func<Task> export)
    {
        try
        {
            await export();
            return true;
        }
        catch (Exception e)
        {
            SetTransientStatus($"экспорт не удался: {e.Message}");
            return false;
        }
    }

    public async Task FinishExportAsync(Func<Task<Stream>> openWrite, string fileName, string? fileDir = null, ProjectId? project = null, string? filePath = null)
    {
        await using var stream = await openWrite();
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(ExportSelectedDocument());
        if (fileDir is not null && (project ?? SelectedProject?.Id) is { } pid)
        {
            _projectDirs[pid] = fileDir;
        }
        if (filePath is not null && (project ?? SelectedProject?.Id) is { } linked)
        {
            RecordProjectFile(linked, ProjectSaveKind.File, filePath);
        }
        var count = SelectedProject?.Entries.Count ?? 0;
        ProjectIoStatus = string.Empty;
        ExportSucceeded?.Invoke(fileName, $"Сохранено: {fileName}\nТреков: {count}");
    }

    [RelayCommand]
    private async Task ExportZipAsync()
    {
        if (SelectedProject is null)
        {
            SetTransientStatus("нет проекта для экспорта");
            return;
        }
        await ExportZipViaPickerAsync(SelectedProject);
    }

    private async Task ExportZipViaPickerAsync(ProjectVm target)
    {
        var topLevel = _topLevel?.Invoke();
        if (topLevel is null)
        {
            SetTransientStatus("экспорт недоступен");
            return;
        }
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Экспорт проекта в ZIP",
            SuggestedFileName = target.Name + ".aria.zip",
            FileTypeChoices =
            [
                new FilePickerFileType("ARIA-проект (ZIP)") { Patterns = ["*.aria.zip"] },
            ],
        });
        if (file is null)
        {
            return;
        }
        if (!await TryExportAsync(() => Task.Run(() => ExportZipToFile(file.Path.LocalPath, target))))
        {
            return;
        }
        ExportSucceeded?.Invoke(file.Name, $"Сохранено: {file.Name}\nТреков: {target.Entries.Count}");
    }

    [RelayCommand]
    private async Task ExportProjectToFolderAsync(ProjectVm? project = null)
    {
        if (_exportFolderPicker is null && _topLevel?.Invoke() is null)
        {
            SetTransientStatus("экспорт недоступен");
            return;
        }
        var target = project ?? SelectedProject;
        if (target is null)
        {
            SetTransientStatus("нет проекта для экспорта");
            return;
        }
        var folders = await (_exportFolderPicker ?? PickExportFolderAsync)();
        if (folders.Count == 0)
        {
            return;
        }
        var dir = folders[0];
        if (!await TryExportAsync(() => Task.Run(() => SaveProjectToFolder(dir, target))))
        {
            return;
        }
        ExportSucceeded?.Invoke(target.Name, $"Сохранено: {target.Name}\nТреков: {target.Entries.Count}");
    }

    private async Task<IReadOnlyList<string>> PickExportFolderAsync()
    {
        var topLevel = _topLevel?.Invoke();
        if (topLevel is null)
        {
            return [];
        }
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Проект в папку",
            AllowMultiple = false,
        });
        return [.. folders.Select(folder => folder.Path.LocalPath)];
    }

    [RelayCommand]
    private async Task SaveProjectFileAsync()
    {
        var target = SelectedProject;
        if (target is null)
        {
            SetTransientStatus("нет проекта для сохранения");
            return;
        }
        if (TryGetProjectFile(target.Id, out var link) && ParentExists(link))
        {
            try
            {
                await WriteProjectFileAsync(target, link);
                SetTransientStatus($"Сохранено: {LinkFileName(link, target)}");
            }
            catch (Exception e)
            {
                SetTransientStatus($"не удалось сохранить: {e.Message}");
            }
            return;
        }
        ProjectSaveKind? kind;
        if (_saveKindPicker is not null)
        {
            kind = await _saveKindPicker();
        }
        else if (_topLevel?.Invoke() is Window owner)
        {
            var dialog = new ProjectSaveAsDialog();
            App.AttachDialogHotkeys(dialog, owner);
            kind = await dialog.ShowDialog<ProjectSaveKind?>(owner);
        }
        else
        {
            SetTransientStatus("сохранение недоступно");
            return;
        }
        switch (kind)
        {
            case ProjectSaveKind.File:
                await ExportProjectViaPickerAsync(target);
                break;
            case ProjectSaveKind.Zip:
                await ExportZipViaPickerAsync(target);
                break;
            case ProjectSaveKind.Folder:
                await ExportProjectToFolderAsync(target);
                break;
        }
    }

    private async Task WriteProjectFileAsync(ProjectVm target, (ProjectSaveKind Kind, string Path) link)
    {
        switch (link.Kind)
        {
            case ProjectSaveKind.Folder:
                await Task.Run(() => SaveProjectToFolder(link.Path, target));
                break;
            case ProjectSaveKind.File:
                await File.WriteAllTextAsync(link.Path, ExportDocument(target));
                break;
            case ProjectSaveKind.Zip:
                await Task.Run(() => ExportZipToFile(link.Path, target));
                break;
        }
    }

    private void ScheduleProjectAutosave(ProjectId id)
    {
        if (_disposed)
        {
            return;
        }
        if (_autosaveCts.TryGetValue(id, out var existing))
        {
            existing.Cancel();
        }
        var cts = new CancellationTokenSource();
        _autosaveCts[id] = cts;
        var previous = _autosaveTasks.TryGetValue(id, out var previousTask) ? previousTask : null;
        _autosaveTasks[id] = RunAfterAsync(previous, id, cts);
    }

    private async Task RunAfterAsync(Task? previous, ProjectId id, CancellationTokenSource cts)
    {
        try
        {
            if (previous is not null)
            {
                try
                {
                    await previous;
                }
                catch (Exception)
                {
                }
            }
            try
            {
                await Task.Delay(500, cts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (_disposed)
            {
                return;
            }
            if (!TryGetProjectFile(id, out var link) || !ParentExists(link))
            {
                return;
            }
            var target = Projects.FirstOrDefault(project => project.Id == id);
            if (target is null)
            {
                return;
            }
            try
            {
                await WriteProjectFileAsync(target, link);
            }
            catch (Exception e)
            {
                var text = $"автосохранение не удалось: {e.Message}";
                Post(() => SetTransientStatus(text));
            }
        }
        finally
        {
            if (_autosaveCts.TryGetValue(id, out var current) && ReferenceEquals(current, cts))
            {
                _autosaveCts.Remove(id);
                _autosaveTasks.Remove(id);
            }
            cts.Dispose();
        }
    }

    private static bool ParentExists((ProjectSaveKind Kind, string Path) link)
    {
        if (link.Kind == ProjectSaveKind.Folder)
        {
            return Directory.Exists(link.Path);
        }
        var parent = Path.GetDirectoryName(link.Path);
        return string.IsNullOrEmpty(parent) || Directory.Exists(parent);
    }

    private static string LinkFileName((ProjectSaveKind Kind, string Path) link, ProjectVm target)
    {
        var name = link.Kind == ProjectSaveKind.Folder
            ? Path.GetFileName(link.Path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            : Path.GetFileName(link.Path);
        return string.IsNullOrWhiteSpace(name) ? target.Name : name;
    }

    private bool TryGetProjectFile(ProjectId id, out (ProjectSaveKind Kind, string Path) link)
    {
        lock (_projectFilesGate)
        {
            return _projectFiles.TryGetValue(id, out link);
        }
    }

    private void RecordProjectFile(ProjectId id, ProjectSaveKind kind, string path)
    {
        lock (_projectFilesGate)
        {
            _projectFiles[id] = (kind, path);
        }
        SaveProjectFiles();
    }

    private void LoadProjectFiles()
    {
        if (_projectFilesPath is null || !File.Exists(_projectFilesPath))
        {
            return;
        }
        try
        {
            var loaded = JsonSerializer.Deserialize<Dictionary<string, ProjectFileLinkDto>>(File.ReadAllText(_projectFilesPath));
            if (loaded is null)
            {
                return;
            }
            lock (_projectFilesGate)
            {
                foreach (var (key, dto) in loaded)
                {
                    if (!Guid.TryParse(key, out var guid) || dto is null || string.IsNullOrWhiteSpace(dto.Path) || !KindFromName(dto.Kind, out var kind))
                    {
                        continue;
                    }
                    _projectFiles[new ProjectId(guid)] = (kind, dto.Path);
                }
            }
        }
        catch (Exception)
        {
            lock (_projectFilesGate)
            {
                _projectFiles.Clear();
            }
        }
    }

    private void SaveProjectFiles()
    {
        if (_projectFilesPath is null)
        {
            return;
        }
        try
        {
            HashSet<ProjectId>? known = null;
            try
            {
                known = [.. _bus.Snapshot().Show.Projects.Select(project => project.Id)];
            }
            catch (Exception)
            {
                known = null;
            }
            Dictionary<ProjectId, (ProjectSaveKind Kind, string Path)> copy;
            lock (_projectFilesGate)
            {
                if (known is not null)
                {
                    foreach (var id in _projectFiles.Keys.Where(id => !known.Contains(id)).ToList())
                    {
                        _projectFiles.Remove(id);
                    }
                }
                copy = new Dictionary<ProjectId, (ProjectSaveKind Kind, string Path)>(_projectFiles);
            }
            var directory = Path.GetDirectoryName(_projectFilesPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
            var dto = copy.ToDictionary(
                pair => pair.Key.Value.ToString(),
                pair => new ProjectFileLinkDto(KindName(pair.Value.Kind), pair.Value.Path));
            File.WriteAllText(_projectFilesPath, JsonSerializer.Serialize(dto));
        }
        catch (Exception)
        {
            return;
        }
    }

    private static string KindName(ProjectSaveKind kind) => kind switch
    {
        ProjectSaveKind.File => "file",
        ProjectSaveKind.Zip => "zip",
        ProjectSaveKind.Folder => "folder",
        _ => "file",
    };

    private static bool KindFromName(string name, out ProjectSaveKind kind)
    {
        switch (name)
        {
            case "file":
                kind = ProjectSaveKind.File;
                return true;
            case "zip":
                kind = ProjectSaveKind.Zip;
                return true;
            case "folder":
                kind = ProjectSaveKind.Folder;
                return true;
            default:
                kind = ProjectSaveKind.File;
                return false;
        }
    }

    [RelayCommand]
    private async Task ImportZipAsync()
    {
        var topLevel = _topLevel?.Invoke();
        if (topLevel is null)
        {
            SetTransientStatus("импорт недоступен");
            return;
        }
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Импорт проекта из ZIP",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("ARIA-проект (ZIP)") { Patterns = ["*.aria.zip"] },
            ],
        });
        if (files.Count == 0)
        {
            return;
        }
        var folders = await (_folderPicker ?? PickAudioFolderAsync)();
        if (folders.Count == 0)
        {
            return;
        }
        await ImportZipFile(files[0].Path.LocalPath, folders[0]);
    }

    [RelayCommand]
    private async Task ImportProjectAsync()
    {
        var topLevel = _topLevel?.Invoke();
        if (topLevel is null)
        {
            SetTransientStatus("импорт недоступен");
            return;
        }
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Импорт проекта",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("ARIA-проект") { Patterns = [$"*{ProjectFormat.FileExtension}", $"*{ProjectFormat.LegacyFileExtension}", "*.json"] },
            ],
        });
        if (files.Count == 0)
        {
            return;
        }
        await using var stream = await files[0].OpenReadAsync();
        using var reader = new StreamReader(stream);
        await ImportDocumentAsync(await reader.ReadToEndAsync(), Path.GetDirectoryName(files[0].Path.LocalPath), ProjectSaveKind.File, files[0].Path.LocalPath);
    }

    [RelayCommand]
    private async Task ImportAudio()
    {
        var topLevel = _topLevel?.Invoke();
        if (topLevel is null)
        {
            SetTransientStatus("импорт недоступен");
            return;
        }
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Импорт аудио в проект",
            AllowMultiple = true,
            FileTypeFilter =
            [
                AudioFileTypes.Filter,
            ],
        });
        if (files.Count == 0)
        {
            return;
        }
        await ImportAudioFilesAsync(files.Select(file => file.Path.LocalPath));
    }

    [RelayCommand]
    private async Task ImportAudioFolder()
    {
        var folders = await (_folderPicker ?? PickAudioFolderAsync)();
        if (folders.Count == 0)
        {
            return;
        }
        await ImportAudioFilesAsync(folders);
    }

    [RelayCommand]
    private async Task ImportProjectFolderAsync()
    {
        var folders = await (_folderPicker ?? PickProjectFolderAsync)();
        if (folders.Count == 0)
        {
            return;
        }
        var dir = folders[0];
        if (!ProjectFolder.HasProject(dir))
        {
            SetTransientStatus("папка проекта не открылась");
            return;
        }
        await OpenDroppedFolderAsync(dir);
    }

    private async Task<IReadOnlyList<string>> PickProjectFolderAsync()
    {
        var topLevel = _topLevel?.Invoke();
        if (topLevel is null)
        {
            return [];
        }
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Импорт папки проекта",
            AllowMultiple = false,
        });
        return [.. folders.Select(folder => folder.Path.LocalPath)];
    }

    private async Task<IReadOnlyList<string>> PickAudioFolderAsync()
    {
        var topLevel = _topLevel?.Invoke();
        if (topLevel is null)
        {
            return [];
        }
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Импорт папки с аудио",
            AllowMultiple = true,
        });
        return [.. folders.Select(folder => folder.Path.LocalPath)];
    }

    public Task<IReadOnlyList<TrackId>> ImportAudioFilesAsync(IEnumerable<string> paths, bool silent = false)
    {
        if (SelectedProject is null)
        {
            SetTransientStatus("нет проекта для импорта");
            return Task.FromResult<IReadOnlyList<TrackId>>([]);
        }
        return ImportIntoAsync(paths, silent, SelectedProject);
    }

    public void SaveProjectToFolder(string dir, ProjectVm target)
    {
        var (entries, scripts, settings, copies) = BuildPackagedModel(target, dir);
        Directory.CreateDirectory(Path.Combine(dir, ProjectFolder.FolderName));
        foreach (var (source, packaged) in copies)
        {
            var dest = Path.Combine(dir, packaged.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(source, dest, overwrite: true);
        }
        File.WriteAllText(ProjectFolder.ProjectPath(dir), ProjectFormat.Export(target.Name, entries, scripts, settings, LiveGlobalNumbering()));
        _projectDirs[target.Id] = dir;
        RecordProjectFile(target.Id, ProjectSaveKind.Folder, dir);
    }

    private (List<ProjectExportEntry> Entries, List<ProjectExportScript> Scripts, ProjectSettings? Settings, List<(string Source, string Packaged)> Copies) BuildPackagedModel(ProjectVm target, string? root)
    {
        var (entries, scripts, settings) = CollectExportModel(target, path => path);
        var candidates = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Consider(string? file)
        {
            if (file is not null && File.Exists(file) && seen.Add(file))
            {
                candidates.Add(file);
            }
        }
        foreach (var entry in entries)
        {
            Consider(entry.File);
        }
        foreach (var script in scripts)
        {
            foreach (var line in script.Lines)
            {
                foreach (var track in line.Tracks ?? [])
                {
                    Consider(track);
                }
            }
        }
        var rel = new Dictionary<string, string>(StringComparer.Ordinal);
        var copies = new List<(string Source, string Packaged)>();
        var rootFull = root is null ? null : Path.GetFullPath(root);
        var outside = new List<string>();
        foreach (var file in candidates)
        {
            var full = Path.GetFullPath(file);
            if (rootFull is not null && IsInside(rootFull, full))
            {
                rel[file] = Path.GetRelativePath(rootFull, full).Replace(Path.DirectorySeparatorChar, '/');
            }
            else
            {
                outside.Add(file);
            }
        }
        foreach (var (source, packaged) in ProjectFolder.BuildPackagingMap(outside, rel.Values))
        {
            rel[source] = packaged;
            copies.Add((source, packaged));
        }
        var mappedEntries = entries
            .Select(entry => entry.File is { } file && rel.TryGetValue(file, out var packaged)
                ? entry with { File = packaged }
                : entry)
            .ToList();
        var mappedScripts = scripts
            .Select(script => new ProjectExportScript(
                script.Name,
                script.Lines.Select(line => line with { Tracks = MapRefs(line.Tracks, path => rel.GetValueOrDefault(path, path)) })))
            .ToList();
        return (mappedEntries, mappedScripts, settings, copies);
    }

    private static bool IsInside(string rootFull, string fileFull)
    {
        var root = Path.TrimEndingDirectorySeparator(rootFull);
        return fileFull.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<ProjectImportReport?> OpenProjectFolderAsync(string dir)
    {
        if (!ProjectFolder.HasProject(dir))
        {
            return null;
        }
        string json;
        try
        {
            json = await File.ReadAllTextAsync(ProjectFolder.ProjectPath(dir));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SetTransientStatus("проект не открылся");
            return null;
        }
        var audioDir = Path.Combine(dir, ProjectFolder.ZipAudioDir);
        if (_audioImport is not null && Directory.Exists(audioDir))
        {
            IProgress<string>? progress = new Progress<string>(name => ProjectIoStatus = $"импорт: {name}");
            await _audioImport([audioDir], progress);
        }
        return await ImportDocumentAsync(json, dir, ProjectSaveKind.Folder, dir);
    }

    public void ExportZipToFile(string zipPath, ProjectVm target)
    {
        var (entries, scripts, settings, copies) = BuildPackagedModel(target, null);
        ProjectFolder.BuildZip(zipPath, ProjectFormat.Export(target.Name, entries, scripts, settings, LiveGlobalNumbering()), copies.Select(copy => copy.Source));
        RecordProjectFile(target.Id, ProjectSaveKind.Zip, zipPath);
    }

    public async Task<ProjectImportReport?> ImportZipFile(string zipPath, string destDir)
    {
        string json;
        try
        {
            json = await Task.Run(() => ProjectFolder.ExtractProject(zipPath, destDir));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SetTransientStatus("архив не открылся");
            return null;
        }
        if (_audioImport is not null)
        {
            IProgress<string>? progress = new Progress<string>(name => ProjectIoStatus = $"импорт: {name}");
            await _audioImport([Path.Combine(destDir, ProjectFolder.ZipAudioDir)], progress);
        }
        return await ImportDocumentAsync(json, destDir, ProjectSaveKind.Zip, zipPath);
    }

    public async Task ImportDroppedPathsAsync(IEnumerable<string> paths)
    {
        var inputs = paths.ToArray();
        var files = inputs.Where(input => !Directory.Exists(input)).ToArray();
        if (files.Length > 0)
        {
            await ImportAudioFilesAsync(files);
        }
        foreach (var folder in inputs.Where(Directory.Exists))
        {
            if (ProjectFolder.HasProject(folder))
            {
                await OpenDroppedFolderAsync(folder);
                continue;
            }
            var name = UniqueProjectName(FolderProjectName(folder));
            _awaitedProjectName = name;
            Submit(new CreateProject(name));
            var target = await WaitForProjectAsync(name);
            if (target is null)
            {
                SetTransientStatus($"не удалось создать проект: {name}");
                continue;
            }
            await ImportIntoAsync([folder], false, target);
            SaveProjectToFolder(folder, target);
            Submit(new SetActiveProject(target.Id));
        }
    }

    private async Task OpenDroppedFolderAsync(string folder)
    {
        var known = Projects.FirstOrDefault(pr => string.Equals(GetProjectDirectory(pr.Id), folder, StringComparison.OrdinalIgnoreCase));
        if (known is not null)
        {
            if (known.IsActive)
            {
                SetTransientStatus("Проект уже открыт");
                return;
            }
            Submit(new SetActiveProject(known.Id));
            return;
        }
        var opened = await OpenProjectFolderAsync(folder);
        if (opened is null)
        {
            return;
        }
        var imported = Projects.FirstOrDefault(pr => pr.Name == opened.ProjectName && string.Equals(GetProjectDirectory(pr.Id), folder, StringComparison.OrdinalIgnoreCase))
            ?? await WaitForProjectAsync(opened.ProjectName);
        if (imported is not null)
        {
            Submit(new SetActiveProject(imported.Id));
        }
    }

    private async Task<IReadOnlyList<TrackId>> ImportIntoAsync(IEnumerable<string> paths, bool silent, ProjectVm target)
    {
        var inputs = paths.ToArray();
        if (inputs.Length == 0)
        {
            return [];
        }
        if (_audioImport is null)
        {
            SetTransientStatus("импорт недоступен");
            return [];
        }
        IProgress<string>? progress = silent ? null : new Progress<string>(name => ProjectIoStatus = $"импорт: {name}");
        var report = await _audioImport(inputs, progress);
        var tracks = _trackSource?.Invoke() ?? [];
        var ordered = new List<TrackId>();
        foreach (var input in inputs)
        {
            foreach (var track in tracks
                .Where(t => MatchesInput(input, t.FilePath))
                .OrderBy(t => t.FilePath, StringComparer.Ordinal))
            {
                if (!ordered.Contains(track.Id))
                {
                    ordered.Add(track.Id);
                }
            }
        }
        _revealProject = ordered.Count > 0 ? target.Id : null;
        _revealTracks = ordered.Count > 0 ? ordered : null;
        foreach (var trackId in ordered)
        {
            Submit(new AddEntry(target.Id, trackId, null));
        }
        if (!silent)
        {
            SetTransientStatus($"импортировано: {report.Added}, пропущено: {report.Skipped}, ошибок: {report.Failed.Length}");
        }
        if (report.Failed.Length > 0)
        {
            var listed = string.Join("\n", report.Failed.Take(MaxListedImportErrors));
            if (report.Failed.Length > MaxListedImportErrors)
            {
                listed += $"\n…и ещё {report.Failed.Length - MaxListedImportErrors}";
            }
            AudioImportIncomplete?.Invoke("Не удалось распознать файлы:\n" + listed);
        }
        return ordered;
    }

    private string UniqueProjectName(string baseName)
    {
        if (!Projects.Any(p => p.Name.Equals(baseName, StringComparison.OrdinalIgnoreCase)))
        {
            return baseName;
        }
        var suffix = 2;
        while (Projects.Any(p => p.Name.Equals($"{baseName} {suffix}", StringComparison.OrdinalIgnoreCase)))
        {
            suffix++;
        }
        return $"{baseName} {suffix}";
    }

    private static string FolderProjectName(string folder)
    {
        var trimmed = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? "Новая папка" : name;
    }

    private async Task<ProjectVm?> WaitForProjectAsync(string name)
    {
        var deadline = Environment.TickCount64 + 5000;
        while (Environment.TickCount64 < deadline)
        {
            var found = Projects.FirstOrDefault(p => p.Name == name);
            if (found is not null)
            {
                return found;
            }
            await Task.Delay(20);
        }
        return Projects.FirstOrDefault(p => p.Name == name);
    }

    private static bool MatchesInput(string input, string trackPath)
    {
        if (trackPath.Equals(input, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        var root = input.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return trackPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    public string ExportSelectedDocument()
    {
        if (SelectedProject is null)
        {
            throw new InvalidOperationException("Нет выбранного проекта");
        }
        return ExportDocument(SelectedProject);
    }

    private string ExportDocument(ProjectVm target)
    {
        var (entries, scripts, settings) = CollectExportModel(target, path => path);
        return ProjectFormat.Export(target.Name, entries, scripts, settings, LiveGlobalNumbering());
    }

    private NumberingMode LiveGlobalNumbering() => _bus.Snapshot().Mixer.EffectiveGlobal.Numbering;

    private (List<ProjectExportEntry> Entries, List<ProjectExportScript> Scripts, ProjectSettings? Settings) CollectExportModel(ProjectVm target, Func<string, string> mapPath)
    {
        var tracks = _trackSource?.Invoke() ?? [];
        var files = tracks.ToDictionary(t => t.Id, t => t.FilePath);
        var entries = target.Entries.Select(entry => entry.IsNote
            ? new ProjectExportEntry(null, Text: entry.Note)
            : new ProjectExportEntry(
                mapPath(files.GetValueOrDefault(entry.TrackId, entry.DisplayName)),
                entry.Overrides)).ToList();
        var show = _bus.Snapshot().Show;
        var scripts = show.Scripts
            .Where(s => s.Project == target.Id || (s.Project is null && target.Id == show.ActiveId))
            .Select(script => new ProjectExportScript(
            script.Name,
            script.Lines.Select(line => new ProjectExportScriptLine(
                ScriptPanelViewModel.FormatLineTime(line.AtElapsed),
                line.Text,
                MapRefs(ScriptPanelViewModel.TrackPaths(line.Mentions, tracks), mapPath))))).ToList();
        return (entries, scripts, target.Settings);
    }

    private static string[]? MapRefs(string[]? refs, Func<string, string> mapPath) =>
        refs is null ? null : [.. refs.Select(mapPath)];

    public string? GetProjectDirectory(ProjectId? id) => id is { } pid ? _projectDirs.GetValueOrDefault(pid) : null;

    public async Task<ProjectImportReport> ImportDocumentAsync(string json, string? sourceDir = null, ProjectSaveKind? sourceKind = null, string? sourcePath = null)
    {
        ProjectFileDocument document;
        try
        {
            document = ProjectFormat.Import(json);
        }
        catch (ProjectFormatException e)
        {
            return await FailDocumentImport(e.Message);
        }
        var settings = ProjectFormat.ToSettings(document.Settings);
        var tracks = _trackSource?.Invoke() ?? [];
        var byPath = tracks.ToDictionary(t => UnicodePaths.Key(t.FilePath), t => t.Id);
        var byName = tracks
            .GroupBy(t => UnicodePaths.Key(Path.GetFileName(t.FilePath)), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
        var imports = new List<ImportProjectEntry>();
        var missing = new List<string>();
        var pendingTransitions = 0;
        foreach (var entry in document.Entries)
        {
            if (string.Equals(entry.Kind, "note", StringComparison.OrdinalIgnoreCase))
            {
                imports.Add(new ImportProjectEntry(null, Text: entry.Text));
                continue;
            }
            if (entry.File is null || !TryResolveTrack(entry.File, sourceDir, byPath, byName, out var trackId))
            {
                missing.Add(entry.File ?? string.Empty);
                continue;
            }
            if (entry.Transition is { Kind: var kind } && !kind.Equals("cut", StringComparison.OrdinalIgnoreCase))
            {
                pendingTransitions++;
            }
            imports.Add(new ImportProjectEntry(trackId, ProjectFormat.ToOverrides(entry)));
        }
        var stagedScripts = new List<StagedProjectScript>();
        foreach (var script in document.Scripts)
        {
            var scriptName = script.Name.Trim();
            var stagedLines = new List<StagedProjectScriptLine>();
            foreach (var line in script.Lines ?? [])
            {
                if (!ScriptPanelViewModel.TryParseLineTime(line.At, out var at))
                {
                    return await FailDocumentImport($"bad-script: {scriptName}: неверное время: {line.At}");
                }
                stagedLines.Add(new StagedProjectScriptLine(at, line.Text ?? string.Empty, ResolveScriptRefs(line.Tracks, sourceDir, byPath, byName)));
            }
            stagedScripts.Add(new StagedProjectScript(scriptName, stagedLines));
        }
        if (imports.Count == 0)
        {
            var empty = new ProjectImportReport(document.Name, 0, [.. missing], 0, "нет известных треков");
            if (stagedScripts.Count > 0)
            {
                var shellName = UniqueProjectName(document.Name);
                _awaitedProjectName = shellName;
                Submit(new CreateProject(shellName));
                MergeProjectScripts(stagedScripts, shellName);
                NoteProjectDirectory(shellName, sourceDir, sourceKind, sourcePath);
                if (settings is not null)
                {
                    var shell = await WaitForProjectAsync(shellName);
                    if (shell is not null)
                    {
                        Submit(new SetProjectSettings(shell.Id, settings));
                    }
                }
            }
            if (empty.MissingFiles.Length > 0)
            {
                ProjectImportMissing?.Invoke(empty);
            }
            return empty;
        }
        _awaitedProjectName = document.Name;
        Submit(new ImportProject(document.Name, [.. imports], settings));
        var pathsByTrack = tracks.ToDictionary(t => t.Id, t => t.FilePath);
        var missingIds = imports.Select(i => i.Track).OfType<TrackId>().Distinct()
            .Where(id => pathsByTrack.TryGetValue(id, out var path) && !File.Exists(path))
            .ToImmutableArray();
        if (!missingIds.IsEmpty)
        {
            Submit(new MarkMissing(missingIds));
        }
        MergeProjectScripts(stagedScripts, document.Name);
        NoteProjectDirectory(document.Name, sourceDir, sourceKind, sourcePath);
        LastImportError = string.Empty;
        var report = new ProjectImportReport(document.Name, imports.Count, [.. missing], pendingTransitions);
        SetTransientStatus(Describe(report));
        if (report.MissingFiles.Length > 0)
        {
            ProjectImportMissing?.Invoke(report);
        }
        return report;
    }

    private Task<ProjectImportReport> FailDocumentImport(string error)
    {
        LastImportError = error;
        SetTransientStatus("импорт не удался");
        ImportFailed?.Invoke(error);
        return Task.FromResult(new ProjectImportReport(string.Empty, 0, [], 0, error));
    }

    private static bool TryResolveTrack(string file, string? sourceDir, Dictionary<string, TrackId> byPath, Dictionary<string, TrackId> byName, out TrackId trackId)
    {
        if (byPath.TryGetValue(UnicodePaths.Key(file), out trackId))
        {
            return true;
        }
        if (sourceDir is not null)
        {
            var combined = Path.Combine(sourceDir, file);
            if (byPath.TryGetValue(UnicodePaths.Key(combined), out trackId))
            {
                return true;
            }
            if (byName.TryGetValue(UnicodePaths.Key(Path.GetFileName(combined)), out trackId))
            {
                return true;
            }
        }
        return byName.TryGetValue(UnicodePaths.Key(Path.GetFileName(file)), out trackId);
    }

    private static ImmutableArray<TrackId> ResolveScriptRefs(string[]? refs, string? sourceDir, Dictionary<string, TrackId> byPath, Dictionary<string, TrackId> byName)
    {
        if (refs is null || refs.Length == 0)
        {
            return [];
        }
        var result = new List<TrackId>(refs.Length);
        foreach (var file in refs)
        {
            result.Add(TryResolveTrack(file, sourceDir, byPath, byName, out var id) ? id : TrackId.New());
        }
        return [.. result];
    }

    private void NoteProjectDirectory(string projectName, string? dir, ProjectSaveKind? kind = null, string? linkPath = null)
    {
        if (dir is null)
        {
            return;
        }
        _pendingDirs.Add((projectName, dir, kind, linkPath));
        DrainPendingDirs(_bus.Snapshot().Show);
    }

    private void DrainPendingDirs(ShowState state)
    {
        if (_pendingDirs.Count == 0)
        {
            return;
        }
        var remaining = new List<(string Name, string Dir, ProjectSaveKind? Kind, string? LinkPath)>();
        foreach (var (name, dir, kind, linkPath) in _pendingDirs)
        {
            var project = state.Projects.LastOrDefault(pr => pr.Name == name);
            if (project is null)
            {
                remaining.Add((name, dir, kind, linkPath));
                continue;
            }
            _projectDirs[project.Id] = dir;
            if (kind is { } linkKind && linkPath is not null)
            {
                RecordProjectFile(project.Id, linkKind, linkPath);
            }
        }
        _pendingDirs.Clear();
        _pendingDirs.AddRange(remaining);
    }

    private void MergeProjectScripts(List<StagedProjectScript> staged, string projectName)
    {
        if (staged.Count == 0)
        {
            return;
        }
        foreach (var script in staged)
        {
            (_pendingProjectScripts ??= []).Add(script with { ProjectName = projectName });
        }
        FlushProjectScripts(_bus.Snapshot().Show);
    }

    private void FlushProjectScripts(ShowState state)
    {
        if (_pendingProjectScripts is not { Count: > 0 })
        {
            return;
        }
        var remaining = new List<StagedProjectScript>();
        var created = false;
        foreach (var staged in _pendingProjectScripts)
        {
            var project = state.Projects.FirstOrDefault(pr => pr.Name == staged.ProjectName);
            if (project is null)
            {
                remaining.Add(staged);
                continue;
            }
            var target = state.Scripts.FirstOrDefault(s => s.Name == staged.Name && s.Project == project.Id);
            if (target is null)
            {
                if (_submittedProjectScripts.Add((project.Id, staged.Name)))
                {
                    Submit(new CreateScript(staged.Name, project.Id));
                    created = true;
                }
                remaining.Add(staged);
                continue;
            }
            foreach (var line in staged.Lines)
            {
                if (target.Lines.Any(l => l.AtElapsed == line.At
                    && (l.Text ?? string.Empty) == line.Text
                    && l.Mentions.Select(m => m.Track).SequenceEqual(line.Mentions)))
                {
                    continue;
                }
                Submit(new AddScriptLine(target.Id, line.At, line.Text, line.Mentions));
            }
        }
        _pendingProjectScripts = remaining.Count == 0 ? null : remaining;
        if (created)
        {
            FlushProjectScripts(_bus.Snapshot().Show);
        }
    }

    private sealed record StagedProjectScriptLine(TimeSpan At, string Text, ImmutableArray<TrackId> Mentions);

    private sealed record StagedProjectScript(string Name, List<StagedProjectScriptLine> Lines, string ProjectName = "");

    private static string Describe(ProjectImportReport report)
    {
        if (report.Error is not null)
        {
            return "импорт не удался";
        }
        var text = $"импортировано: {report.ProjectName} ({report.Added})";
        if (report.MissingFiles.Length > 0)
        {
            text += $", пропущено файлов: {report.MissingFiles.Length}";
        }
        if (report.PendingTransitions > 0)
        {
            text += $", переходы встык: {report.PendingTransitions}";
        }
        return text;
    }

    public void RemoveEntryAt(EntryVm entry) => Submit(new RemoveEntry(entry.Id));

    public void SetEntryEndAction(EntryVm entry, EndAction? action)
    {
        if (entry.IsNote)
        {
            return;
        }
        var freshEntry = _bus.Snapshot().Show.Projects
            .SelectMany(p => p.Entries)
            .FirstOrDefault(e => e.Id == entry.Id);
        var fresh = (freshEntry?.Content as TrackContent)?.Overrides;
        ProjectOverrides? merged;
        if ((fresh ?? entry.Overrides) is { } current)
        {
            var next = current with { EndAction = action };
            merged = next == new ProjectOverrides() ? null : next;
        }
        else if (action is null)
        {
            return;
        }
        else
        {
            merged = new ProjectOverrides(EndAction: action);
        }
        Submit(new SetEntryOverrides(entry.Id, merged));
    }

    public void SetEntryBacking(EntryVm entry, TrackId? backing)
    {
        var current = (_bus.Snapshot().Show.Projects.SelectMany(p => p.Entries).FirstOrDefault(e => e.Id == entry.Id)?.Content as TrackContent)?.Overrides;
        ProjectOverrides? merged;
        if (current is not null)
        {
            var next = current with { Backing = backing };
            merged = next == new ProjectOverrides() ? null : next;
        }
        else if (backing is null)
        {
            return;
        }
        else
        {
            merged = new ProjectOverrides(Backing: backing);
        }
        Submit(new SetEntryOverrides(entry.Id, merged));
    }

    private async Task<TrackId?> ImportBackingAsync(string path)
    {
        if (_audioImport is null)
        {
            return null;
        }
        await _audioImport([path], null);
        var key = UnicodePaths.Key(path);
        return _trackSource?.Invoke().FirstOrDefault(t => UnicodePaths.Key(t.FilePath) == key)?.Id;
    }

    public ProjectSettingsVm CreateProjectSettingsVm(ProjectVm project, bool autoApply = false)
    {
        var fresh = _bus.Snapshot().Show.Projects.FirstOrDefault(p => p.Id == project.Id);
        return new ProjectSettingsVm(Submit, project.Id, fresh?.Settings ?? project.Settings, fresh?.Name ?? project.Name, autoApply);
    }

    public Action<ProjectSettingsVm>? ProjectInspectorRequest { get; set; }

    [RelayCommand]
    private async Task OpenProjectSettingsAsync(ProjectVm? project = null)
    {
        var target = project ?? SelectedProject;
        if (target is null)
        {
            return;
        }
        if (ProjectInspectorRequest is { } inspect)
        {
            inspect(CreateProjectSettingsVm(target, autoApply: true));
            return;
        }
        if (_topLevel?.Invoke() is not Window owner)
        {
            return;
        }
        var dialog = new ProjectSettingsDialog(CreateProjectSettingsVm(target));
        App.AttachDialogHotkeys(dialog, owner);
        await dialog.ShowDialog(owner);
    }

    public TrackAudioVm CreateEntryAudioEditor(EntryVm entry)
    {
        var snapshot = _bus.Snapshot();
        var global = snapshot.Mixer.EffectiveGlobal;
        var track = _trackSource?.Invoke().FirstOrDefault(t => t.Id == entry.TrackId);
        var freshEntry = snapshot.Show.Projects
            .SelectMany(p => p.Entries)
            .FirstOrDefault(e => e.Id == entry.Id);
        var fresh = (freshEntry?.Content as TrackContent)?.Overrides;
        var initial = fresh?.Audio
            ?? entry.Overrides?.Audio
            ?? _trackAudio?.Invoke(entry.TrackId)
            ?? track?.Defaults.Audio;
        var editor = new TrackAudioVm(
            Submit,
            entry.TrackId,
            initial,
            entry.Id,
            global.NormalizeTargetLufs,
            global.NormalizeEnabled,
            () => _trackAudio?.Invoke(entry.TrackId)?.MeasuredLufs,
            initialGrid: track?.Defaults.Grid,
            trackDuration: track?.Duration ?? TimeSpan.Zero,
            currentPosition: _playingPosition is { } playing ? () => playing(entry.TrackId) : null,
            initialBacking: fresh?.Backing ?? entry.Overrides?.Backing,
            backingOptions: () => [.. (_trackSource?.Invoke() ?? []).Where(t => t.Id != entry.TrackId).Select(t => new BackingOption(t.Id, t.DefaultName))],
            setBacking: backing => SetEntryBacking(entry, backing),
            importBacking: ImportBackingAsync)
        {
            InheritTrackSettings = (fresh ?? entry.Overrides)?.Audio is null,
        };
        return editor;
    }

    public async Task DeleteProjectAtAsync(ProjectVm project) => await RequestDeleteProjectAsync(project);

    private async Task RequestDeleteProjectAsync(ProjectVm project)
    {
        var confirm = ConfirmDeleteProject;
        if (confirm is not null && !await confirm(project))
        {
            return;
        }
        Submit(new DeleteProject(project.Id));
    }

    public void MoveEntry(EntryId id, int newIndex)
    {
        if (SelectedProject is not { } project)
        {
            return;
        }
        var from = EntryIndex(id);
        if (from < 0 || newIndex < 0 || newIndex >= project.Entries.Count)
        {
            return;
        }
        Submit(new MoveEntry(id, newIndex));
    }

    public int EntryIndex(EntryId id)
    {
        if (SelectedProject is not { } project)
        {
            return -1;
        }
        for (var i = 0; i < project.Entries.Count; i++)
        {
            if (project.Entries[i].Id == id)
            {
                return i;
            }
        }
        return -1;
    }

    public void AddEntryAt(TrackId track, int index)
    {
        if (SelectedProject is not { } project)
        {
            return;
        }
        Submit(new AddEntry(project.Id, track, Math.Clamp(index, 0, project.Entries.Count)));
    }

    public void EnqueueEntry(EntryVm entry)
    {
        if (!entry.IsNote)
        {
            Submit(new EnqueueEntry(entry.Id));
        }
    }

    public void PlayEntry(EntryVm entry)
    {
        if (!entry.IsNote)
        {
            Submit(new JumpTo(entry.Id));
        }
    }

    public void AddNote(ProjectVm project, EntryVm? anchor = null)
    {
        CommitNoteEdit();
        CommitEntryRename();
        var at = anchor is { } entry && project.Entries.Contains(entry) ? project.Entries.IndexOf(entry) : (int?)null;
        _pendingSelect = (project.Id, at ?? project.Entries.Count);
        Submit(new AddNoteEntry(project.Id, "Заметка", at));
    }

    public void SetNoteText(EntryVm entry, string text)
    {
        if (entry.IsNote)
        {
            Submit(new SetNoteText(entry.Id, text));
        }
    }

    public void ToggleNoteExpanded(EntryVm entry)
    {
        if (!entry.IsNote)
        {
            return;
        }
        CommitNoteEdit();
        CommitEntryRename();
        if (!_expandedNotes.Remove(entry.Id))
        {
            _expandedNotes.Add(entry.Id);
        }
        RebuildRows();
    }

    public bool IsEditingNote => _editingNote is not null;

    public void BeginNoteEdit(EntryVm entry)
    {
        if (!entry.IsNote)
        {
            return;
        }
        if (_editingNote == entry.Id)
        {
            return;
        }
        CommitEntryRename();
        CommitNoteEdit();
        _editingNote = entry.Id;
        NoteDraft = entry.Note ?? string.Empty;
        RebuildRows();
    }

    public void CancelNoteEdit()
    {
        if (_editingNote is null)
        {
            return;
        }
        _editingNote = null;
        NoteDraft = string.Empty;
        RebuildRows();
    }

    public void CommitNoteEdit()
    {
        if (_editingNote is not { } id)
        {
            return;
        }
        var draft = NoteDraft;
        _editingNote = null;
        NoteDraft = string.Empty;
        RebuildRows();
        if (NoteContent.TryCreate(draft, out var note) && note is not null)
        {
            Submit(new SetNoteText(id, note.Text));
        }
    }

    public void CommitNoteText(EntryVm entry, string text)
    {
        if (!entry.IsNote || _editingNote != entry.Id)
        {
            return;
        }
        NoteDraft = text;
        CommitNoteEdit();
    }

    public bool IsRenamingEntry => _renamingEntry is not null;

    public void BeginEntryRename(EntryVm entry)
    {
        if (entry.IsNote)
        {
            return;
        }
        if (_renamingEntry == entry.Id)
        {
            return;
        }
        CommitEntryRename();
        CommitNoteEdit();
        _renamingEntry = entry.Id;
        RenameDraft = SelectedProject?.Entries.FirstOrDefault(e => e.Id == entry.Id)?.DisplayName ?? entry.DisplayName;
        RebuildRows();
    }

    public void CancelEntryRename()
    {
        if (_renamingEntry is null)
        {
            return;
        }
        _renamingEntry = null;
        RenameDraft = string.Empty;
        RebuildRows();
    }

    public void CommitEntryRename()
    {
        if (_renamingEntry is not { } id)
        {
            return;
        }
        var draft = RenameDraft;
        _renamingEntry = null;
        RenameDraft = string.Empty;
        RebuildRows();
        var trimmed = draft.Trim();
        string? newName = trimmed.Length == 0 ? null : trimmed;
        var fresh = (_bus.Snapshot().Show.Projects.SelectMany(p => p.Entries).FirstOrDefault(e => e.Id == id)?.Content as TrackContent)?.Overrides;
        if (fresh?.Name == newName)
        {
            return;
        }
        ProjectOverrides? merged;
        if (fresh is { } current)
        {
            var next = current with { Name = newName };
            merged = next == new ProjectOverrides() ? null : next;
        }
        else
        {
            merged = new ProjectOverrides(Name: newName);
        }
        Submit(new SetEntryOverrides(id, merged));
    }

    public void CommitEntryRenameText(EntryVm entry, string text)
    {
        if (entry.IsNote || _renamingEntry != entry.Id)
        {
            return;
        }
        RenameDraft = text;
        CommitEntryRename();
    }

    private void RebuildRows()
    {
        if (_lastShow is { } show)
        {
            Rebuild(show, _trackSource?.Invoke() ?? []);
        }
    }

    public void SetLinkedTrack(TrackId? track)
    {
        if (_linkedTrackId == track)
        {
            return;
        }
        _linkedTrackId = track;
        if (_lastShow is { } show)
        {
            Rebuild(show, _trackSource?.Invoke() ?? []);
        }
    }

    private void Post(Action work)
    {
        if (_sync is { } sync)
        {
            sync.Post(_ => work(), null);
        }
        else
        {
            work();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _statusClear?.Cancel();
        _statusClear?.Dispose();
        foreach (var cts in _autosaveCts.Values)
        {
            cts.Cancel();
        }
        _autosaveCts.Clear();
        _autosaveTasks.Clear();
        _subscription.Dispose();
    }

    internal void SetTransientStatus(string text)
    {
        ProjectIoStatus = text;
        _statusClear?.Cancel();
        _statusClear?.Dispose();
        var cts = new CancellationTokenSource();
        _statusClear = cts;
        _ = ClearStatusAfterDelayAsync(cts.Token);
    }

    private async Task ClearStatusAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(_transientStatusTtl, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        Post(() => ProjectIoStatus = string.Empty);
    }

    private void Submit(Command command) => _bus.Submit(_client, Interlocked.Increment(ref _seq), command);

    private void Apply(StateEvent e)
    {
        Post(() => ApplyOnUi(e));
    }

    private void ApplyOnUi(StateEvent e)
    {
        switch (e)
        {
            case ShowDelta delta:
                Rebuild(delta.State, _trackSource?.Invoke() ?? []);
                FlushProjectScripts(delta.State);
                break;
            case MixerDelta delta:
                var globalNumbering = delta.State.EffectiveGlobal.Numbering;
                if (globalNumbering != _globalNumbering)
                {
                    _globalNumbering = globalNumbering;
                    if (_lastShow is { } lastShow)
                    {
                        Rebuild(lastShow, _trackSource?.Invoke() ?? []);
                    }
                }
                break;
            case TransportDelta delta:
                var incoming = new HashSet<TrackId>(delta.State.Faulted);
                var incomingCauses = FaultCauseMap(delta.State);
                var faultsChanged = !incoming.SetEquals(_faulted) || !CausesEqual(incomingCauses);
                var activeEntry = delta.State.Status is TransportStatus.Playing or TransportStatus.Paused
                    ? delta.State.Current?.EntryId
                    : null;
                if (!faultsChanged && activeEntry == _currentEntryId)
                {
                    break;
                }
                if (faultsChanged)
                {
                    _faulted.Clear();
                    foreach (var id in incoming)
                    {
                        _faulted.Add(id);
                    }
                    MirrorFaultCauses(delta.State);
                }
                _currentEntryId = activeEntry;
                if (_lastShow is { } show)
                {
                    Rebuild(show, _trackSource?.Invoke() ?? []);
                }
                break;
        }
    }

    private void MirrorFaultCauses(TransportState state)
    {
        _faultCauses.Clear();
        foreach (var entry in FaultCauseMap(state))
        {
            _faultCauses[entry.Key] = entry.Value;
        }
    }

    private static Dictionary<TrackId, SourceOpenFault> FaultCauseMap(TransportState state)
    {
        var map = new Dictionary<TrackId, SourceOpenFault>();
        if (state.FaultCauses.IsDefault)
        {
            return map;
        }
        foreach (var mark in state.FaultCauses)
        {
            map[mark.Track] = mark.Cause;
        }
        return map;
    }

    private bool CausesEqual(Dictionary<TrackId, SourceOpenFault> incoming)
    {
        if (incoming.Count != _faultCauses.Count)
        {
            return false;
        }
        foreach (var entry in incoming)
        {
            if (!_faultCauses.TryGetValue(entry.Key, out var cause) || cause != entry.Value)
            {
                return false;
            }
        }
        return true;
    }

    private void RefreshActiveProject(ProjectId? activeId)
    {
        foreach (var project in Projects)
        {
            project.SetActive(project.Id == activeId);
        }
        _syncingSelection = true;
        SelectedProject = SelectedProject?.Id == activeId
            ? SelectedProject
            : Projects.FirstOrDefault(p => p.Id == activeId) ?? SelectedProject;
        _syncingSelection = false;
        RefreshVisible();
        RefreshCenterHeader();
    }

    private string BuildKey(ShowState state, ImmutableArray<Track> tracks, bool includeActive = true)
    {
        var sb = new StringBuilder();
        if (includeActive)
        {
            sb.Append(state.ActiveId);
        }
        foreach (var project in state.Projects)
        {
            sb.Append('|').Append(project.Id).Append(':').Append(project.Name)
                .Append(includeActive && project.Id == state.ActiveId ? "*" : ".")
                .Append('|').Append(project.Settings);
            if (project.Settings?.Eq is { } settingsEq)
            {
                foreach (var band in settingsEq.Bands)
                {
                    sb.Append('|').Append(band);
                }
            }
            foreach (var entry in project.Entries)
            {
                sb.Append('|').Append(entry)
                    .Append(entry.Content is TrackContent keyContent ? RuntimeHelpers.GetHashCode(_thumbs?.For(keyContent.TrackId)) : 0);
            }
        }
        foreach (var track in tracks)
        {
            sb.Append('|').Append(track);
        }
        var faultedHash = 0;
        foreach (var id in _faulted)
        {
            faultedHash ^= HashCode.Combine(id, _faultCauses.GetValueOrDefault(id, SourceOpenFault.Unknown));
        }
        var expandedHash = 0;
        foreach (var id in _expandedNotes)
        {
            expandedHash ^= id.GetHashCode();
        }
        sb.Append('|').Append(faultedHash).Append('|').Append(expandedHash).Append('|').Append(_editingNote).Append('|').Append(_renamingEntry).Append('|').Append(_linkedTrackId).Append('|').Append(_currentEntryId).Append('|').Append(_rowSettings).Append('|').Append(_globalNumbering);
        return sb.ToString();
    }

    private void Rebuild(ShowState state, ImmutableArray<Track> tracks, bool full = false)
    {
        if (_rebuilding)
        {
            return;
        }
        _rebuilding = true;
        try
        {
            RebuildCore(state, tracks, full);
        }
        finally
        {
            _rebuilding = false;
        }
    }

    private static bool EntryNameChanged(Project previous, Project current)
    {
        foreach (var entry in current.Entries)
        {
            if (entry.Content is not TrackContent content)
            {
                continue;
            }
            var previousEntry = previous.Entries.FirstOrDefault(e => e.Id == entry.Id);
            if (previousEntry?.Content is TrackContent previousContent && previousContent.Overrides?.Name != content.Overrides?.Name)
            {
                return true;
            }
        }
        return false;
    }

    private void RebuildCore(ShowState state, ImmutableArray<Track> tracks, bool full)
    {
        var previous = _lastShow;
        _lastShow = state;
        DrainPendingDirs(state);
        if (previous is not null)
        {
            foreach (var project in state.Projects)
            {
                if (!TryGetProjectFile(project.Id, out _))
                {
                    continue;
                }
                Project? matchedPrevious = null;
                ProjectSettings? previousSettings = null;
                foreach (var previousProject in previous.Projects)
                {
                    if (previousProject.Id == project.Id)
                    {
                        previousSettings = previousProject.Settings;
                        matchedPrevious = previousProject;
                        break;
                    }
                }
                if (matchedPrevious is not null && (!object.Equals(previousSettings, project.Settings) || EntryNameChanged(matchedPrevious, project)))
                {
                    ScheduleProjectAutosave(project.Id);
                }
            }
        }
        var key = BuildKey(state, tracks);
        if (key == _lastKey)
        {
            return;
        }
        var contentKey = BuildKey(state, tracks, includeActive: false);
        if (!full && contentKey == _lastContentKey)
        {
            _lastKey = key;
            _lastContentKey = contentKey;
            RefreshActiveProject(state.ActiveId);
            return;
        }
        _lastKey = key;
        _lastContentKey = contentKey;

        _newProjectCounter = Math.Max(_newProjectCounter, state.Projects.Length);
        var trackNames = tracks.ToDictionary(t => t.Id, t => t.DefaultName);
        var trackEndActions = tracks.ToDictionary(t => t.Id, t => t.Defaults.EndAction);
        var trackDurations = tracks.ToDictionary(t => t.Id, t => t.Duration);
        var trackFiles = tracks.ToDictionary(t => t.Id, t => Path.GetFileName(t.FilePath));
        var trackPaths = tracks.ToDictionary(t => t.Id, t => t.FilePath);
        var selectedProjectId = SelectedProject?.Id;
        var selectedEntryId = SelectedEntry?.Id;
        var awaitedName = _awaitedProjectName;

        Projects.Clear();
        foreach (var project in state.Projects)
        {
            var projectVm = new ProjectVm(project.Id, project.Name, project.Id == state.ActiveId, project.Settings);
            var numbering = project.Settings?.EffectiveNumbering(_globalNumbering) ?? _globalNumbering;
            var projectOrdinal = 0;
            for (var index = 0; index < project.Entries.Length; index++)
            {
                var entry = project.Entries[index];
                if (entry.Content is NoteContent note)
                {
                    var notePosition = string.Empty;
                    if (numbering == NumberingMode.All)
                    {
                        projectOrdinal++;
                        notePosition = $"{projectOrdinal:00}";
                    }
                    projectVm.Entries.Add(new EntryVm(
                        entry.Id,
                        default,
                        note.Text,
                        string.Empty,
                        OneLine(note.Text),
                        null,
                        note.Text,
                        null,
                        null,
                        false,
                        notePosition,
                        TimeSpan.Zero,
                        false,
                        false,
                        EndAction.Advance,
                        true,
                        _expandedNotes.Contains(entry.Id),
                        _editingNote == entry.Id));
                    continue;
                }
                var content = (TrackContent)entry.Content;
                var position = string.Empty;
                if (numbering != NumberingMode.Off)
                {
                    projectOrdinal++;
                    position = $"{projectOrdinal:00}";
                }
                var displayName = content.Overrides?.Name ?? trackNames.GetValueOrDefault(content.TrackId, $"track {content.TrackId.Value:N}");
                var fileName = trackFiles.GetValueOrDefault(content.TrackId, displayName);
                var duration = trackDurations.GetValueOrDefault(content.TrackId, TimeSpan.Zero);
                var trackEndAction = trackEndActions.GetValueOrDefault(content.TrackId, EndAction.Advance);
                var effectiveEndAction = content.Overrides?.EndAction
                    ?? (trackEndAction != EndAction.Advance ? trackEndAction : project.Settings?.DefaultEndAction ?? _rowSettings.DefaultEndAction);
                projectVm.Entries.Add(new EntryVm(
                    entry.Id,
                    content.TrackId,
                    displayName,
                    fileName,
                    RowFormatter.Format(
                        _rowSettings.RowFormat,
                        position,
                        RowFormatter.DisplayName(_rowSettings, displayName, fileName),
                        fileName,
                        duration.ToString(@"mm\:ss")),
                    content.Overrides?.Color,
                    content.Overrides?.Note,
                    content.Overrides,
                    _thumbs?.For(content.TrackId),
                    _faulted.Contains(content.TrackId),
                    position,
                    duration,
                    _linkedTrackId == content.TrackId,
                    _currentEntryId == entry.Id,
                    effectiveEndAction,
                    false,
                    false,
                    false,
                    _renamingEntry == entry.Id,
                    TrackPath: trackPaths.GetValueOrDefault(content.TrackId)));
            }
            Projects.Add(projectVm);
        }

        ProjectVm? awaited = null;
        if (awaitedName is not null)
        {
            awaited = Projects.FirstOrDefault(p => p.Name == awaitedName);
            if (awaited is not null)
            {
                _awaitedProjectName = null;
            }
        }
        _syncingSelection = true;
        SelectedProject = awaited
            ?? Projects.FirstOrDefault(p => p.Id == selectedProjectId)
            ?? Projects.FirstOrDefault(p => p.Id == state.ActiveId)
            ?? Projects.FirstOrDefault();
        var pendingRow = _pendingSelect is { } pending && SelectedProject?.Id == pending.Project && pending.Index < SelectedProject.Entries.Count
            ? SelectedProject.Entries[pending.Index]
            : null;
        _pendingSelect = null;
        SelectedEntry = pendingRow ?? SelectedProject?.Entries.FirstOrDefault(e => e.Id == selectedEntryId) ?? SelectedProject?.Entries.FirstOrDefault();
        _syncingSelection = false;
        RefreshVisible();
        RefreshCenterHeader();
        FireReveal();
    }

    private void FireReveal()
    {
        var tracks = _revealTracks;
        var target = _revealProject;
        _revealProject = null;
        _revealTracks = null;
        if (tracks is not { Count: > 0 } || target is null || SelectedProject?.Id != target)
        {
            return;
        }
        var row = SelectedProject.Entries.FirstOrDefault(e => !e.IsNote && tracks.Contains(e.TrackId));
        if (row is not null)
        {
            SelectedEntry = row;
            RevealRequested?.Invoke(row);
        }
    }

    partial void OnSelectedProjectChanged(ProjectVm? value)
    {
        if (!_syncingSelection && !_rebuilding)
        {
            CommitNoteEdit();
            CommitEntryRename();
        }
        RefreshVisible();
        RefreshCenterHeader();
        if (!_syncingSelection && value is { } project && _bus.Snapshot().Show.ActiveId != project.Id)
        {
            Submit(new SetActiveProject(project.Id));
        }
    }

    partial void OnCenterSearchTextChanged(string value)
    {
        RefreshVisible();
        RefreshCenterHeader();
    }

    partial void OnSelectedEntryChanged(EntryVm? value)
    {
        if (!_syncingSelection && !_rebuilding && _editingNote is { } editing && value?.Id != editing)
        {
            CommitNoteEdit();
        }
        if (!_syncingSelection && !_rebuilding && _renamingEntry is { } renaming && value?.Id != renaming)
        {
            CommitEntryRename();
        }
    }

    [RelayCommand]
    private void ClearSearch() => CenterSearchText = string.Empty;

    private void RefreshCenterHeader()
    {
        if (SelectedProject is null)
        {
            EntryCountText = string.Empty;
            IsSelectedProjectEmpty = false;
            return;
        }
        IsSelectedProjectEmpty = SelectedProject.Entries.Count == 0;
        var seconds = 0;
        foreach (var entry in SelectedProject.Entries)
        {
            seconds += (int)entry.Duration.TotalSeconds;
        }
        var total = seconds >= 3600
            ? $"{seconds / 3600}:{seconds % 3600 / 60:00}:{seconds % 60:00}"
            : $"{seconds / 60}:{seconds % 60:00}";
        var count = SelectedProject.Entries.Count;
        var notes = SelectedProject.Entries.Count(entry => entry.IsNote);
        var tracks = count - notes;
        var shown = VisibleEntries.Count;
        var tracksText = $"{tracks} {TrackCountWord(tracks)}";
        if (notes > 0)
        {
            tracksText += $" · {notes} {NoteCountWord(notes)}";
        }
        EntryCountText = CenterSearchText.Length == 0 || shown == count
            ? $"{tracksText} · {total}"
            : $"{shown} из {count} · {total}";
    }

    private static string NoteCountWord(int count)
    {
        var mod10 = count % 10;
        var mod100 = count % 100;
        if (mod10 == 1 && mod100 != 11)
        {
            return "заметка";
        }
        if (mod10 is 2 or 3 or 4 && mod100 is not (12 or 13 or 14))
        {
            return "заметки";
        }
        return "заметок";
    }

    private static string TrackCountWord(int count)
    {
        var mod10 = count % 10;
        var mod100 = count % 100;
        if (mod10 == 1 && mod100 != 11)
        {
            return "трек";
        }
        if (mod10 is 2 or 3 or 4 && mod100 is not (12 or 13 or 14))
        {
            return "трека";
        }
        return "треков";
    }

    private void RefreshVisible()
    {
        VisibleEntries.Clear();
        if (SelectedProject is null)
        {
            return;
        }
        foreach (var entry in SelectedProject.Entries)
        {
            if (CenterSearchText.Length == 0 || entry.DisplayName.Contains(CenterSearchText, StringComparison.OrdinalIgnoreCase))
            {
                VisibleEntries.Add(entry);
            }
        }
        for (var i = 0; i < VisibleEntries.Count; i++)
        {
            var entry = VisibleEntries[i];
            var isTrack = !entry.IsNote;
            entry.ShowTopSeparator = isTrack && i > 0 && VisibleEntries[i - 1].IsNote;
            entry.ShowBottomSeparator = isTrack;
        }
    }

    private int _newProjectCounter;

    public sealed record ProjectImportReport(
        string ProjectName,
        int Added,
        ImmutableArray<string> MissingFiles,
        int PendingTransitions,
        string? Error = null);

    public sealed class ProjectVm(ProjectId id, string name, bool isActive, ProjectSettings? settings = null) : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public ProjectId Id { get; } = id;

        public string Name { get; } = name;

        public ProjectSettings? Settings { get; } = settings;

        public bool IsActive { get; private set; } = isActive;

        public ObservableCollection<EntryVm> Entries { get; } = [];

        public bool HasEntries => Entries.Count > 0;

        public void SetActive(bool value)
        {
            if (IsActive == value)
            {
                return;
            }
            IsActive = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsActive)));
        }
    }

    private static string OneLine(string text) => text.ReplaceLineEndings(" ");

    public sealed record EntryVm(
        EntryId Id,
        TrackId TrackId,
        string DisplayName,
        string FileName,
        string RowText,
        string? Color,
        string? Note,
        ProjectOverrides? Overrides,
        StreamGeometry? Waveform,
        bool IsFaulted,
        string Position,
        TimeSpan Duration,
        bool IsLinked = false,
        bool IsCurrent = false,
        EndAction EffectiveEndAction = EndAction.Advance,
        bool IsNote = false,
        bool IsExpanded = false,
        bool IsEditing = false,
        bool IsRenaming = false,
        string? TrackPath = null)
    {
        public bool RenameTextVisible => !IsNote && !IsRenaming;

        public bool ShowPlayGlyph => IsCurrent || IsLinked;

        public bool ShowPosition => !ShowPlayGlyph;

        public string? TrackTip => IsNote
            ? null
            : string.IsNullOrEmpty(TrackPath) ? DisplayName : $"{DisplayName}\n{TrackPath}";

        private bool _showTopSeparator;

        public event PropertyChangedEventHandler? PropertyChanged;

        public bool ShowTopSeparator
        {
            get => _showTopSeparator;
            set
            {
                if (_showTopSeparator == value)
                {
                    return;
                }
                _showTopSeparator = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowTopSeparator)));
            }
        }

        private bool _showBottomSeparator;

        public bool ShowBottomSeparator
        {
            get => _showBottomSeparator;
            set
            {
                if (_showBottomSeparator == value)
                {
                    return;
                }
                _showBottomSeparator = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowBottomSeparator)));
            }
        }

        public bool NoteCollapsed => IsNote && !IsExpanded && !IsEditing;

        public bool NoteTextVisible => IsNote && !IsEditing;

        public bool NoteExpandedVisible => IsNote && IsExpanded && !IsEditing;

        public bool HasOverrides => Overrides is not null;

        public bool HasNote => !string.IsNullOrEmpty(Note);

        public bool HasEndActionOverride => Overrides?.EndAction is not null;

        public string EndActionBadge => Overrides?.EndAction switch
        {
            EndAction.Pause => "Пауза",
            EndAction.Stop => "Стоп",
            EndAction.Replay => "Повтор",
            EndAction.Advance => "Далее",
            _ => string.Empty,
        };

        public string EndActionTip => HasEndActionOverride ? $"Действие в конце: {EndActionBadge}" : string.Empty;

        public string DurationText => Duration.ToString(@"mm\:ss");

        public IBrush ColorBrush => string.IsNullOrEmpty(Color) ? Brushes.DimGray : new SolidColorBrush(Avalonia.Media.Color.Parse(Color));
    }
}
