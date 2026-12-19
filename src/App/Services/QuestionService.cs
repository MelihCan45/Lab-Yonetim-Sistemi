using App.Database;
using App.Models;
using Microsoft.Data.Sqlite;
using System.Collections.Generic;
using System.Linq;
using System;

namespace App.Services
{
    public class QuestionService
    {

        /// <summary>
        /// C kodlama sorusunu, değerlendirme ayarlarını ve test caselerini tek transaction içinde kaydeder.
        /// Herhangi bir adım başarısız olursa tüm kayıt geri alınır.
        /// </summary>
        public int AddCodingQuestion(Question question, CodingQuestionSettings settings, List<CodingTestCase> testCases)
        {
            if (question == null) throw new ArgumentNullException(nameof(question));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (testCases == null || testCases.Count == 0)
                throw new ArgumentException("En az bir test senaryosu tanımlanmalıdır.", nameof(testCases));

            using var connection = DatabaseHelper.GetConnection();
            using var transaction = connection.BeginTransaction();

            try
            {
                using var questionCommand = connection.CreateCommand();
                questionCommand.Transaction = transaction;
                questionCommand.CommandText = @"
                    INSERT INTO Questions
                    (QuestionText, Category, QuestionType, OptionA, OptionB, OptionC, OptionD, CorrectAnswer, Points)
                    VALUES ($text, $category, 'Coding', '', '', '', '', '', $points);";
                questionCommand.Parameters.AddWithValue("$text", question.QuestionText.Trim());
                questionCommand.Parameters.AddWithValue("$category", question.Category?.Trim() ?? string.Empty);
                questionCommand.Parameters.AddWithValue("$points", question.Points);
                questionCommand.ExecuteNonQuery();
                using var idCommand = connection.CreateCommand();
                idCommand.Transaction = transaction;
                idCommand.CommandText = "SELECT last_insert_rowid();";
                int questionId = Convert.ToInt32(idCommand.ExecuteScalar());

                using var settingsCommand = connection.CreateCommand();
                settingsCommand.Transaction = transaction;
                settingsCommand.CommandText = @"
                    INSERT INTO CodingQuestionSettings
                    (QuestionId, ExpectedTimeComplexity, ExpectedSpaceComplexity, TimeLimitSeconds, MemoryLimitMb, TestCaseWeight, ComplexityWeight)
                    VALUES ($id, $time, $space, $timeLimit, $memoryLimit, $testWeight, $complexityWeight);";
                settingsCommand.Parameters.AddWithValue("$id", questionId);
                settingsCommand.Parameters.AddWithValue("$time", settings.ExpectedTimeComplexity);
                settingsCommand.Parameters.AddWithValue("$space", settings.ExpectedSpaceComplexity);
                settingsCommand.Parameters.AddWithValue("$timeLimit", settings.TimeLimitSeconds);
                settingsCommand.Parameters.AddWithValue("$memoryLimit", settings.MemoryLimitMb);
                settingsCommand.Parameters.AddWithValue("$testWeight", settings.TestCaseWeight);
                settingsCommand.Parameters.AddWithValue("$complexityWeight", settings.ComplexityWeight);
                settingsCommand.ExecuteNonQuery();

                foreach (var testCase in testCases)
                {
                    using var testCommand = connection.CreateCommand();
                    testCommand.Transaction = transaction;
                    testCommand.CommandText = @"
                        INSERT INTO CodingTestCases (QuestionId, Input, ExpectedOutput, IsHidden)
                        VALUES ($questionId, $input, $output, $hidden);";
                    testCommand.Parameters.AddWithValue("$questionId", questionId);
                    testCommand.Parameters.AddWithValue("$input", testCase.Input);
                    testCommand.Parameters.AddWithValue("$output", testCase.ExpectedOutput);
                    testCommand.Parameters.AddWithValue("$hidden", testCase.IsHidden ? 1 : 0);
                    testCommand.ExecuteNonQuery();
                }

                transaction.Commit();
                return questionId;
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }

        public bool IsQuestionInExam(int examId, int questionId)
        {
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM ExamQuestions WHERE ExamId=$exam AND QuestionId=$question;";
            command.Parameters.AddWithValue("$exam", examId);
            command.Parameters.AddWithValue("$question", questionId);
            return Convert.ToInt32(command.ExecuteScalar()) > 0;
        }

        public CodingQuestionSettings? GetCodingQuestionSettings(int questionId)
        {
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = @"SELECT QuestionId, ExpectedTimeComplexity, ExpectedSpaceComplexity,
                TimeLimitSeconds, MemoryLimitMb, TestCaseWeight, ComplexityWeight
                FROM CodingQuestionSettings WHERE QuestionId = $id;";
            command.Parameters.AddWithValue("$id", questionId);
            using var reader = command.ExecuteReader();
            if (!reader.Read()) return null;
            return new CodingQuestionSettings
            {
                QuestionId = reader.GetInt32(0),
                ExpectedTimeComplexity = reader.GetString(1),
                ExpectedSpaceComplexity = reader.GetString(2),
                TimeLimitSeconds = reader.GetInt32(3),
                MemoryLimitMb = reader.GetInt32(4),
                TestCaseWeight = reader.GetDouble(5),
                ComplexityWeight = reader.GetDouble(6)
            };
        }

        public List<CodingTestCase> GetCodingTestCases(int questionId, bool includeHidden = false)
        {
            var cases = new List<CodingTestCase>();
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = @"SELECT Id, QuestionId, Input, ExpectedOutput, IsHidden
                FROM CodingTestCases WHERE QuestionId = $id" + (includeHidden ? "" : " AND IsHidden = 0") + " ORDER BY Id;";
            command.Parameters.AddWithValue("$id", questionId);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                cases.Add(new CodingTestCase
                {
                    Id = reader.GetInt32(0),
                    QuestionId = reader.GetInt32(1),
                    Input = reader.GetString(2),
                    ExpectedOutput = reader.GetString(3),
                    IsHidden = reader.GetInt32(4) == 1
                });
            }
            return cases;
        }

        public bool AddQuestion(Question question)
        {
            using var connection = DatabaseHelper.GetConnection();
            var command = connection.CreateCommand();

            command.CommandText = @"
                INSERT INTO Questions (QuestionText, Category, QuestionType, OptionA, OptionB, OptionC, OptionD, CorrectAnswer, Points)
                VALUES ($text, $category, $type, $optA, $optB, $optC, $optD, $correct, $points);
            ";

            command.Parameters.AddWithValue("$text", question.QuestionText);
            command.Parameters.AddWithValue("$category", question.Category);
            command.Parameters.AddWithValue("$type", question.QuestionType);
            command.Parameters.AddWithValue("$optA", question.OptionA);
            command.Parameters.AddWithValue("$optB", question.OptionB);
            command.Parameters.AddWithValue("$optC", question.OptionC);
            command.Parameters.AddWithValue("$optD", question.OptionD);
            command.Parameters.AddWithValue("$correct", question.CorrectAnswer);
            command.Parameters.AddWithValue("$points", question.Points);

            return command.ExecuteNonQuery() > 0;
        }

        public List<Question> GetAllQuestions()
        {
            var list = new List<Question>();
            using var connection = DatabaseHelper.GetConnection();
            var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT q.Id, q.QuestionText, q.Category, q.QuestionType,
                       q.OptionA, q.OptionB, q.OptionC, q.OptionD, q.CorrectAnswer, q.Points,
                       COALESCE(c.ExpectedTimeComplexity, ''), COALESCE(c.ExpectedSpaceComplexity, '')
                FROM Questions q
                LEFT JOIN CodingQuestionSettings c ON c.QuestionId = q.Id
                ORDER BY q.Id DESC;";

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new Question
                {
                    Id = reader.GetInt32(0),
                    QuestionText = reader.IsDBNull(1) ? "" : reader.GetString(1),
                    Category = reader.IsDBNull(2) ? "" : reader.GetString(2),
                    QuestionType = reader.IsDBNull(3) ? "" : reader.GetString(3),
                    OptionA = reader.IsDBNull(4) ? "" : reader.GetString(4),
                    OptionB = reader.IsDBNull(5) ? "" : reader.GetString(5),
                    OptionC = reader.IsDBNull(6) ? "" : reader.GetString(6),
                    OptionD = reader.IsDBNull(7) ? "" : reader.GetString(7),
                    CorrectAnswer = reader.IsDBNull(8) ? "" : reader.GetString(8),
                    Points = reader.IsDBNull(9) ? 10 : reader.GetDouble(9),
                    ExpectedTimeComplexity = reader.IsDBNull(10) ? "" : reader.GetString(10),
                    ExpectedSpaceComplexity = reader.IsDBNull(11) ? "" : reader.GetString(11)
                });
            }

            return list;
        }

        public Question? GetQuestionById(int id)
        {
            return GetAllQuestions().FirstOrDefault(q => q.Id == id);
        }

        /// <summary>
        /// Çoktan seçmeli veya klasik bir soruyu günceller. Soru türü değiştirilmez.
        /// </summary>
        public bool UpdateQuestion(Question question)
        {
            if (question == null) throw new ArgumentNullException(nameof(question));

            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = @"
                UPDATE Questions
                SET QuestionText=$text, Category=$category, OptionA=$optA, OptionB=$optB,
                    OptionC=$optC, OptionD=$optD, CorrectAnswer=$correct, Points=$points
                WHERE Id=$id AND QuestionType <> 'Coding';";
            command.Parameters.AddWithValue("$text", question.QuestionText.Trim());
            command.Parameters.AddWithValue("$category", question.Category?.Trim() ?? string.Empty);
            command.Parameters.AddWithValue("$optA", question.OptionA ?? string.Empty);
            command.Parameters.AddWithValue("$optB", question.OptionB ?? string.Empty);
            command.Parameters.AddWithValue("$optC", question.OptionC ?? string.Empty);
            command.Parameters.AddWithValue("$optD", question.OptionD ?? string.Empty);
            command.Parameters.AddWithValue("$correct", question.CorrectAnswer ?? string.Empty);
            command.Parameters.AddWithValue("$points", question.Points);
            command.Parameters.AddWithValue("$id", question.Id);
            return command.ExecuteNonQuery() > 0;
        }

        /// <summary>
        /// C kodlama sorusunu, ayarlarını ve test caselerini tek transaction içinde günceller.
        /// Eski test caseleri silinip yenileri yazılır; bir adım başarısız olursa hiçbir şey değişmez.
        /// </summary>
        public bool UpdateCodingQuestion(Question question, CodingQuestionSettings settings, List<CodingTestCase> testCases)
        {
            if (question == null) throw new ArgumentNullException(nameof(question));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (testCases == null || testCases.Count == 0)
                throw new ArgumentException("En az bir test senaryosu tanımlanmalıdır.", nameof(testCases));

            using var connection = DatabaseHelper.GetConnection();
            using var transaction = connection.BeginTransaction();
            try
            {
                using (var questionCommand = connection.CreateCommand())
                {
                    questionCommand.Transaction = transaction;
                    questionCommand.CommandText = @"
                        UPDATE Questions SET QuestionText=$text, Category=$category, Points=$points
                        WHERE Id=$id AND QuestionType='Coding';";
                    questionCommand.Parameters.AddWithValue("$text", question.QuestionText.Trim());
                    questionCommand.Parameters.AddWithValue("$category", question.Category?.Trim() ?? string.Empty);
                    questionCommand.Parameters.AddWithValue("$points", question.Points);
                    questionCommand.Parameters.AddWithValue("$id", question.Id);
                    if (questionCommand.ExecuteNonQuery() == 0)
                    {
                        transaction.Rollback();
                        return false;
                    }
                }

                using (var settingsCommand = connection.CreateCommand())
                {
                    settingsCommand.Transaction = transaction;
                    settingsCommand.CommandText = @"
                        INSERT INTO CodingQuestionSettings
                        (QuestionId, ExpectedTimeComplexity, ExpectedSpaceComplexity, TimeLimitSeconds, MemoryLimitMb, TestCaseWeight, ComplexityWeight)
                        VALUES ($id, $time, $space, $timeLimit, $memoryLimit, $testWeight, $complexityWeight)
                        ON CONFLICT(QuestionId) DO UPDATE SET
                            ExpectedTimeComplexity=excluded.ExpectedTimeComplexity,
                            ExpectedSpaceComplexity=excluded.ExpectedSpaceComplexity,
                            TimeLimitSeconds=excluded.TimeLimitSeconds,
                            MemoryLimitMb=excluded.MemoryLimitMb,
                            TestCaseWeight=excluded.TestCaseWeight,
                            ComplexityWeight=excluded.ComplexityWeight;";
                    settingsCommand.Parameters.AddWithValue("$id", question.Id);
                    settingsCommand.Parameters.AddWithValue("$time", settings.ExpectedTimeComplexity);
                    settingsCommand.Parameters.AddWithValue("$space", settings.ExpectedSpaceComplexity);
                    settingsCommand.Parameters.AddWithValue("$timeLimit", settings.TimeLimitSeconds);
                    settingsCommand.Parameters.AddWithValue("$memoryLimit", settings.MemoryLimitMb);
                    settingsCommand.Parameters.AddWithValue("$testWeight", settings.TestCaseWeight);
                    settingsCommand.Parameters.AddWithValue("$complexityWeight", settings.ComplexityWeight);
                    settingsCommand.ExecuteNonQuery();
                }

                using (var deleteCommand = connection.CreateCommand())
                {
                    deleteCommand.Transaction = transaction;
                    deleteCommand.CommandText = "DELETE FROM CodingTestCases WHERE QuestionId=$id;";
                    deleteCommand.Parameters.AddWithValue("$id", question.Id);
                    deleteCommand.ExecuteNonQuery();
                }

                foreach (var testCase in testCases)
                {
                    using var testCommand = connection.CreateCommand();
                    testCommand.Transaction = transaction;
                    testCommand.CommandText = @"
                        INSERT INTO CodingTestCases (QuestionId, Input, ExpectedOutput, IsHidden)
                        VALUES ($questionId, $input, $output, $hidden);";
                    testCommand.Parameters.AddWithValue("$questionId", question.Id);
                    testCommand.Parameters.AddWithValue("$input", testCase.Input);
                    testCommand.Parameters.AddWithValue("$output", testCase.ExpectedOutput);
                    testCommand.Parameters.AddWithValue("$hidden", testCase.IsHidden ? 1 : 0);
                    testCommand.ExecuteNonQuery();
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

        /// <summary>Sorunun kullanıldığı sınavların adlarını getirir (silmeden önce kontrol için).</summary>
        public List<string> GetExamTitlesUsingQuestion(int questionId)
        {
            var titles = new List<string>();
            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = @"SELECT e.Title FROM ExamQuestions eq
                INNER JOIN Exams e ON e.Id = eq.ExamId WHERE eq.QuestionId = $id ORDER BY e.Id;";
            command.Parameters.AddWithValue("$id", questionId);
            using var reader = command.ExecuteReader();
            while (reader.Read()) titles.Add(reader.GetString(0));
            return titles;
        }

        public bool DeleteQuestion(int id)
        {
            using var connection = DatabaseHelper.GetConnection();
            var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Questions WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", id);

            return command.ExecuteNonQuery() > 0;
        }
    }
}