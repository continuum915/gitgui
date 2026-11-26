using Avalonia;
using Avalonia.Headless;
using Avalonia.Logging;
using GitGui.UiTests.Support;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace GitGui.UiTests.Support;

/// <summary>The real App (styles, resources) on the headless platform with Skia, so frames are actually rendered.</summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        Logger.Sink = BindingErrors.Sink;
        return AppBuilder.Configure<GitGui.App.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont();
    }
}
