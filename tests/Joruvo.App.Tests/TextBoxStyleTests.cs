using System.IO.Packaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Joruvo.App.Tests;

public sealed class TextBoxStyleTests
{
    [Fact]
    public void InputStyle_DoesNotClipSingleLineTextBoxes()
    {
        RunOnSta(() =>
        {
            var resources = LoadFluentResources();
            var inputStyle = Assert.IsType<Style>(resources["Input"]);

            AssertTextVisible(CreateTextBox(inputStyle, height: 38, text: "192.168.1.5:5555"));
            AssertTextVisible(CreateTextBox(
                inputStyle,
                height: 38,
                text: "123456",
                fontSize: 15,
                fontFamily: new FontFamily("Cascadia Mono, Consolas")));
            AssertTextVisible(CreateTextBox(inputStyle, height: 34, text: @"C:\Users\Demo\keymaps"));
            AssertTextVisible(CreateTextBox(inputStyle, height: 28, text: "0.50", padding: new Thickness(8, 3, 8, 3)));
        });
    }

    [Fact]
    public void InputStyle_DoesNotDoubleApplyPaddingToContentHost()
    {
        RunOnSta(() =>
        {
            var resources = LoadFluentResources();
            var inputStyle = Assert.IsType<Style>(resources["Input"]);
            var textBox = CreateTextBox(inputStyle, height: 38, text: "192.168.1.5:5555");

            Layout(textBox, 320, 38);

            var contentHost = Assert.IsType<ScrollViewer>(textBox.Template.FindName("PART_ContentHost", textBox));
            Assert.Equal(new Thickness(0), contentHost.Margin);
            Assert.False(contentHost.Focusable);
        });
    }

    [Fact]
    public void InputStyle_SupportsMultilineTextBox()
    {
        RunOnSta(() =>
        {
            var resources = LoadFluentResources();
            var inputStyle = Assert.IsType<Style>(resources["Input"]);
            var textBox = new TextBox
            {
                Style = inputStyle,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(12, 10, 12, 10),
                MinHeight = 120,
                Text = "第一行\n第二行",
            };

            Layout(textBox, 400, 140);

            var contentHost = Assert.IsType<ScrollViewer>(textBox.Template.FindName("PART_ContentHost", textBox));
            var firstChar = textBox.GetRectFromCharacterIndex(0);
            var secondLineIndex = textBox.Text.IndexOf('\n') + 1;
            var secondLineChar = textBox.GetRectFromCharacterIndex(secondLineIndex);

            Assert.True(contentHost.ViewportHeight >= 100, $"Expected multiline viewport >= 100, got {contentHost.ViewportHeight:F1}");
            Assert.True(firstChar.Height >= textBox.FontSize, $"Expected glyph height >= {textBox.FontSize}, got {firstChar.Height:F1}");
            Assert.True(secondLineChar.Top > firstChar.Top, "Expected second line below first line.");
            Assert.True(secondLineChar.Bottom <= textBox.ActualHeight, "Expected second line within TextBox bounds.");
        });
    }

    private static TextBox CreateTextBox(
        Style style,
        double height,
        string text,
        double? fontSize = null,
        FontFamily? fontFamily = null,
        Thickness? padding = null)
    {
        var textBox = new TextBox
        {
            Style = style,
            Height = height,
            VerticalContentAlignment = VerticalAlignment.Center,
            Text = text,
        };

        if (fontSize is { } size)
        {
            textBox.FontSize = size;
        }

        if (fontFamily is not null)
        {
            textBox.FontFamily = fontFamily;
        }

        if (padding is { } customPadding)
        {
            textBox.Padding = customPadding;
        }

        return textBox;
    }

    private static void AssertTextVisible(TextBox textBox)
    {
        Layout(textBox, 320, textBox.Height);

        var contentHost = Assert.IsType<ScrollViewer>(textBox.Template.FindName("PART_ContentHost", textBox));
        var charRect = textBox.GetRectFromCharacterIndex(0);

        Assert.False(charRect.IsEmpty, "Character rect should not be empty.");
        Assert.True(
            contentHost.ViewportHeight >= charRect.Height - 0.5,
            $"Height={textBox.Height}, FontSize={textBox.FontSize}, Padding={textBox.Padding}: " +
            $"ViewportHeight ({contentHost.ViewportHeight:F1}) < char height ({charRect.Height:F1}).");
        Assert.True(
            charRect.Top >= 0 && charRect.Bottom <= textBox.ActualHeight,
            $"Height={textBox.Height}: char rect [{charRect.Top:F1}..{charRect.Bottom:F1}] outside [0..{textBox.ActualHeight:F1}].");

        var textCenter = (charRect.Top + charRect.Bottom) / 2.0;
        var boxCenter = textBox.ActualHeight / 2.0;
        Assert.True(
            Math.Abs(textCenter - boxCenter) <= 2.0,
            $"Height={textBox.Height}: expected vertically centered text around {boxCenter:F1}, got {textCenter:F1} (rect {charRect.Top:F1}..{charRect.Bottom:F1}).");
    }

    private static void Layout(TextBox textBox, double width, double height)
    {
        textBox.Width = width;
        textBox.ApplyTemplate();
        textBox.Measure(new Size(width, height));
        textBox.Arrange(new Rect(0, 0, width, height));
        textBox.UpdateLayout();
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
