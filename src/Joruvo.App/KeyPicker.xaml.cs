using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Joruvo.App;

/// <summary>
/// Editable key-name box with a dropdown list of selectable keys (M6.10).
/// <para>
/// The editor previously used plain <see cref="TextBox"/> controls for triggers/BoostKey/directions,
/// which meant users had to know canonical names such as <c>MouseLeft</c> or <c>LeftShift</c> by heart.
/// This control keeps the free-form text box (so multi-key triggers and <c>VK:0x..</c> still work) and
/// adds the dropdown plus the list in <see cref="KeyCatalog"/>. Recording stays in the owning editor,
/// which places its own “录制” button next to this control.
/// </para>
/// </summary>
public partial class KeyPicker : UserControl
{
    private string _filter = "all";
    private DateTime _popupClosedAt = DateTime.MinValue;

    public KeyPicker()
    {
        InitializeComponent();
        ApplyFilter();

        // Key names are canonical ASCII (KeyW/MouseLeft/LeftShift). Never let an IME compose over
        // them — Name/Comment boxes stay fully editable for Chinese labels.
        InputMethod.SetIsInputMethodEnabled(this, false);
        InputMethod.SetIsInputMethodEnabled(Editor, false);
    }

    /// <summary>Raised whenever the editable text changes (typing, dropdown pick, programmatic set).</summary>
    public event TextChangedEventHandler? TextChanged;

    /// <summary><c>all</c> = keyboard + mouse; <c>keyboard</c> = keyboard only (BoostKey/directions).</summary>
    public string Filter
    {
        get => _filter;
        set
        {
            _filter = string.IsNullOrWhiteSpace(value) ? "all" : value;
            ApplyFilter();
        }
    }

    /// <summary>Current key text (canonical key name or a comma-separated trigger list).</summary>
    public string Text
    {
        get => Editor.Text;
        set
        {
            var text = value ?? string.Empty;
            if (string.Equals(Editor.Text, text, StringComparison.Ordinal))
            {
                return;
            }

            Editor.Text = text;
            Editor.CaretIndex = text.Length;
        }
    }

    public int CaretIndex
    {
        get => Editor.CaretIndex;
        set => Editor.CaretIndex = value;
    }

    public bool IsDropDownOpen => ListPopup.IsOpen;

    /// <summary>Focuses the inner text box (the record button redirects recording here).</summary>
    public void FocusEditor()
    {
        Editor.Focus();
        Editor.CaretIndex = Editor.Text.Length;
    }

    /// <summary>Selects the whole key text (used when recording starts).</summary>
    public void SelectAll() => Editor.SelectAll();

    /// <summary>Closes the dropdown if it is open (used when a modal dialog/popup opens).</summary>
    public void CloseDropDown()
    {
        if (ListPopup.IsOpen)
        {
            ListPopup.IsOpen = false;
        }
    }

    private IReadOnlyList<KeyCatalogEntry> Entries =>
        string.Equals(_filter, "keyboard", StringComparison.OrdinalIgnoreCase)
            ? KeyCatalog.Keyboard
            : KeyCatalog.All;

    private void ApplyFilter()
    {
        if (KeyList is null)
        {
            return;
        }

        var view = new ListCollectionView(Entries.ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(KeyCatalogEntry.Group)));
        KeyList.ItemsSource = view;
    }

    private void OnEditorTextChanged(object sender, TextChangedEventArgs e)
    {
        TextChanged?.Invoke(this, e);
    }

    private void OnDropClick(object sender, RoutedEventArgs e)
    {
        ToggleDropDown();
    }

    private void OnEditorPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && ListPopup.IsOpen)
        {
            ListPopup.IsOpen = false;
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Down && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            OpenDropDown();
            e.Handled = true;
        }
    }

    private void ToggleDropDown()
    {
        if (ListPopup.IsOpen)
        {
            ListPopup.IsOpen = false;
            return;
        }

        OpenDropDown();
    }

    private void OpenDropDown()
    {
        // StaysOpen=false closes the popup on the same click that would toggle it back open; ignore
        // that immediate reopen so clicking the arrow twice actually closes the list.
        if (DateTime.UtcNow - _popupClosedAt < TimeSpan.FromMilliseconds(220))
        {
            return;
        }

        KeyList.SelectedItem = Entries.FirstOrDefault(entry =>
            KeyCatalog.SameKey(entry.Name, Editor.Text));
        ListPopup.IsOpen = true;
        ScrollToCurrentKey();

        Dispatcher.BeginInvoke(
            new Action(() =>
            {
                if (ListPopup.IsOpen)
                {
                    KeyList.Focus();
                }
            }),
            DispatcherPriority.Input);
    }

    private void ScrollToCurrentKey()
    {
        var text = Editor.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var match = Entries.FirstOrDefault(entry => KeyCatalog.SameKey(entry.Name, text));
        if (match is null)
        {
            return;
        }

        Dispatcher.BeginInvoke(
            new Action(() =>
            {
                if (ListPopup.IsOpen)
                {
                    KeyList.ScrollIntoView(match);
                }
            }),
            DispatcherPriority.Loaded);
    }

    private void OnKeyListPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source ||
            FindAncestor<ListBoxItem>(source) is not { } item ||
            item.DataContext is not KeyCatalogEntry entry)
        {
            return;
        }

        // Accept on mouse down so the list closes immediately (a click on a scrollbar/group header
        // is not a ListBoxItem and keeps the list open).
        Commit(entry);
        e.Handled = true;
    }

    private void OnKeyListPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space)
        {
            if (KeyList.SelectedItem is KeyCatalogEntry entry)
            {
                Commit(entry);
                e.Handled = true;
            }

            return;
        }

        if (e.Key == Key.Escape)
        {
            ListPopup.IsOpen = false;
            Editor.Focus();
            e.Handled = true;
        }
    }

    private void Commit(KeyCatalogEntry entry)
    {
        ListPopup.IsOpen = false;

        Text = entry.Name;
        Editor.Focus();
        Editor.CaretIndex = Editor.Text.Length;
    }

    private void OnPopupClosed(object? sender, EventArgs e)
    {
        _popupClosedAt = DateTime.UtcNow;
    }

    private static T? FindAncestor<T>(DependencyObject source)
        where T : DependencyObject
    {
        for (var current = source; current is not null; current = ParentOf(current))
        {
            if (current is T match)
            {
                return match;
            }
        }

        return null;
    }

    private static DependencyObject? ParentOf(DependencyObject current) =>
        current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
}
