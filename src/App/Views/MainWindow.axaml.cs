
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using App.Services;

namespace App.Views
{
    public partial class MainWindow : Window
    {
        private readonly AuthService _authService;
        private readonly Control? _loginContent;

        public MainWindow()
        {
            InitializeComponent();

            _authService = new AuthService();
            _loginContent = Content as Control;
        }

        private void OnLoginClick(object? sender, RoutedEventArgs e)
        {
            string username = UsernameBox.Text ?? "";
            string password = PasswordBox.Text ?? "";

            var user = _authService.Authenticate(username, password);

            if (user != null)
            {
                if (user.Role == "Teacher")
                {
                    Content = new TeacherView();
                }
                else if (user.Role == "Student")
                {
                    Content = new StudentView(user);
                }
                else
                {
                    StatusMessage.Foreground = Brushes.Red;
                    StatusMessage.Text = "Geçersiz kullanıcı rolü.";
                }
            }
            else
            {
                StatusMessage.Foreground = Brushes.Red;
                StatusMessage.Text = "Hatalı kullanıcı adı veya şifre!";
            }
        }

        private void OnRegisterClick(object? sender, RoutedEventArgs e)
        {
            Content = new RegisterView();
        }

        public void ShowLogin()
        {
            Content = _loginContent;

            UsernameBox.Text = "";
            PasswordBox.Text = "";
            StatusMessage.Text = "";
        }
    }
}
