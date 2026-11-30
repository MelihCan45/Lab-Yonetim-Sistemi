
using System;
using System.Collections.Generic;
using App.Database;
using App.Models;

namespace App.Services
{
    public class ExamService
    {
        // Yeni sınav oluşturur.
        public bool CreateExam(Exam exam)
        {
            using var connection = DatabaseHelper.GetConnection();
            connection.Open();

            // Tabloda Duration kolonu yoksa otomatik ekle
            try
            {
                using var alterCmd = connection.CreateCommand();
                alterCmd.CommandText = "ALTER TABLE Exams ADD COLUMN Duration INTEGER DEFAULT 15;";
                alterCmd.ExecuteNonQuery();
            }
            catch { }

            using var command = connection.CreateCommand();
            command.CommandText = @"
        INSERT INTO Exams (Title, Description, Status, Duration, CreatedAt)
        VALUES ($title, $description, $status, $duration, $createdAt);
    ";

            command.Parameters.AddWithValue("$title", exam.Title);
            command.Parameters.AddWithValue("$description", exam.Description);
            command.Parameters.AddWithValue("$status", exam.Status);
            command.Parameters.AddWithValue("$duration", exam.DurationMinutes > 0 ? exam.DurationMinutes : 15);
            command.Parameters.AddWithValue("$createdAt", exam.CreatedAt.ToString("O"));

            return command.ExecuteNonQuery() > 0;
        }

       public int CreateExamAndGetId(Exam exam)
        {
            using var connection = DatabaseHelper.GetConnection();
            connection.Open();

            // Tabloda Duration kolonu yoksa otomatik ekle
            try
            {
                using var alterCmd = connection.CreateCommand();
                alterCmd.CommandText = "ALTER TABLE Exams ADD COLUMN Duration INTEGER DEFAULT 15;";
                alterCmd.ExecuteNonQuery();
            }
            catch { }

            using var command = connection.CreateCommand();
            command.CommandText = @"
                INSERT INTO Exams (Title, Description, Status, Duration, CreatedAt)
                VALUES ($title, $description, $status, $duration, $createdAt);

                SELECT last_insert_rowid();
            ";

            command.Parameters.AddWithValue("$title", exam.Title);
            command.Parameters.AddWithValue("$description", exam.Description);
            command.Parameters.AddWithValue("$status", exam.Status);
            command.Parameters.AddWithValue("$duration", exam.DurationMinutes > 0 ? exam.DurationMinutes : 15);
            command.Parameters.AddWithValue("$createdAt", exam.CreatedAt.ToString("O"));

            return Convert.ToInt32(command.ExecuteScalar());
        }

        // Oluşturulan bütün sınavları listeler.
        public List<Exam> GetAllExams()
        {
            var exams = new List<Exam>();

            using var connection = DatabaseHelper.GetConnection();
            connection.Open();

            // Tabloda Duration kolonu yoksa sorgunun patlamaması için otomatik ekle
            try
            {
                using var alterCmd = connection.CreateCommand();
                alterCmd.CommandText = "ALTER TABLE Exams ADD COLUMN Duration INTEGER DEFAULT 15;";
                alterCmd.ExecuteNonQuery();
            }
            catch { }

            using var command = connection.CreateCommand();
            command.CommandText = @"
        SELECT Id, Title, Description, Status, Duration, CreatedAt
        FROM Exams
        ORDER BY Id DESC;
    ";

            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                exams.Add(new Exam
                {
                    Id = reader.GetInt32(0),
                    Title = reader.GetString(1),
                    Description = reader.IsDBNull(2)
                        ? string.Empty
                        : reader.GetString(2),
                    Status = reader.GetString(3),
                    DurationMinutes = reader.IsDBNull(4) ? 15 : reader.GetInt32(4),
                    CreatedAt = DateTime.Parse(reader.GetString(5))
                });
            }

            return exams;
        }

        // Sınavı yayınlar.
        public bool PublishExam(int examId)
        {
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                UPDATE Exams
                SET Status = 'Published'
                WHERE Id = $id;
            ";

            command.Parameters.AddWithValue("$id", examId);

            return command.ExecuteNonQuery() > 0;
        }

        // Seçilen soruları sınava bağlar.
        // Yeni seçim, sınavın önceki soru listesinin yerini alır.
        public bool SetExamQuestions(int examId, List<int> questionIds)
        {
            using var connection = DatabaseHelper.GetConnection();
            using var transaction = connection.BeginTransaction();

            try
            {
                using (var deleteCommand = connection.CreateCommand())
                {
                    deleteCommand.Transaction = transaction;
                    deleteCommand.CommandText = @"
                        DELETE FROM ExamQuestions
                        WHERE ExamId = $examId;
                    ";
                    deleteCommand.Parameters.AddWithValue("$examId", examId);
                    deleteCommand.ExecuteNonQuery();
                }

                foreach (int questionId in questionIds)
                {
                    using var insertCommand = connection.CreateCommand();
                    insertCommand.Transaction = transaction;
                    insertCommand.CommandText = @"
                        INSERT INTO ExamQuestions (ExamId, QuestionId)
                        VALUES ($examId, $questionId);
                    ";

                    insertCommand.Parameters.AddWithValue("$examId", examId);
                    insertCommand.Parameters.AddWithValue("$questionId", questionId);
                    insertCommand.ExecuteNonQuery();
                }

                transaction.Commit();
                return true;
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }

        // Bir sınava bağlı soruların ID listesini getirir.
        public List<int> GetQuestionIdsForExam(int examId)
        {
            var questionIds = new List<int>();

            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT QuestionId
                FROM ExamQuestions
                WHERE ExamId = $examId
                ORDER BY QuestionId;
            ";

            command.Parameters.AddWithValue("$examId", examId);

            using var reader = command.ExecuteReader();

            while (reader.Read()) // ID si eşleşen soruları sınava ekler.
            {
                questionIds.Add(reader.GetInt32(0));
            }

            return questionIds;
        }

        // Sınava bağlı soru sayısını getirir.
        public int GetQuestionCount(int examId)
        {
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT COUNT(*)
                FROM ExamQuestions
                WHERE ExamId = $examId;
            ";

            command.Parameters.AddWithValue("$examId", examId);

            return Convert.ToInt32(command.ExecuteScalar());
        }

        // Sınavdaki soruların ayrıntılarını getirir.
        public List<Question> GetQuestionsForExam(int examId)
        {
            var questions = new List<Question>();

            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();

            command.CommandText = @"
                SELECT q.Id, q.QuestionText, q.Category,
                       q.QuestionType, q.OptionA, q.OptionB,
                       q.OptionC, q.OptionD, q.CorrectAnswer
                FROM Questions q
                INNER JOIN ExamQuestions eq ON eq.QuestionId = q.Id
                WHERE eq.ExamId = $examId
                ORDER BY q.Id;
            ";

            command.Parameters.AddWithValue("$examId", examId);

            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                questions.Add(new Question
                {
                    Id = reader.GetInt32(0),
                    QuestionText = reader.GetString(1),
                    Category = reader.GetString(2),
                    QuestionType = reader.GetString(3),
                    OptionA = reader.GetString(4),
                    OptionB = reader.GetString(5),
                    OptionC = reader.GetString(6),
                    OptionD = reader.GetString(7),
                    CorrectAnswer = reader.GetString(8)
                });
            }

            return questions;
        }
        // Öğrencinin sınav sonucunu veri tabanına kaydeder
        public bool SaveExamResult(ExamResult result)
        {
            using var connection = DatabaseHelper.GetConnection();
            connection.Open();

            // Aynı öğrenci aynı sınavı zaten teslim ettiyse (ağ paketi veya çift tıklama) ikinci kez kaydetme
            using (var checkCmd = connection.CreateCommand())
            {
                checkCmd.CommandText = @"
            SELECT COUNT(*) FROM ExamResults 
            WHERE ExamId = $examId AND StudentName = $studentName;";
                checkCmd.Parameters.AddWithValue("$examId", result.ExamId);
                checkCmd.Parameters.AddWithValue("$studentName", result.StudentName);

                long existingCount = Convert.ToInt64(checkCmd.ExecuteScalar());
                if (existingCount > 0)
                {
                    return true; // Zaten kayıtlı, ağdan gelen mükerrer kaydı engelle
                }
            }

            using var command = connection.CreateCommand();
            command.CommandText = @"
        INSERT INTO ExamResults (ExamId, StudentName, ExamTitle, Score, CorrectCount, TotalQuestions, SubmittedAt, Details)
        VALUES ($examId, $studentName, $examTitle, $score, $correctCount, $totalQuestions, $submittedAt, $details);
    ";

            command.Parameters.AddWithValue("$examId", result.ExamId);
            command.Parameters.AddWithValue("$studentName", result.StudentName);
            command.Parameters.AddWithValue("$examTitle", result.ExamTitle);
            command.Parameters.AddWithValue("$score", result.Score);
            command.Parameters.AddWithValue("$correctCount", result.CorrectCount);
            command.Parameters.AddWithValue("$totalQuestions", result.TotalQuestions);
            command.Parameters.AddWithValue("$submittedAt", result.SubmittedAt.ToString("O"));
            command.Parameters.AddWithValue("$details", result.Details ?? "");

            return command.ExecuteNonQuery() > 0;
        }
        // TeacherView için beklenen metot adı
        public List<ExamResult> GetAllExamResults()
        {
            var list = new List<ExamResult>();
            using var connection = DatabaseHelper.GetConnection();
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT Id, ExamId, ExamTitle, StudentName, Score, CorrectCount, TotalQuestions, SubmittedAt, Details 
                FROM ExamResults 
                ORDER BY Id DESC;";

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new ExamResult
                {
                    Id = Convert.ToInt32(reader["Id"]),
                    ExamId = Convert.ToInt32(reader["ExamId"]),
                    ExamTitle = reader["ExamTitle"]?.ToString() ?? "",
                    StudentName = reader["StudentName"]?.ToString() ?? "",
                    Score = Convert.ToDouble(reader["Score"]),
                    CorrectCount = Convert.ToInt32(reader["CorrectCount"]),
                    TotalQuestions = Convert.ToInt32(reader["TotalQuestions"]),
                    SubmittedAt = Convert.ToDateTime(reader["SubmittedAt"]),
                    Details = reader["Details"] != DBNull.Value ? reader["Details"]?.ToString() ?? "" : ""
                });
            }

            return list;
        }

        // StudentView için beklenen metot
        public List<ExamResult> GetResultsByStudent(string studentName)
        {
            var list = new List<ExamResult>();
            try
            {
                using var connection = DatabaseHelper.GetConnection();
                connection.Open();

                // Kolon yoksa sorgunun patlamaması için garantiye aldık.
                try
                {
                    using var alterCmd = connection.CreateCommand();
                    alterCmd.CommandText = "ALTER TABLE ExamResults ADD COLUMN Details TEXT;";
                    alterCmd.ExecuteNonQuery();
                }
                catch { }

                using var cmd = connection.CreateCommand();
                cmd.CommandText = @"
                    SELECT Id, ExamId, ExamTitle, StudentName, Score, CorrectCount, TotalQuestions, SubmittedAt, Details 
                    FROM ExamResults 
                    WHERE StudentName = @StudentName 
                    ORDER BY Id DESC;";
                cmd.Parameters.AddWithValue("@StudentName", studentName ?? "");

                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    var item = new ExamResult
                    {
                        Id = reader["Id"] != DBNull.Value ? Convert.ToInt32(reader["Id"]) : 0,
                        ExamId = reader["ExamId"] != DBNull.Value ? Convert.ToInt32(reader["ExamId"]) : 0,
                        ExamTitle = reader["ExamTitle"] != DBNull.Value ? reader["ExamTitle"].ToString() ?? "" : "",
                        StudentName = reader["StudentName"] != DBNull.Value ? reader["StudentName"].ToString() ?? "" : "",
                        Score = reader["Score"] != DBNull.Value ? Convert.ToDouble(reader["Score"]) : 0,
                        CorrectCount = reader["CorrectCount"] != DBNull.Value ? Convert.ToInt32(reader["CorrectCount"]) : 0,
                        TotalQuestions = reader["TotalQuestions"] != DBNull.Value ? Convert.ToInt32(reader["TotalQuestions"]) : 0
                    };

                    if (reader["SubmittedAt"] != DBNull.Value)
                    {
                        if (DateTime.TryParse(reader["SubmittedAt"].ToString(), out var dt))
                            item.SubmittedAt = dt;
                        else
                            item.SubmittedAt = DateTime.Now;
                    }
                    else
                    {
                        item.SubmittedAt = DateTime.Now;
                    }

                    try
                    {
                        item.Details = reader["Details"] != DBNull.Value ? reader["Details"].ToString() ?? "" : "";
                    }
                    catch
                    {
                        item.Details = "";
                    }

                    list.Add(item);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($">>> HATA (GetResultsByStudent): {ex.Message}");
            }

            return list;
        }


    }

}
