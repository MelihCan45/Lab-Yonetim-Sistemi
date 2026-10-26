
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace App.Views
{
    public partial class StudentView : UserControl
    {
        public StudentView()
        {
            InitializeComponent();
        }

        private void OnLogoutClick(object? sender, RoutedEventArgs e)
        {
            if (TopLevel.GetTopLevel(this) is MainWindow mainWindow)
            {
                mainWindow.ShowLogin();
            }
        }
    }
}
