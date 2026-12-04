using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using WhisperDesk.App.ViewModels;
using WhisperDesk.Audio.Models;
using WhisperDesk.Core.Models;

namespace WhisperDesk.Tests;

/// <summary>
/// The device row only exists while a recording runs, so the startup smoke test never realises it, and
/// a bad resource key inside it would surface as a XamlParseException the first time anyone records.
/// This builds the template for real, headless, with the real theme and control dictionaries.
/// </summary>
public sealed class LiveSourceTemplateTests
{
    private static readonly string[] Themes = ["Light.xaml", "Dark.xaml"];

    [Fact]
    public void LiveSourceDeviceRow_Instantiates_AgainstBothThemes()
    {
        RunOnSta(() =>
        {
            foreach (var theme in Themes)
            {
                var resources = LoadResources(theme);
                var template = Assert.IsType<DataTemplate>(resources["LiveSourceDeviceRow"]);

                var viewModel = new LiveSourceViewModel(
                    RecordingSourceKind.Microphone,
                    new NoOpAudioDeviceService(),
                    new NoOpRecordingService(),
                    NullLogger.Instance);
                viewModel.Update(new SourceDeviceStatus("mic-1", "Headset", CanSwitch: true, Disconnected: false), recording: true);

                var presenter = new ContentPresenter { Content = viewModel, ContentTemplate = template, Resources = resources };
                presenter.Measure(new Size(600, 400));
                presenter.Arrange(new Rect(0, 0, 600, 400));
                presenter.UpdateLayout();

                Assert.True(presenter.ActualHeight > 0, $"the device row did not lay out under {theme}");
            }
        });
    }

    private static ResourceDictionary LoadResources(string themeFile)
    {
        var themes = Path.Combine(RepositoryPaths.Root, "src", "WhisperDesk.App", "Themes");
        // The window's own resources (converters, the Card style, the row template), lifted out of
        // MainWindow.xaml into a standalone dictionary so the real definitions are what is tested.
        var window = XDocument.Load(Path.Combine(RepositoryPaths.Root, "src", "WhisperDesk.App", "Views", "MainWindow.xaml"));
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var windowResources = window.Root!.Element(presentation + "Window.Resources")!;

        // The theme and control dictionaries are merged in by file URI so the window's own StaticResource
        // references (the PrimaryButton style) resolve while it is parsed, as they do through Application.
        var merged = new XElement(
            presentation + "ResourceDictionary.MergedDictionaries",
            new XElement(presentation + "ResourceDictionary", new XAttribute("Source", new Uri(Path.Combine(themes, themeFile)).AbsoluteUri)),
            new XElement(presentation + "ResourceDictionary", new XAttribute("Source", new Uri(Path.Combine(themes, "Controls.xaml")).AbsoluteUri)));
        var dictionary = new XElement(presentation + "ResourceDictionary", merged, windowResources.Nodes());
        foreach (var attribute in window.Root.Attributes().Where(attribute => attribute.IsNamespaceDeclaration))
        {
            dictionary.SetAttributeValue(attribute.Name, attribute.Value);
        }

        var xaml = dictionary.ToString().Replace(
            "clr-namespace:WhisperDesk.App.Converters",
            "clr-namespace:WhisperDesk.App.Converters;assembly=WhisperDesk.App",
            StringComparison.Ordinal);
        return (ResourceDictionary)XamlReader.Parse(xaml);
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
