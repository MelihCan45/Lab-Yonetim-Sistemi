using Microsoft.Data.Sqlite;
using System;
using System.IO;

namespace App.Database
{
    public static class DatabaseHelper
    {
        private const string DbFileName = "system.db";
        private static readonly string ConnectionString = $"Data Source={DbFileName}";

        public static void InitializeDatabase()
        {
            if (!File.Exists(DbFileName))
            {
                SQLitePCL.Batteries.Init();
                using (var connection = new SqliteConnection(ConnectionString))
                {
                    connection.Open();
                    var command = connection.CreateCommand();
                    
                    // Kullanıcılar Tablosu (Eğitmen ve Öğrenci)
                    command.CommandText = @"
                        CREATE TABLE IF NOT EXISTS Users (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            Username TEXT NOT NULL UNIQUE,
                            Password TEXT NOT NULL,
                            Role TEXT NOT NULL, -- 'Teacher' veya 'Student'
                            FullName TEXT NOT NULL
                        );

                        -- Test için varsayılan hesaplar
                        INSERT OR IGNORE INTO Users (Username, Password, Role, FullName) 
                        VALUES ('egetmen', '123456', 'Teacher', 'Melike Hoca');

                        INSERT OR IGNORE INTO Users (Username, Password, Role, FullName) 
                        VALUES ('ogrenci1', '123456', 'Student', 'Melihcan Tokdemir');
                    ";
                    command.ExecuteNonQuery();
                }
            }
        }

        public static SqliteConnection GetConnection()
        {
            var connection = new SqliteConnection(ConnectionString);
            connection.Open();
            return connection;
        }
    }
}