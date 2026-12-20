using Microsoft.Data.Sqlite;
using System;
using System.IO;
using App.Services;

namespace App.Database
{
    public static class DatabaseHelper
    {
        private const string DbFileName = "system.db";

        /// <summary>
        /// Veritabanı ve log dosyalarının klasörü. Uygulama hangi klasörden başlatılırsa başlatılsın
        /// (dotnet run, Visual Studio, Rider, yayınlanmış exe) aynı veritabanı kullanılır.
        /// Windows: %LOCALAPPDATA%\LabYonetimSistemi, macOS/Linux: ~/.local/share/LabYonetimSistemi
        /// </summary>
        public static string DataDirectory { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
            "LabYonetimSistemi");

        public static string DatabasePath => Path.Combine(DataDirectory, DbFileName);
        private static string ConnectionString => $"Data Source={DatabasePath}";

        /// <summary>Eski sürümlerin çalışma klasörüne yazdığı system.db varsa yeni konuma bir kez kopyalanır.</summary>
        private static void MigrateLegacyDatabase()
        {
            Directory.CreateDirectory(DataDirectory);
            if (File.Exists(DatabasePath)) return;
            foreach (string candidate in new[] { Path.Combine(Directory.GetCurrentDirectory(), DbFileName), Path.Combine(AppContext.BaseDirectory, DbFileName) })
            {
                if (!File.Exists(candidate)) continue;
                try
                {
                    File.Copy(candidate, DatabasePath);
                    Console.WriteLine($">>> ESKİ VERİTABANI TAŞINDI: {candidate} -> {DatabasePath} <<<");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($">>> ESKİ VERİTABANI TAŞINAMADI: {ex.Message} <<<");
                }
                return;
            }
        }

        public static void InitializeDatabase()
        {
            SQLitePCL.Batteries.Init();
            MigrateLegacyDatabase();
            Console.WriteLine($">>> VERİTABANI: {DatabasePath} <<<");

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
                        CorrectAnswer TEXT NOT NULL,
                        Points REAL NOT NULL DEFAULT 10
                    );

                    CREATE TABLE IF NOT EXISTS Exams (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Title TEXT NOT NULL,
                        Description TEXT,
                        Status TEXT NOT NULL DEFAULT 'Draft',
                        Duration INTEGER NOT NULL DEFAULT 15,
                        CreatedAt TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS ExamQuestions (
                        ExamId INTEGER NOT NULL,
                        QuestionId INTEGER NOT NULL,
                        PRIMARY KEY (ExamId, QuestionId),
                        FOREIGN KEY (ExamId) REFERENCES Exams(Id),
                        FOREIGN KEY (QuestionId) REFERENCES Questions(Id)
                    );

                    CREATE TABLE IF NOT EXISTS CodingQuestionSettings (
                        QuestionId INTEGER PRIMARY KEY,
                        ExpectedTimeComplexity TEXT NOT NULL DEFAULT 'O(n)',
                        ExpectedSpaceComplexity TEXT NOT NULL DEFAULT 'O(1)',
                        TimeLimitSeconds INTEGER NOT NULL DEFAULT 5,
                        MemoryLimitMb INTEGER NOT NULL DEFAULT 128,
                        TestCaseWeight REAL NOT NULL DEFAULT 80,
                        ComplexityWeight REAL NOT NULL DEFAULT 20,
                        FOREIGN KEY (QuestionId) REFERENCES Questions(Id) ON DELETE CASCADE
                    );

                    CREATE TABLE IF NOT EXISTS CodingTestCases (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        QuestionId INTEGER NOT NULL,
                        Input TEXT NOT NULL,
                        ExpectedOutput TEXT NOT NULL,
                        IsHidden INTEGER NOT NULL DEFAULT 1,
                        FOREIGN KEY (QuestionId) REFERENCES Questions(Id) ON DELETE CASCADE
                    );

                    CREATE TABLE IF NOT EXISTS StudentAnswers (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT, ExamId INTEGER NOT NULL,
                        StudentName TEXT NOT NULL, QuestionId INTEGER, QuestionNumber INTEGER,
                        AnswerText TEXT, IsCorrect INTEGER, SubmittedAt TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
                    );
                    CREATE TABLE IF NOT EXISTS CodeSubmissions (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT, ExamId INTEGER NOT NULL, QuestionId INTEGER NOT NULL,
                        StudentName TEXT NOT NULL, SourceCode TEXT NOT NULL,
                        CompileStatus TEXT NOT NULL DEFAULT 'NotRun', SubmittedAt TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
                    );
                    CREATE TABLE IF NOT EXISTS TestCaseResults (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT, SubmissionId INTEGER NOT NULL, TestCaseId INTEGER,
                        Passed INTEGER NOT NULL, ExecutionMilliseconds REAL, ErrorMessage TEXT,
                        FOREIGN KEY(SubmissionId) REFERENCES CodeSubmissions(Id) ON DELETE CASCADE
                    );
                    CREATE TABLE IF NOT EXISTS CodeAnalysis (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT, SubmissionId INTEGER NOT NULL, InputSize INTEGER,
                        ExecutionMilliseconds REAL, MemoryBytes INTEGER, EstimatedTimeComplexity TEXT,
                        EstimatedSpaceComplexity TEXT, ComplexityConfidence REAL,
                        FOREIGN KEY(SubmissionId) REFERENCES CodeSubmissions(Id) ON DELETE CASCADE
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
                        SubmittedAt TEXT NOT NULL,
                        Details TEXT,
                        DurationSpentSeconds INTEGER NOT NULL DEFAULT 0,
                        IsPublished INTEGER NOT NULL DEFAULT 0
                    );

                    CREATE TABLE IF NOT EXISTS ExamAttempts (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        ExamId INTEGER NOT NULL,
                        StudentKey TEXT NOT NULL,
                        StudentName TEXT NOT NULL,
                        StartedAt TEXT NOT NULL,
                        Status TEXT NOT NULL DEFAULT 'Started',
                        UNIQUE(ExamId, StudentKey)
                    );

                ";
                command.ExecuteNonQuery();
                // Eski veritabanlarına yeni alanları veri kaybetmeden ekle.
                TryAddColumn(connection, "Exams", "Duration", "INTEGER NOT NULL DEFAULT 15");
                TryAddColumn(connection, "Questions", "Points", "REAL NOT NULL DEFAULT 10");
                TryAddColumn(connection, "ExamResults", "Details", "TEXT");
                TryAddColumn(connection, "ExamResults", "DurationSpentSeconds", "INTEGER NOT NULL DEFAULT 0");
                TryAddColumn(connection, "ExamResults", "IsPublished", "INTEGER NOT NULL DEFAULT 0");
                // Sunucu teslimde kod puanını kendisi hesaplasın diye her çalıştırmanın sonucu saklanır.
                TryAddColumn(connection, "CodeSubmissions", "PointsAwarded", "REAL NOT NULL DEFAULT 0");
                TryAddColumn(connection, "CodeSubmissions", "TestsPassed", "INTEGER NOT NULL DEFAULT 0");
                TryAddColumn(connection, "CodeSubmissions", "TotalTests", "INTEGER NOT NULL DEFAULT 0");
                // Öğretmen raporunda derleme hatası, gerçek çıktı ve puanlanan kodu göstermek için.
                TryAddColumn(connection, "CodeSubmissions", "CompileOutput", "TEXT");
                TryAddColumn(connection, "TestCaseResults", "ActualOutput", "TEXT");
                TryAddColumn(connection, "StudentAnswers", "CodeSubmissionId", "INTEGER");

                // Bir öğrencinin bir sınav için yalnızca bir sonucu olabilir. Eski sürümlerde aynı anda gelen
                // iki teslim mükerrer kayıt oluşturabiliyordu; bunlar temizlenip veritabanı düzeyinde engellenir.
                using (var dedupe = connection.CreateCommand())
                {
                    dedupe.CommandText = @"
                        DELETE FROM ExamResults WHERE Id NOT IN (SELECT MIN(Id) FROM ExamResults GROUP BY ExamId, StudentName);
                        DELETE FROM StudentAnswers WHERE Id NOT IN (SELECT MIN(Id) FROM StudentAnswers GROUP BY ExamId, StudentName, QuestionNumber);
                        CREATE UNIQUE INDEX IF NOT EXISTS UX_ExamResults_ExamStudent ON ExamResults(ExamId, StudentName);";
                    dedupe.ExecuteNonQuery();
                }
                // Önceki sürümlerde tamamlanmış sınavları da tekrar girişe kapat.
                using (var backfill = connection.CreateCommand())
                {
                    backfill.CommandText = @"INSERT OR IGNORE INTO ExamAttempts (ExamId, StudentKey, StudentName, StartedAt, Status)
                        SELECT ExamId, StudentName, StudentName, SubmittedAt, 'Submitted' FROM ExamResults;";
                    backfill.ExecuteNonQuery();
                }

                // Eski öğretmen hesabının kullanıcı adını, parolasını ve kimliğini koruyarak değiştir.
                using (var rename = connection.CreateCommand())
                {
                    rename.CommandText = @"UPDATE Users SET Username='ogretmen'
                        WHERE Username='egetmen'
                        AND NOT EXISTS (SELECT 1 FROM Users WHERE Username='ogretmen');";
                    rename.ExecuteNonQuery();
                }

                // Varsayılan hesaplar yalnızca ilk kurulumda eklenir; parolalar hash tutulur.
                SeedDefaultUser(connection, "ogretmen", "123456", "Teacher", "Melike Hoca");
                SeedDefaultUser(connection, "ogrenci1", "123456", "Student", "Melihcan Tokdemir");
            }
        }


        private static void TryAddColumn(SqliteConnection connection, string table, string column, string definition)
        {
            using var check = connection.CreateCommand();
            check.CommandText = $"PRAGMA table_info({table});";
            using var reader = check.ExecuteReader();
            while (reader.Read())
                if (string.Equals(reader["name"]?.ToString(), column, System.StringComparison.OrdinalIgnoreCase))
                    return;
            reader.Close();
            using var alter = connection.CreateCommand();
            alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
            alter.ExecuteNonQuery();
        }

        private static void SeedDefaultUser(SqliteConnection connection, string username, string password, string role, string fullName)
        {
            using var seed = connection.CreateCommand();
            seed.CommandText = @"INSERT OR IGNORE INTO Users (Username, Password, Role, FullName)
                                 VALUES ($username, $password, $role, $fullName);";
            seed.Parameters.AddWithValue("$username", username);
            seed.Parameters.AddWithValue("$password", PasswordHasher.Hash(password));
            seed.Parameters.AddWithValue("$role", role);
            seed.Parameters.AddWithValue("$fullName", fullName);
            seed.ExecuteNonQuery();
        }

        public static SqliteConnection GetConnection()
        {
            var connection = new SqliteConnection(ConnectionString);
            connection.Open();
            using var pragma = connection.CreateCommand();
            pragma.CommandText = "PRAGMA foreign_keys = ON;";
            pragma.ExecuteNonQuery();
            return connection;
        }
    }
}