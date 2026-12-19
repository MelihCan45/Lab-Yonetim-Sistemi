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
    }
}
