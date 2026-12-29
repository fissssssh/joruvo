using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Joruvo.App.Tests;

public sealed class ControlBarEventFilterTests
{
    [Fact]
    public void IsWithin_FindsPopupContentThroughLogicalParents()
    {
        RunOnSta(() =>
        {
            var content = new StackPanel();
            var button = new Button();
            content.Children.Add(button);
            var popup = new Popup { Child = content };
            var card = new Border { Child = popup };

            Assert.True(ControlBarEventFilter.IsWithin(card, button));
            Assert.True(ControlBarEventFilter.IsWithin(card, popup));
            Assert.False(ControlBarEventFilter.IsWithin(card, new Button()));

            // A real hit test returns the control-template border, which has no logical parent.
            button.ApplyTemplate();
            var templateChild = System.Windows.Media.VisualTreeHelper.GetChild(button, 0);
            Assert.True(ControlBarEventFilter.IsWithin(card, templateChild));
        });
    }

    [Fact]
    public void DockItemCount_ReservesMoreButtonAndAvoidsTrailingDividers()
    {
        RunOnSta(() =>
        {
            System.Windows.FrameworkElement[] items =
                [new Button(), new Button(), new Border(), new Button(), new Button()];
            Assert.Equal(0, MainWindow.DockItemCount(items, 79));
            Assert.Equal(1, MainWindow.DockItemCount(items, 80));
            Assert.Equal(2, MainWindow.DockItemCount(items, 172));
            Assert.Equal(5, MainWindow.DockItemCount(items, 173));
        });
    }

    [Fact]
    public void DeviceBar_DefaultsToVisibleAndRemembersHiddenPreference()
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}")!;
        Assert.True(settings.ShowDeviceBar);
        settings.ShowDeviceBar = false;
        var json = System.Text.Json.JsonSerializer.Serialize(settings);
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json)!.ShowDeviceBar);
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
