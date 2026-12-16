using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;

namespace TreesizeKeeper.Dialogs
{
    public partial class AboutWindow : Window
    {
        public AboutWindow()
        {
            InitializeComponent();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Link_RequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            try
            {
                if (e.Uri != null)
                {
                    Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
                }
            }
            catch
            {
                // Opening the default mail client / browser is best-effort; never crash the dialog.
            }
            e.Handled = true;
        }
    }
}
