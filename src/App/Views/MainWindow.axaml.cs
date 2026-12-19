using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using App.Services;
using System;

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
            try
            {
                string username = UsernameBox.Text?.Trim() ?? "";
                string password = PasswordBox.Text ?? "";

                var user = _authService.Authenticate(username, password);

                if (user != null)
                {
                    if (user.Role == "Teacher")
                    {
                        Console.WriteLine(">>> TeacherView yükleniyor...");
                        Content = new TeacherView(user);
                    }
                    else if (user.Role == "Student")
                    {
                        Console.WriteLine(">>> StudentView yükleniyor...");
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
            catch (Exception ex)
            {
                Console.WriteLine(">>> GİRİŞ SONRASI PATLAMA: " + ex);
                StatusMessage.Foreground = Brushes.Red;
                StatusMessage.Text = "Hata: " + ex.Message;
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
