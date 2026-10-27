using Microsoft.Data.Sqlite;
using System.IO;

namespace App.Database
{
    public static class DatabaseHelper
    {
        private const string DbFileName = "system.db";
        private static readonly string ConnectionString = $"Data Source={DbFileName}";

        public static void InitializeDatabase()
        {
            SQLitePCL.Batteries.Init();

            using (var connection = new SqliteConnection(ConnectionString))
            {
                connection.Open();
                var command = connection.CreateCommand();
                
                command.CommandText = @"
                    CREATE TABLE IF NOT EXISTS Users (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Username TEXT NOT NULL UNIQUE,
                        Password TEXT NOT NULL,
                        Role TEXT NOT NULL,
                        FullName TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS Questions (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        QuestionText TEXT NOT NULL,
                        Category TEXT,
                        QuestionType TEXT,
                        OptionA TEXT,
                        OptionB TEXT,
                        OptionC TEXT,
                        OptionD TEXT,
                        CorrectAnswer TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS Exams (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Title TEXT NOT NULL,
                        Description TEXT,
                        Status TEXT NOT NULL DEFAULT 'Draft',
                        CreatedAt TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS ExamQuestions (
                        ExamId INTEGER NOT NULL,
                        QuestionId INTEGER NOT NULL,
                        PRIMARY KEY (ExamId, QuestionId),
                        FOREIGN KEY (ExamId) REFERENCES Exams(Id),
                        FOREIGN KEY (QuestionId) REFERENCES Questions(Id)
                    );

                    -- YENİ EKLENEN SINAV SONUÇLARI TABLOSU
                    CREATE TABLE IF NOT EXISTS ExamResults (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        ExamId INTEGER NOT NULL,
                        StudentName TEXT NOT NULL,
                        ExamTitle TEXT NOT NULL,
                        Score REAL NOT NULL,
                        CorrectCount INTEGER NOT NULL,
                        TotalQuestions INTEGER NOT NULL,
                        SubmittedAt TEXT NOT NULL
                    );

                    INSERT OR IGNORE INTO Users (Username, Password, Role, FullName) 
                    VALUES ('egetmen', '123456', 'Teacher', 'Melike Hoca');

                    INSERT OR IGNORE INTO Users (Username, Password, Role, FullName) 
                    VALUES ('ogrenci1', '123456', 'Student', 'Melihcan Tokdemir');
                ";
                command.ExecuteNonQuery();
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