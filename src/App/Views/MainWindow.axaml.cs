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
                // Giriş Başarılı ise yeşil renkle yaz
                StatusMessage.Foreground = Brushes.Green;
                StatusMessage.Text = $"Giriş Başarılı! Hoş Geldin {user.FullName} ({user.Role})";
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