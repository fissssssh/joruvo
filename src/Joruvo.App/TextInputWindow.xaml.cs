using System.Windows;
using System.Windows.Input;
using Joruvo.App.Interop;

namespace Joruvo.App;

/// <summary>Small dialog for sending arbitrary (including IME/non-ASCII) text to the device clipboard.</summary>
public partial class TextInputWindow : Window
{
    public TextInputWindow()
    {
        InitializeComponent();
    }

    public string TextValue => InputBox.Text;

    public bool PasteAfterSend => PasteToggle.IsChecked == true;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowTheme.Apply(this);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        InputBox.Focus();
    }

    private void OnSendClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(InputBox.Text))
        {
            HintText.Text = "请先输入要发送的文本。";
            return;
        }

        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            OnSendClick(sender, e);
            e.Handled = true;
        }
    }
}
