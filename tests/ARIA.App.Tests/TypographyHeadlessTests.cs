namespace Aria.App.Tests;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;

[Collection("headless")]
public sealed class TypographyHeadlessTests
{
    private readonly HeadlessUnitTestSession _session;

    public TypographyHeadlessTests(HeadlessSessionFixture fixture)
    {
        _session = fixture.Session;
    }

    [Fact]
    public async Task App_Applies_IbmPlex_Sans_To_Text()
    {
        await _session.Dispatch(() =>
        {
            var text = new TextBlock { Text = "Привет 01:23" };
            var window = new Window { Content = text, Width = 400, Height = 200 };
            window.Show();
            window.UpdateLayout();

            Assert.Equal("IBM Plex Sans", text.FontFamily.Name);
            Assert.True(FontManager.Current.TryGetGlyphTypeface(new Typeface(text.FontFamily), out _));

            window.Close();
            return 0;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task App_Provides_IbmPlex_Mono_Resource()
    {
        await _session.Dispatch(() =>
        {
            var mono = Assert.IsType<FontFamily>(Application.Current!.FindResource("MonoFont"));
            var text = new TextBlock { Text = "00:12:04", FontFamily = mono };
            var window = new Window { Content = text, Width = 400, Height = 200 };
            window.Show();
            window.UpdateLayout();

            Assert.Equal("IBM Plex Mono", text.FontFamily.Name);
            Assert.True(FontManager.Current.TryGetGlyphTypeface(new Typeface(text.FontFamily), out _));

            window.Close();
            return 0;
        }, CancellationToken.None);
    }
}
