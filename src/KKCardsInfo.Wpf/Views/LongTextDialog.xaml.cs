using System.Windows;
using System.Windows.Media;
using KKCardsInfo.Wpf.Services;

namespace KKCardsInfo.Wpf.Views;

public partial class LongTextDialog : Window
{
    public LongTextDialog(string title, string heading, string message, bool isError)
    {
        InitializeComponent();
        Title = title;
        HeadingText.Text = heading;
        BodyTextBox.Text = message;
        if (isError)
            HeadingText.Foreground = (Brush)FindResource("DangerBrush");
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(BodyTextBox.Text);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not copy text to clipboard", ex);
        }
    }

    private void WrapCheck_Changed(object sender, RoutedEventArgs e)
    {
        BodyTextBox.TextWrapping = WrapCheck.IsChecked == true
            ? TextWrapping.Wrap
            : TextWrapping.NoWrap;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
