namespace Aria.App.ViewModels;

using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Threading;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;
using Aria.Core.State;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public sealed partial class QueueViewModel : ObservableObject, IDisposable
{
    private readonly ICommandBus _bus;
    private readonly ClientId _client = new("desktop-queue");
    private readonly IDisposable _subscription;
    private readonly SynchronizationContext? _sync;
    private long _seq;

    [ObservableProperty]
    private QueueItemVm? selected;

    [ObservableProperty]
    private bool isEmpty = true;

    public ObservableCollection<QueueItemVm> Items { get; } = [];

    private readonly Func<ImmutableArray<Track>>? _trackSource;

    public QueueViewModel(ICommandBus bus, SynchronizationContext? sync = null, Func<ImmutableArray<Track>>? trackSource = null)
    {
        _bus = bus;
        _sync = sync;
        _trackSource = trackSource;
        _subscription = bus.Subscribe(Apply);
        var snapshot = bus.Snapshot();
        Rebuild(snapshot.Queue.Items, snapshot.Transport.Current);
    }

    [RelayCommand]
    private void ClearQueue() => Submit(new ClearQueue());

    [RelayCommand]
    private void RemoveSelected()
    {
        if (Selected is not { } item)
        {
            return;
        }
        RemoveItem(item);
    }

    public void PlayItem(QueueItemVm item)
    {
        if (item.EntryId is { } entry)
        {
            Submit(new JumpTo(entry));
            return;
        }
        var index = Items.IndexOf(item);
        if (index < 0)
        {
            return;
        }
        if (index > 0)
        {
            Submit(new MoveQueueItem(index, 0));
        }
        Submit(new Next());
    }

    public void RemoveItem(QueueItemVm item)
    {
        var index = Items.IndexOf(item);
        if (index >= 0)
        {
            Submit(new RemoveFromQueue(index));
        }
    }

    public void MoveItem(int from, int to)
    {
        if (from < 0 || from >= Items.Count || to < 0 || to >= Items.Count)
        {
            return;
        }
        Submit(new MoveQueueItem(from, to));
    }

    public void FocusPlaying()
    {
        var current = Items.FirstOrDefault(item => item.IsCurrent);
        if (current is not null)
        {
            Selected = current;
        }
    }

    public void Dispose() => _subscription.Dispose();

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

    private void Submit(Command command) => _bus.Submit(_client, Interlocked.Increment(ref _seq), command);

    private void Apply(StateEvent e)
    {
        Post(() => ApplyOnUi(e));
    }

    private void ApplyOnUi(StateEvent e)
    {
        switch (e)
        {
            case QueueDelta delta:
                Rebuild(delta.State.Items, null);
                break;
            case TransportDelta delta:
                MarkCurrent(delta.State.Current);
                break;
        }
    }

    private void Rebuild(ImmutableArray<QueueItem> items, DeckContent? current)
    {
        var selectedId = Selected?.Id;
        var tracks = _trackSource?.Invoke();
        Items.Clear();
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var isCurrent = current is { } deck && item.EntryId is { } entryId && deck.EntryId == entryId;
            var duration = tracks is { } source
                ? source.FirstOrDefault(track => track.Id == item.TrackId)?.Duration ?? TimeSpan.Zero
                : TimeSpan.Zero;
            Items.Add(new QueueItemVm(
                item.EntryId?.Value ?? item.TrackId.Value,
                item.DisplayName,
                isCurrent,
                item.EntryId,
                (i + 1).ToString("00"),
                FormatDuration(duration),
                i == 0 && !isCurrent));
        }
        Selected = Items.FirstOrDefault(i => i.Id == selectedId);
        IsEmpty = Items.Count == 0;
    }

    private void MarkCurrent(DeckContent? current)
    {
        foreach (var item in Items)
        {
            item.IsCurrent = current is { } deck && deck.EntryId is { } entryId && item.RowKey == entryId.Value;
        }
    }

    private static string FormatDuration(TimeSpan duration) =>
        duration >= TimeSpan.FromHours(1)
            ? $"{(int)duration.TotalHours}:{duration.Minutes:00}:{duration.Seconds:00}"
            : $"{(int)duration.TotalMinutes:00}:{duration.Seconds:00}";

    public sealed class QueueItemVm : System.ComponentModel.INotifyPropertyChanged
    {
        private bool _isCurrent;

        public QueueItemVm(Guid id, string displayName, bool isCurrent, EntryId? entryId = null, string numberText = "", string durationText = "", bool isNext = false)
        {
            Id = id;
            DisplayName = displayName;
            _isCurrent = isCurrent;
            EntryId = entryId;
            NumberText = numberText;
            DurationText = durationText;
            IsNext = isNext;
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        public Guid Id { get; }

        public EntryId? EntryId { get; }

        public string DisplayName { get; }

        public string NumberText { get; }

        public string DurationText { get; }

        public bool IsNext { get; }

        public string SubLabel => IsCurrent ? "ИГРАЕТ" : IsNext ? "СЛЕДУЮЩИЙ" : "В ОЧЕРЕДИ";

        public bool IsCurrent
        {
            get => _isCurrent;
            set
            {
                if (_isCurrent == value)
                {
                    return;
                }
                _isCurrent = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsCurrent)));
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(SubLabel)));
            }
        }

        public Guid RowKey => Id;
    }
}
