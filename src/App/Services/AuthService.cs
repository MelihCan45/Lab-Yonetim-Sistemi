using App.Database;
using Microsoft.Data.Sqlite;

namespace App.Services
{
    public class User
    {
        public int Id { get; set; }
        public string Username { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
    }

    public class AuthService
    {
        public User? Authenticate(string username, string password)
        {
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Id, Username, Password, Role, FullName FROM Users WHERE Username = $user LIMIT 1";
            command.Parameters.AddWithValue("$user", username);
            using var reader = command.ExecuteReader();
            if (!reader.Read()) return null;

            int id = reader.GetInt32(0);
            string stored = reader.GetString(2);
            string role = reader.GetString(3);
            string fullName = reader.GetString(4);
            bool valid = PasswordHasher.IsHashed(stored)
                ? PasswordHasher.Verify(password, stored)
                : string.Equals(password, stored, System.StringComparison.Ordinal);
            if (!valid) return null;

            // Eski düz metin parolalar, başarılı ilk girişte otomatik olarak hash'e yükseltilir.
            if (!PasswordHasher.IsHashed(stored))
            {
                reader.Close();
                using var update = connection.CreateCommand();
                update.CommandText = "UPDATE Users SET Password = $hash WHERE Id = $id";
                update.Parameters.AddWithValue("$hash", PasswordHasher.Hash(password));
                update.Parameters.AddWithValue("$id", id);
                update.ExecuteNonQuery();
            }

            return new User { Id = id, Username = username, Role = role, FullName = fullName };
        }

        /// <summary>
        /// Yeni kullanıcı oluşturur (parola PBKDF2 ile hash'lenir). Hata varsa açıklamasını döndürür, başarılıysa null.
        /// Öğretmen hesapları yalnızca giriş yapmış bir öğretmenin panelinden açılır; kayıt ekranı sadece öğrenci açar.
        /// </summary>
        public string? CreateUser(string username, string password, string fullName, string role)
        {
            username = username?.Trim() ?? string.Empty;
            fullName = fullName?.Trim() ?? string.Empty;
            password ??= string.Empty;
            if (role != "Teacher" && role != "Student") return "Geçersiz kullanıcı rolü.";
            if (fullName.Length == 0 || username.Length == 0 || password.Length == 0) return "Lütfen tüm alanları doldurun.";
            if (username.Length < 3 || username.Contains(' ')) return "Kullanıcı adı en az 3 karakter olmalı ve boşluk içermemelidir.";
            if (password.Length < 6) return "Parola en az 6 karakter olmalıdır.";

            try
            {
                using var connection = DatabaseHelper.GetConnection();
                using var command = connection.CreateCommand();
                command.CommandText = @"INSERT INTO Users (Username, Password, Role, FullName)
                                        VALUES ($username, $password, $role, $fullName);";
                command.Parameters.AddWithValue("$username", username);
                command.Parameters.AddWithValue("$password", PasswordHasher.Hash(password));
                command.Parameters.AddWithValue("$role", role);
                command.Parameters.AddWithValue("$fullName", fullName);
                command.ExecuteNonQuery();
                return null;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                return "Bu kullanıcı adı zaten alınmış.";
            }
        }

        /// <summary>Kullanıcının parolasını, mevcut parolası doğruysa değiştirir. Hata varsa açıklamasını, başarılıysa null döndürür.</summary>
        public string? ChangePassword(string username, string currentPassword, string newPassword)
        {
            newPassword ??= string.Empty;
            if (newPassword.Length < 6) return "Yeni parola en az 6 karakter olmalıdır.";
            if (newPassword == currentPassword) return "Yeni parola mevcut paroladan farklı olmalıdır.";
            var user = Authenticate(username ?? string.Empty, currentPassword ?? string.Empty);
            if (user == null) return "Mevcut parola hatalı.";

            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE Users SET Password = $hash WHERE Id = $id;";
            command.Parameters.AddWithValue("$hash", PasswordHasher.Hash(newPassword));
            command.Parameters.AddWithValue("$id", user.Id);
            return command.ExecuteNonQuery() > 0 ? null : "Kullanıcı bulunamadı.";
        }

        /// <summary>Belirtilen roldeki kullanıcıları ada göre sıralı getirir (parolalar dönmez).</summary>
        public System.Collections.Generic.List<User> GetUsersByRole(string role)
        {
            var users = new System.Collections.Generic.List<User>();
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Id, Username, Role, FullName FROM Users WHERE Role = $role ORDER BY FullName;";
            command.Parameters.AddWithValue("$role", role);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                users.Add(new User { Id = reader.GetInt32(0), Username = reader.GetString(1), Role = reader.GetString(2), FullName = reader.GetString(3) });
            return users;
        }
    }
}
