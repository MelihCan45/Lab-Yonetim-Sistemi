using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using App.Services;

namespace App.Views
{
    public partial class MainWindow : Window
    {
        private readonly AuthService _authService;

        public MainWindow()
        {
            InitializeComponent();
            _authService = new AuthService();
        }

        private void OnLoginClick(object? sender, RoutedEventArgs e)
        {
            string username = UsernameBox.Text ?? "";
            string password = PasswordBox.Text ?? "";

            var user = _authService.Authenticate(username, password);

            if (user != null)
            {
                // Rolüne göre dinamik panel geçişi
                if (user.Role == "Teacher")
                {
                    this.Content = new TeacherView();
                }
                else if (user.Role == "Student")
                {
                    this.Content = new StudentView();
                }
            }
            else
            {
                // Hatalı ise kırmızı renkle yaz
                StatusMessage.Foreground = Brushes.Red;
                StatusMessage.Text = "Hatalı kullanıcı adı veya şifre!";
            }
        }
    }
}