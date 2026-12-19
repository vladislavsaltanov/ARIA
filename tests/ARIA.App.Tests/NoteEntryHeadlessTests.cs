namespace Aria.App.Tests;

using Aria.App.ViewModels;
using Aria.App.Views;
using Aria.Core.Commands;
using Aria.Core.Model;
using Aria.Core.Runtime;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

[Collection("headless")]
public sealed class NoteEntryHeadlessTests : IDisposable
{
    private static readonly Track TestTrack = new(
        TrackId.New(), "/audio/note.flac", "note", TimeSpan.FromMinutes(3), new TrackDefaults());

    private readonly HeadlessUnitTestSession _session = HeadlessUnitTestSession.StartNew(typeof(App));

    public void Dispose() => _session.Dispose();

    [Fact]
    public async Task NoteRow_TogglesBodyAndEditor()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            var note = new ProjectEntry(EntryId.New(), new NoteContent("первая строка\nвторая строка"));
            var project = new Project(ProjectId.New(), "Main", [new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id)), note]);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));
            using var vm = new ProjectsViewModel(bus, () => [TestTrack]);
            var center = new ProjectCenter { DataContext = vm };
            var window = new Window { Content = center, Width = 1200, Height = 800 };
            window.Show();
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();

            Assert.False(Find<Border>(center, 1, "NoteBody")?.IsVisible ?? false);
            Assert.True(Find<TextBox>(center, 1, "NoteEditor") is not { IsVisible: true });

            vm.ToggleNoteExpanded(vm.Projects[0].Entries[1]);
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();
            var body = Find<Border>(center, 1, "NoteBody");
            Assert.NotNull(body);
            Assert.True(body.IsVisible);
            var text = body.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault();
            Assert.NotNull(text);
            Assert.Equal("первая строка\nвторая строка", text.Text);

            vm.BeginNoteEdit(vm.Projects[0].Entries[1]);
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();
            var editor = Find<TextBox>(center, 1, "NoteEditor");
            Assert.NotNull(editor);
            Assert.True(editor.IsVisible);
            Assert.Equal("первая строка\nвторая строка", editor.Text);

            editor.Text = "новый текст";
            Assert.Equal("новый текст", vm.NoteDraft);
            vm.CommitNoteEdit();
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();

            var saved = Assert.IsType<NoteContent>(bus.Snapshot().Show.Projects[0].Entries[1].Content);
            Assert.Equal("новый текст", saved.Text);
            Assert.False(vm.Projects[0].Entries[1].IsEditing);
            var item = center.EntryListBox.ContainerFromIndex(1) as ListBoxItem;
            Assert.NotNull(item);
            Assert.Null(item.FocusAdorner);
            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NoteRow_DividerTextAndBody_AreCentered_WithEqualRules()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            var note = new ProjectEntry(EntryId.New(), new NoteContent("Ремарка посреди строки"));
            var project = new Project(ProjectId.New(), "Main", [note]);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));
            using var vm = new ProjectsViewModel(bus, () => [TestTrack]);
            var center = new ProjectCenter { DataContext = vm };
            var window = new Window { Content = center, Width = 1000, Height = 700 };
            window.Show();
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();

            var row = RowOf(center, 0);
            var left = Find<Border>(center, 0, "NoteRuleLeft")!;
            var right = Find<Border>(center, 0, "NoteRuleRight")!;
            var text = Find<TextBlock>(center, 0, "NoteDividerText")!;
            Assert.True(left.Bounds.Width > 20);
            Assert.Equal(left.Bounds.Width, right.Bounds.Width, 3);
            Assert.Equal(left.Bounds.Height, right.Bounds.Height, 3);

            var rowCenter = CenterX(row, center);
            Assert.Equal(rowCenter, CenterX(text, center), 1.0);
            Assert.Equal(rowCenter, (CenterX(left, center) + CenterX(right, center)) / 2, 1.0);

            vm.ToggleNoteExpanded(vm.Projects[0].Entries[0]);
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();
            var body = Find<Border>(center, 0, "NoteBody")!;
            Assert.True(body.IsVisible);
            Assert.Equal(rowCenter, CenterX(body, center), 1.0);
            Assert.True(body.Bounds.Width <= 560.5);

            vm.BeginNoteEdit(vm.Projects[0].Entries[0]);
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();
            var editor = Find<TextBox>(center, 0, "NoteEditor")!;
            Assert.True(editor.IsVisible);
            Assert.Equal(rowCenter, CenterX(editor, center), 1.0);
            Assert.True(editor.Bounds.Width <= 600.5);
            Assert.True(editor.Bounds.Width <= row.Bounds.Width + 0.5);
            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NoteRow_LongTextInNarrowCenter_WrapsInsideDivider()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            var title = string.Join(" ", Enumerable.Repeat("очень длинная ремарка для проверки переноса", 12));
            var note = new ProjectEntry(EntryId.New(), new NoteContent(title));
            var project = new Project(ProjectId.New(), "Main", [note]);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));
            using var vm = new ProjectsViewModel(bus, () => [TestTrack]);
            var center = new ProjectCenter { DataContext = vm };
            var window = new Window { Content = center, Width = 540, Height = 400 };
            window.Show();
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();

            var divider = Find<Grid>(center, 0, "NoteDivider")!;
            var text = Find<TextBlock>(center, 0, "NoteDividerText")!;
            Assert.Equal(TextWrapping.Wrap, text.TextWrapping);
            Assert.Equal(TextTrimming.None, text.TextTrimming);
            var maxWidth = Math.Max(120.0, divider.Bounds.Width - 100.0);
            Assert.True(text.Bounds.Width <= maxWidth, $"text width {text.Bounds.Width:F1} > {maxWidth:F1}");
            Assert.True(text.Bounds.Height > 60, $"expected wrapped note to grow, height {text.Bounds.Height:F1}");
            Assert.Equal(CenterX(divider, center), CenterX(text, center), 1.0);
            Assert.Equal(TextAlignment.Center, text.TextAlignment);
            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NoteRow_NarrowCenter_TextIsNotClipped()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            var title = "моя дорогая 11:20 - 11:25";
            var note = new ProjectEntry(EntryId.New(), new NoteContent(title));
            var project = new Project(ProjectId.New(), "Main", [note]);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));
            using var vm = new ProjectsViewModel(bus, () => [TestTrack]);
            var center = new ProjectCenter { DataContext = vm };
            var window = new Window { Content = center, Width = 540, Height = 400 };
            window.Show();
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();

            var text = Find<TextBlock>(center, 0, "NoteDividerText")!;
            var probe = new TextBlock { Text = title, FontFamily = text.FontFamily, FontSize = text.FontSize, FontStyle = text.FontStyle };
            probe.Measure(Size.Infinity);
            Assert.True(text.Bounds.Width >= probe.DesiredSize.Width - 0.5,
                $"note text clipped: bounds={text.Bounds.Width:F1} desired={probe.DesiredSize.Width:F1}");
            Assert.Equal(CenterX(RowOf(center, 0), center), CenterX(text, center), 1.0);
            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NoteMenuButton_AlignsWithTrackMenuButton()
    {
        await _session.Dispatch(() =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            var project = new Project(ProjectId.New(), "Main", [new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id)), new ProjectEntry(EntryId.New(), new NoteContent("ремарка"))]);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));
            using var vm = new ProjectsViewModel(bus, () => [TestTrack]);
            var center = new ProjectCenter { DataContext = vm };
            var window = new Window { Content = center, Width = 1200, Height = 800 };
            window.Show();
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();

            var trackMore = MenuButton(center, 0, "rowMore")!;
            var noteMore = MenuButton(center, 1, "noteMore")!;
            var trackPoint = trackMore.TranslatePoint(new Point(trackMore.Bounds.Width, 0), window)!.Value.X;
            var notePoint = noteMore.TranslatePoint(new Point(noteMore.Bounds.Width, 0), window)!.Value.X;
            Assert.Equal(trackPoint, notePoint, 0.5);
            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    private static Button? MenuButton(ProjectCenter center, int index, string cls) =>
        (center.EntryListBox.ContainerFromIndex(index) as Control)?
            .GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(button => button.Classes.Contains(cls));

    private static double CenterX(Control control, Visual root) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, 0), root)!.Value.X;

    private static T? Find<T>(ProjectCenter center, int index, string name) where T : Control =>
        (center.EntryListBox.ContainerFromIndex(index) as Control)?
            .GetVisualDescendants()
            .OfType<T>()
            .FirstOrDefault(control => control.Name == name);

    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    [Fact]
    public async Task Rows_PaintOnlyThemselves_NotTheContainer()
    {
        await _session.Dispatch(async () =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            var project = new Project(ProjectId.New(), "Main", [new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id)), new ProjectEntry(EntryId.New(), new NoteContent("ремарка"))]);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));
            using var vm = new ProjectsViewModel(bus, () => [TestTrack]);
            var center = new ProjectCenter { DataContext = vm };
            var window = new Window { Content = center, Width = 1200, Height = 800 };
            window.Show();
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();

            var item = Assert.IsType<ListBoxItem>(center.EntryListBox.ContainerFromIndex(0));
            var presenter = Assert.Single(item.GetVisualDescendants().OfType<ContentPresenter>(), p => p.Name == "PART_ContentPresenter" && p.Parent is ListBoxItem);
            Assert.Equal(Colors.Transparent, ColorOf(presenter.Background));

            center.EntryListBox.SelectedItem = null;
            var point = item.TranslatePoint(new Point(60, 22), window);
            Assert.NotNull(point);
            window.MouseMove(point.Value);
            await Task.Delay(300);
            window.UpdateLayout();

            var row = item.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("plRow"));
            Assert.Equal(Color.Parse("#FF131415"), ColorOf(row.Background));
            Assert.Equal(Colors.Transparent, ColorOf(presenter.Background));

            center.EntryListBox.SelectedItem = vm.Projects[0].Entries[0];
            await Task.Delay(300);
            window.UpdateLayout();

            Assert.Contains("selected", row.Classes);
            Assert.Equal(Color.Parse("#FF18191A"), ColorOf(row.Background));
            Assert.Equal(Colors.Transparent, ColorOf(presenter.Background));

            center.EntryListBox.SelectedItem = null;
            await Task.Delay(300);
            window.UpdateLayout();

            Assert.DoesNotContain("selected", row.Classes);
            Assert.Equal(Color.Parse("#FF131415"), ColorOf(row.Background));
            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SelectingAnotherRow_ClearsPreviousRowInstantly()
    {
        await _session.Dispatch(async () =>
        {
            using var bus = new CommandBus(new ShowController(new StubEngine()), BusMode.Inline);
            var project = new Project(ProjectId.New(), "Main",
            [
                new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id)),
                new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id)),
                new ProjectEntry(EntryId.New(), new TrackContent(TestTrack.Id))
            ]);
            bus.Submit(new ClientId("setup"), 1, new LoadShow([TestTrack], [project], project.Id));
            using var vm = new ProjectsViewModel(bus, () => [TestTrack]);
            var center = new ProjectCenter { DataContext = vm };
            var window = new Window { Content = center, Width = 1200, Height = 800 };
            window.Show();
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();

            Click(window, center, 0);
            await Task.Delay(300);
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();
            var previous = RowOf(center, 0);
            Assert.Equal(Color.Parse("#FF18191A"), ColorOf(previous.Background));

            Click(window, center, 1);
            Assert.Equal(Colors.Transparent, ColorOf(previous.Background));
            await Task.Delay(20);
            Assert.Equal(Colors.Transparent, ColorOf(previous.Background));
            await Task.Delay(300);
            window.UpdateLayout();
            center.EntryListBox.UpdateLayout();
            Assert.Equal(Color.Parse("#FF18191A"), ColorOf(RowOf(center, 1).Background));
            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    private static void Click(Window window, ProjectCenter center, int index)
    {
        var item = (Visual)center.EntryListBox.ContainerFromIndex(index)!;
        var point = item.TranslatePoint(new Point(60, 22), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
    }

    private static Border RowOf(ProjectCenter center, int index) =>
        (center.EntryListBox.ContainerFromIndex(index) as Control)?
            .GetVisualDescendants()
            .OfType<Border>()
            .First(border => border.Classes.Contains("plRow"))!;
}
