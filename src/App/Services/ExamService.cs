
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

        public bool UpdateExam(Exam exam)
        {
            if (exam.DurationMinutes <= 0 || exam.DurationMinutes > 600)
                throw new ArgumentOutOfRangeException(nameof(exam.DurationMinutes), "Sınav süresi 1-600 dakika arasında olmalıdır.");
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = @"UPDATE Exams SET Title=$title, Description=$description, Duration=$duration WHERE Id=$id;";
            command.Parameters.AddWithValue("$title", exam.Title);
            command.Parameters.AddWithValue("$description", exam.Description ?? string.Empty);
            command.Parameters.AddWithValue("$duration", exam.DurationMinutes);
            command.Parameters.AddWithValue("$id", exam.Id);
            return command.ExecuteNonQuery() > 0;
        }

        public bool DeleteExam(int examId)
        {
            using var connection = DatabaseHelper.GetConnection();
            using var transaction = connection.BeginTransaction();
            try
            {
                string[] dependentTables = { "TestCaseResults", "CodeAnalysis", "CodeSubmissions", "StudentAnswers", "ExamResults", "ExamQuestions" };
                foreach (var table in dependentTables)
                {
                    using var delete = connection.CreateCommand();
                    delete.Transaction = transaction;
                    delete.CommandText = table switch
                    {
                        "TestCaseResults" => "DELETE FROM TestCaseResults WHERE SubmissionId IN (SELECT Id FROM CodeSubmissions WHERE ExamId=$id);",
                        "CodeAnalysis" => "DELETE FROM CodeAnalysis WHERE SubmissionId IN (SELECT Id FROM CodeSubmissions WHERE ExamId=$id);",
                        "CodeSubmissions" => "DELETE FROM CodeSubmissions WHERE ExamId=$id;",
                        "StudentAnswers" => "DELETE FROM StudentAnswers WHERE ExamId=$id;",
                        "ExamResults" => "DELETE FROM ExamResults WHERE ExamId=$id;",
                        _ => "DELETE FROM ExamQuestions WHERE ExamId=$id;"
                    };
                    delete.Parameters.AddWithValue("$id", examId);
                    delete.ExecuteNonQuery();
                }
                using var remove = connection.CreateCommand();
                remove.Transaction = transaction;
                remove.CommandText = "DELETE FROM Exams WHERE Id=$id;";
                remove.Parameters.AddWithValue("$id", examId);
                bool deleted = remove.ExecuteNonQuery() > 0;
                transaction.Commit();
                return deleted;
            }
            catch { transaction.Rollback(); throw; }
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
                       q.OptionC, q.OptionD, q.CorrectAnswer, q.Points,
                       COALESCE(cs.ExpectedTimeComplexity, ''), COALESCE(cs.ExpectedSpaceComplexity, ''),
                       COALESCE(cs.TimeLimitSeconds, 5), COALESCE(cs.MemoryLimitMb, 128)
                FROM Questions q
                INNER JOIN ExamQuestions eq ON eq.QuestionId = q.Id
                LEFT JOIN CodingQuestionSettings cs ON cs.QuestionId = q.Id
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
                    CorrectAnswer = reader.GetString(8),
                    Points = reader.GetDouble(9),
                    ExpectedTimeComplexity = reader.IsDBNull(10) ? "" : reader.GetString(10),
                    ExpectedSpaceComplexity = reader.IsDBNull(11) ? "" : reader.GetString(11),
                    TimeLimitSeconds = reader.IsDBNull(12) ? 5 : reader.GetInt32(12),
                    MemoryLimitMb = reader.IsDBNull(13) ? 128 : reader.GetInt32(13)
                });
            }

            return questions;
        }
        /// <summary>Sunucu veritabanında öğrencinin sınava yalnızca bir kez giriş yapmasını atomik olarak ayırır.</summary>
        public bool TryStartExam(int examId, string studentKey, string studentName)
        {
            if (examId <= 0 || string.IsNullOrWhiteSpace(studentKey) || string.IsNullOrWhiteSpace(studentName))
                return false;

            using var connection = DatabaseHelper.GetConnection();
            using var transaction = connection.BeginTransaction();

            using (var previousResult = connection.CreateCommand())
            {
                previousResult.Transaction = transaction;
                previousResult.CommandText = @"SELECT COUNT(*) FROM ExamResults
                    WHERE ExamId=$examId AND StudentName=$studentName;";
                previousResult.Parameters.AddWithValue("$examId", examId);
                previousResult.Parameters.AddWithValue("$studentName", studentName);
                if (Convert.ToInt64(previousResult.ExecuteScalar()) > 0)
                {
                    transaction.Rollback();
                    return false;
                }
            }

            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = @"INSERT OR IGNORE INTO ExamAttempts
                (ExamId, StudentKey, StudentName, StartedAt, Status)
                VALUES ($examId, $studentKey, $studentName, $startedAt, 'Started');";
            command.Parameters.AddWithValue("$examId", examId);
            command.Parameters.AddWithValue("$studentKey", studentKey.Trim());
            command.Parameters.AddWithValue("$studentName", studentName.Trim());
            command.Parameters.AddWithValue("$startedAt", DateTime.Now.ToString("O"));
            bool started = command.ExecuteNonQuery() == 1;
            transaction.Commit();
            return started;
        }

        public bool HasActiveAttempt(int examId, string studentName)
        {
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = @"SELECT COUNT(*) FROM ExamAttempts
                WHERE ExamId=$examId AND StudentName=$studentName AND Status='Started';";
            command.Parameters.AddWithValue("$examId", examId);
            command.Parameters.AddWithValue("$studentName", studentName);
            return Convert.ToInt32(command.ExecuteScalar()) > 0;
        }

        /// <summary>Öğrencinin bu sınavdaki katılım kaydının başlangıç zamanını ve durumunu getirir.</summary>
        public (DateTime StartedAt, string Status)? GetAttempt(int examId, string studentName)
        {
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = @"SELECT StartedAt, Status FROM ExamAttempts
                WHERE ExamId=$examId AND StudentName=$studentName
                ORDER BY Id DESC LIMIT 1;";
            command.Parameters.AddWithValue("$examId", examId);
            command.Parameters.AddWithValue("$studentName", studentName ?? string.Empty);
            using var reader = command.ExecuteReader();
            if (!reader.Read()) return null;
            if (!DateTime.TryParse(reader.GetString(0), null, System.Globalization.DateTimeStyles.RoundtripKind, out var startedAt))
                return null;
            return (startedAt, reader.GetString(1));
        }

        /// <summary>Öğrencinin (kullanıcı anahtarıyla) bu sınavdaki katılım kaydını getirir.</summary>
        public (DateTime StartedAt, string Status)? GetAttemptByKey(int examId, string studentKey)
        {
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = @"SELECT StartedAt, Status FROM ExamAttempts
                WHERE ExamId=$examId AND StudentKey=$studentKey LIMIT 1;";
            command.Parameters.AddWithValue("$examId", examId);
            command.Parameters.AddWithValue("$studentKey", studentKey ?? string.Empty);
            using var reader = command.ExecuteReader();
            if (!reader.Read()) return null;
            if (!DateTime.TryParse(reader.GetString(0), null, System.Globalization.DateTimeStyles.RoundtripKind, out var startedAt))
                return null;
            return (startedAt, reader.GetString(1));
        }

        /// <summary>Aynı ad-soyadla başka bir kullanıcı hesabı bu sınava girmiş mi?</summary>
        public bool HasAttemptWithOtherKey(int examId, string studentName, string studentKey)
        {
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = @"SELECT COUNT(*) FROM ExamAttempts
                WHERE ExamId=$examId AND StudentName=$studentName AND StudentKey<>$studentKey
                  AND StudentKey<>StudentName;";
            command.Parameters.AddWithValue("$examId", examId);
            command.Parameters.AddWithValue("$studentName", studentName ?? string.Empty);
            command.Parameters.AddWithValue("$studentKey", studentKey ?? string.Empty);
            return Convert.ToInt32(command.ExecuteScalar()) > 0;
        }

        /// <summary>Sınava giriş yapmış (başlamış veya teslim etmiş) öğrenci var mı?</summary>
        public bool HasAttempts(int examId)
        {
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM ExamAttempts WHERE ExamId=$examId;";
            command.Parameters.AddWithValue("$examId", examId);
            return Convert.ToInt32(command.ExecuteScalar()) > 0;
        }

        /// <summary>Sınavı yeni girişlere kapatır. Süresi devam eden öğrenciler teslim edebilir.</summary>
        public bool CloseExam(int examId)
        {
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE Exams SET Status='Closed' WHERE Id=$id AND Status='Published';";
            command.Parameters.AddWithValue("$id", examId);
            return command.ExecuteNonQuery() > 0;
        }

        /// <summary>Süresi dolduktan sonra teslim etmeye çalışan öğrencinin katılımını kapatır.</summary>
        public void MarkAttemptExpired(int examId, string studentName)
        {
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = @"UPDATE ExamAttempts SET Status='Expired'
                WHERE ExamId=$examId AND StudentName=$studentName AND Status='Started';";
            command.Parameters.AddWithValue("$examId", examId);
            command.Parameters.AddWithValue("$studentName", studentName ?? string.Empty);
            command.ExecuteNonQuery();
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
        INSERT OR IGNORE INTO ExamResults (ExamId, StudentName, ExamTitle, Score, CorrectCount, TotalQuestions, SubmittedAt, Details, DurationSpentSeconds)
        VALUES ($examId, $studentName, $examTitle, $score, $correctCount, $totalQuestions, $submittedAt, $details, $durationSpentSeconds);
    ";

            command.Parameters.AddWithValue("$examId", result.ExamId);
            command.Parameters.AddWithValue("$studentName", result.StudentName);
            command.Parameters.AddWithValue("$examTitle", result.ExamTitle);
            command.Parameters.AddWithValue("$score", result.Score);
            command.Parameters.AddWithValue("$correctCount", result.CorrectCount);
            command.Parameters.AddWithValue("$totalQuestions", result.TotalQuestions);
            command.Parameters.AddWithValue("$submittedAt", result.SubmittedAt.ToString("O"));
            command.Parameters.AddWithValue("$details", result.Details ?? "");
            command.Parameters.AddWithValue("$durationSpentSeconds", Math.Max(0, result.DurationSpentSeconds));

            bool saved = command.ExecuteNonQuery() > 0;
            if (saved)
            {
                using var attemptUpdate = connection.CreateCommand();
                attemptUpdate.CommandText = @"UPDATE ExamAttempts SET Status='Submitted'
                    WHERE ExamId=$examId AND StudentName=$studentName;";
                attemptUpdate.Parameters.AddWithValue("$examId", result.ExamId);
                attemptUpdate.Parameters.AddWithValue("$studentName", result.StudentName);
                attemptUpdate.ExecuteNonQuery();
            }
            if (saved && result.Answers != null && result.Answers.Count > 0)
            {
                foreach (var answer in result.Answers)
                {
                    using var answerCommand = connection.CreateCommand();
                    answerCommand.CommandText = @"INSERT INTO StudentAnswers
                        (ExamId, StudentName, QuestionId, QuestionNumber, AnswerText, IsCorrect, SubmittedAt, CodeSubmissionId)
                        VALUES ($examId, $student, $questionId, $questionNumber, $answer, $correct, $submittedAt, $codeSubmission);";
                    answerCommand.Parameters.AddWithValue("$codeSubmission", (object?)answer.CodeSubmissionId ?? DBNull.Value);
                    answerCommand.Parameters.AddWithValue("$examId", result.ExamId);
                    answerCommand.Parameters.AddWithValue("$student", result.StudentName);
                    answerCommand.Parameters.AddWithValue("$questionId", answer.QuestionId);
                    answerCommand.Parameters.AddWithValue("$questionNumber", answer.QuestionNumber);
                    answerCommand.Parameters.AddWithValue("$answer", answer.AnswerText ?? string.Empty);
                    answerCommand.Parameters.AddWithValue("$correct", answer.IsCorrect ? 1 : 0);
                    answerCommand.Parameters.AddWithValue("$submittedAt", result.SubmittedAt.ToString("O"));
                    answerCommand.ExecuteNonQuery();
                }
            }
            return saved;
        }
        // TeacherView için beklenen metot adı
        public List<ExamResult> GetAllExamResults()
        {
            var list = new List<ExamResult>();
            using var connection = DatabaseHelper.GetConnection();
            connection.Open();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT Id, ExamId, ExamTitle, StudentName, Score, CorrectCount, TotalQuestions, SubmittedAt, Details, DurationSpentSeconds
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
                    Details = reader["Details"] != DBNull.Value ? reader["Details"]?.ToString() ?? "" : "",
                    DurationSpentSeconds = reader["DurationSpentSeconds"] == DBNull.Value ? 0 : Convert.ToInt32(reader["DurationSpentSeconds"])
                });
            }

            return list;
        }

        // StudentView için beklenen metot
        public bool PublishExamResults(int examId)
        {
            using var c = DatabaseHelper.GetConnection();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE ExamResults SET IsPublished=1 WHERE ExamId=$id;";
            cmd.Parameters.AddWithValue("$id", examId);
            return cmd.ExecuteNonQuery() >= 0;
        }

        public List<ExamResult> GetPublishedResultsByStudent(string studentName)
        {
            var list = new List<ExamResult>();
            using var c = DatabaseHelper.GetConnection();
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"SELECT Id, ExamId, ExamTitle, StudentName, Score, CorrectCount, TotalQuestions, SubmittedAt, Details, DurationSpentSeconds
                FROM ExamResults WHERE StudentName=$name AND IsPublished=1 ORDER BY Id DESC;";
            cmd.Parameters.AddWithValue("$name", studentName ?? string.Empty);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) list.Add(new ExamResult { Id=Convert.ToInt32(reader["Id"]), ExamId=Convert.ToInt32(reader["ExamId"]), ExamTitle=reader["ExamTitle"].ToString() ?? "", StudentName=reader["StudentName"].ToString() ?? "", Score=Convert.ToDouble(reader["Score"]), CorrectCount=Convert.ToInt32(reader["CorrectCount"]), TotalQuestions=Convert.ToInt32(reader["TotalQuestions"]), SubmittedAt=DateTime.TryParse(reader["SubmittedAt"].ToString(), out var dt) ? dt : DateTime.Now, Details=reader["Details"]?.ToString() ?? "", DurationSpentSeconds=Convert.ToInt32(reader["DurationSpentSeconds"]), IsPublished=true });
            return list;
        }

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
                    SELECT Id, ExamId, ExamTitle, StudentName, Score, CorrectCount, TotalQuestions, SubmittedAt, Details, DurationSpentSeconds, IsPublished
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
                        TotalQuestions = reader["TotalQuestions"] != DBNull.Value ? Convert.ToInt32(reader["TotalQuestions"]) : 0,
                        DurationSpentSeconds = reader["DurationSpentSeconds"] != DBNull.Value ? Convert.ToInt32(reader["DurationSpentSeconds"]) : 0,
                        IsPublished = reader["IsPublished"] != DBNull.Value && Convert.ToInt32(reader["IsPublished"]) == 1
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
