using System.Windows;
using System.Windows.Threading;

namespace Yreader.App.Windows;

public partial class StatusToastWindow : Window
{
    public StatusToastWindow(string message)
    {
        InitializeComponent();
        MessageText.Text = message;
        Loaded += (_, _) =>
        {
            Left = SystemParameters.WorkArea.Right - ActualWidth - 24;
            Top = SystemParameters.WorkArea.Bottom - ActualHeight - 24;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                Close();
            };
            timer.Start();
        };
    }
}
