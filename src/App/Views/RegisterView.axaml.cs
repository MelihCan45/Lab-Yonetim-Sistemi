using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using App.Database;
using App.Services;
using Microsoft.Data.Sqlite;

namespace App.Views
{
    public partial class RegisterView : UserControl
    {
        public RegisterView()
        {
            InitializeComponent();
        }

        private async void OnRegisterClick(object? sender, RoutedEventArgs e)
        {
            string fullName = FullNameBox.Text?.Trim() ?? "";
            string username = UsernameBox.Text?.Trim() ?? "";
            string password = PasswordBox.Text ?? "";

            if (string.IsNullOrWhiteSpace(fullName) ||
                string.IsNullOrWhiteSpace(username) ||
                string.IsNullOrWhiteSpace(password))
            {
                StatusText.Foreground = Avalonia.Media.Brushes.Red;
                StatusText.Text = "Lütfen tüm alanları doldurun.";
                return;
            }

            if (password.Length < 6)
            {
                StatusText.Foreground = Avalonia.Media.Brushes.Red;
                StatusText.Text = "Parola en az 6 karakter olmalıdır.";
                return;
            }

            try
            {
                using var connection = DatabaseHelper.GetConnection();
                using var command = connection.CreateCommand();

                command.CommandText = @"
                    INSERT INTO Users (Username, Password, Role, FullName)
                    VALUES ($username, $password, 'Student', $fullName);";

                command.Parameters.AddWithValue("$username", username);
                command.Parameters.AddWithValue("$password", PasswordHasher.Hash(password));
                command.Parameters.AddWithValue("$fullName", fullName);

                command.ExecuteNonQuery();

                StatusText.Foreground = Avalonia.Media.Brushes.Green;
                StatusText.Text = "Kayıt başarılı! Giriş ekranına yönlendiriliyorsunuz...";

                FullNameBox.Text = "";
                UsernameBox.Text = "";
                PasswordBox.Text = "";

                await Task.Delay(1500);

                if (TopLevel.GetTopLevel(this) is MainWindow mainWindow)
                {
                    mainWindow.ShowLogin();
                }
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                StatusText.Foreground = Avalonia.Media.Brushes.Red;
                StatusText.Text = "Bu kullanıcı adı zaten alınmış.";
            }
            catch (Exception)
            {
                StatusText.Foreground = Avalonia.Media.Brushes.Red;
                StatusText.Text = "Kayıt sırasında bir hata oluştu.";
            }
        }

        private void OnBackClick(object? sender, RoutedEventArgs e)
        {
            if (TopLevel.GetTopLevel(this) is MainWindow mainWindow)
            {
                mainWindow.ShowLogin();
            }
        }
    }
}