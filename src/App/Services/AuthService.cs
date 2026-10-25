using App.Database;
using Microsoft.Data.Sqlite;

namespace App.Services
{
    public class User
    {
        public int Id { get; set; }
        public string Username { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty; // "Teacher" veya "Student"
        public string FullName { get; set; } = string.Empty;
    }

    public class AuthService
    {
        public User? Authenticate(string username, string password)
        {
            using var connection = DatabaseHelper.GetConnection();
            var command = connection.CreateCommand();
            command.CommandText = "SELECT Id, Username, Role, FullName FROM Users WHERE Username = $user AND Password = $pass";
            command.Parameters.AddWithValue("$user", username);
            command.Parameters.AddWithValue("$pass", password);

            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                return new User
                {
                    Id = reader.GetInt32(0),
                    Username = reader.GetString(1),
                    Role = reader.GetString(2),
                    FullName = reader.GetString(3)
                };
            }

            return null; // Kullanıcı adı veya şifre hatalıysa
        }
    }
}