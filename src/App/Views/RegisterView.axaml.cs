using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using App.Database;
using Microsoft.Data.Sqlite;

namespace App.Views;

public partial class RegisterView : UserControl
{
    public RegisterView()
    {
        InitializeComponent();
    }

    private void OnRegisterClick(object? sender, RoutedEventArgs e)
    {
        string fullName = FullNameBox.Text?.Trim() ?? "";
        string username = UsernameBox.Text?.Trim() ?? "";
        string password = PasswordBox.Text ?? "";

        if (string.IsNullOrWhiteSpace(fullName) ||
            string.IsNullOrWhiteSpace(username) ||
            string.IsNullOrWhiteSpace(password))
        {
            StatusText.Text = "Lütfen tüm alanları doldurun.";
            return;
        }

        if (password.Length < 6)
        {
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
            command.Parameters.AddWithValue("$password", password);
            command.Parameters.AddWithValue("$fullName", fullName);

            command.ExecuteNonQuery();

            StatusText.Foreground =
                Avalonia.Media.Brushes.Green;
            StatusText.Text =
                "Kayıt başarılı! Giriş ekranına dönebilirsiniz.";

            FullNameBox.Text = "";
            UsernameBox.Text = "";
            PasswordBox.Text = "";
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
