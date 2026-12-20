using System;
using System.Collections.Generic;
using System.Linq;
using App.Database;
using App.Models;

namespace App.Services
{
    /// <summary>
    /// Öğrencinin teslim ettiği cevapları öğretmen bilgisayarındaki doğru cevaplarla puanlar.
    /// Öğrenci tarafından gönderilen puan, doğru sayısı ve süre bilgisine güvenilmez;
    /// hepsi burada veritabanındaki bilgilere göre yeniden hesaplanır.
    /// </summary>
    public class ExamGradingService
    {
        private readonly ExamService _examService = new ExamService();

        public ExamResult Grade(Exam exam, string studentName, IEnumerable<StudentAnswerRecord>? submittedAnswers, DateTime startedAt)
        {
            var questions = _examService.GetQuestionsForExam(exam.Id);
            var answersByQuestion = (submittedAnswers ?? Enumerable.Empty<StudentAnswerRecord>())
                .GroupBy(a => a.QuestionId)
                .ToDictionary(g => g.Key, g => g.Last().AnswerText ?? string.Empty);

            int correctCount = 0;
            double totalPoints = 0;
            double earnedPoints = 0;
            var details = new List<string>();
            var records = new List<StudentAnswerRecord>();

            for (int i = 0; i < questions.Count; i++)
            {
                var question = questions[i];
                double questionPoints = Math.Max(0, question.Points);
                totalPoints += questionPoints;
                answersByQuestion.TryGetValue(question.Id, out string? rawAnswer);
                rawAnswer ??= string.Empty;

                bool isCorrect;
                string recordedAnswer;
                int? codeSubmissionId = null;

                if (question.QuestionType == "Coding")
                {
                    var run = GetCodeRun(exam.Id, question.Id, studentName, rawAnswer);
                    double codePoints = Math.Clamp(run.Points, 0, questionPoints);
                    earnedPoints += codePoints;
                    // Kod sorusu tüm testleri geçtiyse doğru sayılır; karmaşıklık yalnızca puanı etkiler.
                    isCorrect = run.TotalTests > 0 && run.TestsPassed == run.TotalTests;
                    codeSubmissionId = run.SubmissionId;
                    recordedAnswer = string.IsNullOrWhiteSpace(rawAnswer)
                        ? "C kodu gönderilmedi"
                        : $"C kodu gönderildi • Test: {run.TestsPassed}/{run.TotalTests} • Puan: {codePoints:F2}/{questionPoints:F2}";
                    details.Add($"{i + 1}. Soru (C): Test {run.TestsPassed}/{run.TotalTests}, kod puanı {codePoints:F2}/{questionPoints:F2}");
                }
                else if (question.QuestionType == "Classic")
                {
                    string answer = rawAnswer.Trim();
                    isCorrect = IsClassicAnswerCorrect(answer, question.CorrectAnswer);
                    recordedAnswer = answer;
                    details.Add($"{i + 1}. Soru (Klasik): \"{answer}\" [{(isCorrect ? "Doğru" : "Yanlış")}]");
                }
                else
                {
                    string answer = rawAnswer.Trim();
                    isCorrect = answer.Length > 0 &&
                        answer.Equals(question.CorrectAnswer?.Trim(), StringComparison.OrdinalIgnoreCase);
                    recordedAnswer = answer;
                    details.Add($"{i + 1}. Soru (Test): Seçilen [{answer}] [{(isCorrect ? "Doğru" : "Yanlış")}]");
                }

                if (isCorrect)
                {
                    correctCount++;
                    if (question.QuestionType != "Coding")
                        earnedPoints += questionPoints;
                }

                records.Add(new StudentAnswerRecord
                {
                    QuestionId = question.Id,
                    QuestionNumber = i + 1,
                    AnswerText = recordedAnswer,
                    IsCorrect = isCorrect,
                    QuestionType = question.QuestionType,
                    CodeSubmissionId = codeSubmissionId
                });
            }

            DateTime now = DateTime.Now;
            return new ExamResult
            {
                ExamId = exam.Id,
                ExamTitle = exam.Title,
                StudentName = studentName,
                Score = totalPoints <= 0 ? 0 : earnedPoints * 100.0 / totalPoints,
                CorrectCount = correctCount,
                TotalQuestions = questions.Count,
                SubmittedAt = now,
                Details = string.Join(" | ", details),
                DurationSpentSeconds = Math.Max(0, (int)(now - startedAt).TotalSeconds),
                Answers = records
            };
        }

        /// <summary>
        /// Klasik soru eşleştirmesi: birebir veya boşluksuz eşleşme ya da öğrencinin cevabının
        /// beklenen anahtar ifadeyi bütün olarak içermesi doğru sayılır.
        /// Öğrencinin cevabının anahtarın bir parçası olması (ör. "merge sort" için "e") doğru sayılmaz.
        /// </summary>
        public static bool IsClassicAnswerCorrect(string studentAnswer, string? expectedAnswer)
        {
            string answer = studentAnswer?.Trim() ?? string.Empty;
            string expected = expectedAnswer?.Trim() ?? string.Empty;
            if (answer.Length == 0 || expected.Length == 0)
                return false;

            bool exactMatch = answer.Equals(expected, StringComparison.OrdinalIgnoreCase);
            bool noSpaceMatch = answer.Replace(" ", "").Equals(expected.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
            bool containsMatch = answer.Contains(expected, StringComparison.OrdinalIgnoreCase);
            return exactMatch || noSpaceMatch || containsMatch;
        }

        private sealed record CodeRun(double Points, int TestsPassed, int TotalTests, int? SubmissionId = null);

        /// <summary>
        /// Öğrencinin teslim ettiği kodun sunucuda en son çalıştırılmış sonucunu bulur.
        /// Teslim edilen kod hiç çalıştırılmamışsa (veya başka bir kodun sonucu varsa) puan verilmez.
        /// </summary>
        private static CodeRun GetCodeRun(int examId, int questionId, string studentName, string sourceCode)
        {
            if (string.IsNullOrWhiteSpace(sourceCode))
                return new CodeRun(0, 0, 0);

            using var connection = DatabaseHelper.GetConnection();
            using var command = connection.CreateCommand();
            command.CommandText = @"SELECT PointsAwarded, TestsPassed, TotalTests, Id FROM CodeSubmissions
                WHERE ExamId=$exam AND QuestionId=$question AND StudentName=$student AND SourceCode=$code
                ORDER BY Id DESC LIMIT 1;";
            command.Parameters.AddWithValue("$exam", examId);
            command.Parameters.AddWithValue("$question", questionId);
            command.Parameters.AddWithValue("$student", studentName);
            command.Parameters.AddWithValue("$code", sourceCode);
            using var reader = command.ExecuteReader();
            if (!reader.Read())
                return new CodeRun(0, 0, 0);
            return new CodeRun(reader.GetDouble(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3));
        }
    }
}
