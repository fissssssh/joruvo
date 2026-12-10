using System.IO.Packaging;
using System.Windows;
using System.Windows.Controls;

namespace Joruvo.App.Tests;

public sealed class ProgressBarStyleTests
{
    [Fact]
    public void DeterminateProgressBar_SizesIndicatorFromValue()
    {
        RunOnSta(() =>
        {
            var resources = LoadFluentResources();
            var style = Assert.IsType<Style>(resources[typeof(ProgressBar)]);
            var bar = new ProgressBar
            {
                Style = style,
                Width = 200,
                Minimum = 0,
                Maximum = 1,
                Value = 0,
            };

            Layout(bar);

            // ProgressBar sizes PART_Indicator from PART_Track; a template without the track part
            // leaves the indicator at zero width and the bar never moves.
            var track = Assert.IsAssignableFrom<FrameworkElement>(bar.Template.FindName("PART_Track", bar));
            var indicator = Assert.IsAssignableFrom<FrameworkElement>(bar.Template.FindName("PART_Indicator", bar));
            Assert.Equal(200, track.ActualWidth, 1);
            Assert.Equal(0, indicator.Width, 1);

            bar.Value = 0.5;
            Layout(bar);
            Assert.Equal(track.ActualWidth / 2, indicator.Width, 1);

            bar.Value = 1;
            Layout(bar);
            Assert.Equal(track.ActualWidth, indicator.Width, 1);
        });
    }

    private static void Layout(ProgressBar bar)
    {
        bar.ApplyTemplate();
        bar.Measure(new Size(bar.Width, bar.Height));
        bar.Arrange(new Rect(0, 0, bar.Width, bar.Height));
        bar.UpdateLayout();
    }

    private static ResourceDictionary LoadFluentResources()
    {
        // Touching Application.Current runs WPF's static initialization that registers pack:// URIs.
        _ = Application.Current;
        _ = PackUriHelper.UriSchemePack;
        return new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/Joruvo;component/Themes/Fluent.xaml", UriKind.Absolute),
        };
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
            catch (Exception ex)
            {
                failure = ex;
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
