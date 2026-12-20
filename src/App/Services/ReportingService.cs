using App.Database;
using App.Models;
using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace App.Services
{
    /// <summary>Raporlar mevcut ExamResults kayıtlarından hesaplanır; kaynak veriler değiştirilmez.</summary>
    public class ReportingService
    {
        private readonly ExamService _examService = new();

        public ReportSummary GetOverallSummary(double passThreshold = 50)
            => BuildSummary(_examService.GetAllExamResults(), "Tüm Sınavlar", passThreshold);

        public List<ReportSummary> GetExamSummaries(double passThreshold = 50)
        {
            var summaries = new List<ReportSummary>();
            using var c = DatabaseHelper.GetConnection();
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"SELECT e.Id, e.Title, e.Status, e.CreatedAt,
                       COUNT(r.Id) AS SubmissionCount,
                       COUNT(DISTINCT r.StudentName) AS StudentCount,
                       COALESCE(AVG(r.Score), 0) AS AverageScore,
                       COALESCE(SUM(CASE WHEN r.Score >= $threshold THEN 1 ELSE 0 END), 0) AS PassedCount,
                       COALESCE(MAX(r.Score), 0) AS HighestScore,
                       COALESCE(MIN(r.Score), 0) AS LowestScore
                FROM Exams e LEFT JOIN ExamResults r ON r.ExamId=e.Id
                GROUP BY e.Id, e.Title, e.Status, e.CreatedAt
                ORDER BY e.Id DESC;";
            cmd.Parameters.AddWithValue("$threshold", passThreshold);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                int submissions = Convert.ToInt32(reader["SubmissionCount"]);
                summaries.Add(new ReportSummary
                {
                    ExamId = Convert.ToInt32(reader["Id"]),
                    ExamTitle = reader["Title"]?.ToString() ?? "Adsız sınav",
                    ExamStatus = reader["Status"]?.ToString() ?? "Bilinmiyor",
                    CreatedAt = reader["CreatedAt"]?.ToString() ?? string.Empty,
                    SubmissionCount = submissions,
                    StudentCount = Convert.ToInt32(reader["StudentCount"]),
                    AverageScore = Convert.ToDouble(reader["AverageScore"]),
                    PassRate = submissions == 0 ? 0 : Convert.ToInt32(reader["PassedCount"]) * 100.0 / submissions,
                    HighestScore = Convert.ToDouble(reader["HighestScore"]),
                    LowestScore = Convert.ToDouble(reader["LowestScore"])
                });
            }
            return summaries;
        }

        public List<ExamResult> GetStudentHistory(string studentName)
            => _examService.GetResultsByStudent(studentName);

        public void SaveStudentAnswers(int examId, string studentName, List<Question> questions)
        {
            using var c = DatabaseHelper.GetConnection();
            using var tx = c.BeginTransaction();
            try
            {
                for (int i = 0; i < questions.Count; i++)
                {
                    var q = questions[i];
                    string answer = q.StudentAnswer?.Trim() ?? string.Empty;
                    bool correct = !string.Equals(q.QuestionType, "Coding", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(answer)
                        && (string.Equals(answer, q.CorrectAnswer?.Trim(), StringComparison.OrdinalIgnoreCase)
                            || (q.QuestionType == "Classic" && answer.Replace(" ", "").Equals((q.CorrectAnswer ?? "").Trim().Replace(" ", ""), StringComparison.OrdinalIgnoreCase)));
                    using var cmd = c.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = @"INSERT INTO StudentAnswers
                        (ExamId, StudentName, QuestionId, QuestionNumber, AnswerText, IsCorrect, SubmittedAt)
                        VALUES ($exam, $student, $question, $number, $answer, $correct, $date);";
                    cmd.Parameters.AddWithValue("$exam", examId);
                    cmd.Parameters.AddWithValue("$student", studentName);
                    cmd.Parameters.AddWithValue("$question", q.Id);
                    cmd.Parameters.AddWithValue("$number", i + 1);
                    cmd.Parameters.AddWithValue("$answer", answer);
                    cmd.Parameters.AddWithValue("$correct", correct ? 1 : 0);
                    cmd.Parameters.AddWithValue("$date", DateTime.Now.ToString("O"));
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
            catch { tx.Rollback(); throw; }
        }

        public List<ExamResult> GetResultsForExam(int examId)
            => _examService.GetAllExamResults().Where(x => x.ExamId == examId)
                .OrderByDescending(x => x.Score).ThenBy(x => x.StudentName).ToList();

        public List<string> GetQuestionPerformance(int examId)
        {
            var output = new List<string>();
            using var c = DatabaseHelper.GetConnection();
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"SELECT a.QuestionNumber, q.QuestionText,
                       COUNT(*) AS AnswerCount,
                       SUM(CASE WHEN a.IsCorrect=1 THEN 1 ELSE 0 END) AS CorrectCount
                FROM StudentAnswers a
                LEFT JOIN Questions q ON q.Id=a.QuestionId
                WHERE a.ExamId=$exam
                GROUP BY a.QuestionId, a.QuestionNumber, q.QuestionText
                ORDER BY a.QuestionNumber;";
            cmd.Parameters.AddWithValue("$exam", examId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                int number = reader.IsDBNull(0) ? output.Count + 1 : Convert.ToInt32(reader.GetValue(0));
                string title = reader.IsDBNull(1) ? "Soru metni bulunamadı" : reader.GetString(1);
                int total = Convert.ToInt32(reader.GetValue(2));
                int correct = reader.IsDBNull(3) ? 0 : Convert.ToInt32(reader.GetValue(3));
                if (title.Length > 100) title = title.Substring(0, 97) + "...";
                double rate = total == 0 ? 0 : correct * 100.0 / total;
                output.Add($"Soru {number}  •  Başarı: %{rate:F0}  •  Doğru: {correct}/{total}\n{title}");
            }
            return output;
        }

        public List<string> GetCodeAnalysisPerformance(int examId)
        {
            var output = new List<string>();
            using var c = DatabaseHelper.GetConnection();
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"SELECT cs.StudentName, q.QuestionText, cs.CompileStatus,
                       COUNT(tr.Id) AS TestCount,
                       COALESCE(SUM(CASE WHEN tr.Passed=1 THEN 1 ELSE 0 END), 0) AS PassedCount,
                       COALESCE(ca.EstimatedTimeComplexity, 'Ölçüm yok'),
                       COALESCE(ca.EstimatedSpaceComplexity, 'Ölçüm yok'),
                       COALESCE(ca.ExecutionMilliseconds, 0), COALESCE(ca.MemoryBytes, 0)
                FROM CodeSubmissions cs
                LEFT JOIN Questions q ON q.Id=cs.QuestionId
                LEFT JOIN TestCaseResults tr ON tr.SubmissionId=cs.Id
                LEFT JOIN CodeAnalysis ca ON ca.SubmissionId=cs.Id
                WHERE cs.ExamId=$exam
                  AND cs.Id = (SELECT MAX(latest.Id) FROM CodeSubmissions latest
                      WHERE latest.ExamId=cs.ExamId AND latest.QuestionId=cs.QuestionId AND latest.StudentName=cs.StudentName)
                GROUP BY cs.Id, cs.StudentName, q.QuestionText, cs.CompileStatus,
                         ca.EstimatedTimeComplexity, ca.EstimatedSpaceComplexity,
                         ca.ExecutionMilliseconds, ca.MemoryBytes
                ORDER BY cs.SubmittedAt DESC;";
            cmd.Parameters.AddWithValue("$exam", examId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                string student = reader.IsDBNull(0) ? "Öğrenci" : reader.GetString(0);
                string question = reader.IsDBNull(1) ? "C sorusu" : reader.GetString(1);
                if (question.Length > 75) question = question[..72] + "...";
                string status = reader.IsDBNull(2) ? "Bilinmiyor" : reader.GetString(2);
                int total = Convert.ToInt32(reader.GetValue(3));
                int passed = Convert.ToInt32(reader.GetValue(4));
                string time = reader.IsDBNull(5) ? "Ölçüm yok" : reader.GetString(5);
                string space = reader.IsDBNull(6) ? "Ölçüm yok" : reader.GetString(6);
                double ms = Convert.ToDouble(reader.GetValue(7));
                long bytes = Convert.ToInt64(reader.GetValue(8));
                output.Add($"{student} • {status} • Test: {passed}/{total} • Zaman: {time} • Bellek: {space} • Ortalama: {ms:F3} ms • Tepe bellek: {bytes / 1024.0:F0} KB\n{question}");
            }
            return output;
        }

        /// <summary>
        /// Bir öğrencinin bir sınavdaki her cevabını, doğru cevabı, aldığı puanı ve puanın nedenini getirir.
        /// Kodlama sorularında puanlanan kod, derleme çıktısı, test sonuçları ve karmaşıklık karşılaştırması da eklenir.
        /// </summary>
        // forStudent: öğrenciye gönderilecek sürüm; gizli testlerin girdisi, beklenen çıktısı
        // ve programın o testteki çıktısı gösterilmez, yalnızca geçti/kaldı bilgisi verilir.
        public List<AnswerDetail> GetAnswerDetails(int examId, string studentName, bool forStudent = false)
        {
            var details = new List<AnswerDetail>();
            var questions = _examService.GetQuestionsForExam(examId).ToDictionary(q => q.Id);
            var questionService = new QuestionService();

            using var c = DatabaseHelper.GetConnection();
            var answers = new List<(int? QuestionId, int Number, string Answer, bool Correct, int? SubmissionId)>();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = @"SELECT QuestionId, QuestionNumber, AnswerText, IsCorrect, CodeSubmissionId FROM StudentAnswers
                    WHERE ExamId=$exam AND StudentName=$student ORDER BY QuestionNumber;";
                cmd.Parameters.AddWithValue("$exam", examId);
                cmd.Parameters.AddWithValue("$student", studentName);
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                    answers.Add((reader.IsDBNull(0) ? null : reader.GetInt32(0), reader.IsDBNull(1) ? answers.Count + 1 : reader.GetInt32(1),
                        reader.IsDBNull(2) ? "" : reader.GetString(2), !reader.IsDBNull(3) && reader.GetInt32(3) == 1,
                        reader.IsDBNull(4) ? null : reader.GetInt32(4)));
            }

            foreach (var a in answers)
            {
                questions.TryGetValue(a.QuestionId ?? -1, out var q);
                var d = new AnswerDetail
                {
                    QuestionNumber = a.Number,
                    QuestionText = q?.QuestionText ?? "(Soru silinmiş)",
                    QuestionType = q?.QuestionType ?? "",
                    IsCorrect = a.Correct,
                    PointsPossible = q?.Points ?? 0,
                    StudentAnswer = a.Answer
                };

                if (q == null)
                {
                    d.Explanation = "Bu soru artık soru bankasında olmadığı için ayrıntı gösterilemiyor.";
                }
                else if (q.QuestionType != "Coding")
                {
                    d.CorrectAnswer = q.CorrectAnswer;
                    d.PointsEarned = a.Correct ? q.Points : 0;
                    if (string.IsNullOrWhiteSpace(a.Answer)) d.StudentAnswer = "(boş bırakıldı)";
                    d.Explanation = q.QuestionType == "Classic"
                        ? (a.Correct
                            ? "Cevap, anahtar ifadeyle eşleştiği veya onu içerdiği için doğru sayıldı."
                            : "Cevap anahtar ifadeyi içermediği için yanlış sayıldı. (Kural: birebir/boşluksuz eşleşme ya da anahtarı bütün olarak içerme.)")
                        : (a.Correct ? "Seçilen şık cevap anahtarıyla aynı." : "Seçilen şık cevap anahtarından farklı.");
                }
                else
                {
                    FillCodeDetail(c, d, q, examId, studentName, a.SubmissionId, questionService, forStudent);
                }
                details.Add(d);
            }
            return details;
        }

        private static void FillCodeDetail(Microsoft.Data.Sqlite.SqliteConnection c, AnswerDetail d, Question q, int examId, string studentName, int? submissionId, QuestionService questionService, bool forStudent)
        {
            // Puanlanan çalıştırma kayıtlıysa o, değilse (eski kayıtlar) öğrencinin son çalıştırması gösterilir.
            using var cmd = c.CreateCommand();
            cmd.CommandText = submissionId.HasValue
                ? "SELECT Id, SourceCode, CompileStatus, PointsAwarded, TestsPassed, TotalTests, COALESCE(CompileOutput,'') FROM CodeSubmissions WHERE Id=$id;"
                : @"SELECT Id, SourceCode, CompileStatus, PointsAwarded, TestsPassed, TotalTests, COALESCE(CompileOutput,'') FROM CodeSubmissions
                    WHERE ExamId=$exam AND QuestionId=$question AND StudentName=$student ORDER BY Id DESC LIMIT 1;";
            cmd.Parameters.AddWithValue("$id", submissionId ?? 0);
            cmd.Parameters.AddWithValue("$exam", examId);
            cmd.Parameters.AddWithValue("$question", q.Id);
            cmd.Parameters.AddWithValue("$student", studentName);
            long id; string status, compileOutput; double points; int passed, total;
            using (var r = cmd.ExecuteReader())
            {
                if (!r.Read())
                {
                    d.StudentAnswer = "(kod gönderilmedi)";
                    d.Explanation = "Bu soru için kod gönderilmediği veya kod hiç çalıştırılmadığı için puan verilmedi.";
                    return;
                }
                id = r.GetInt64(0); d.SourceCode = r.GetString(1); status = r.GetString(2); points = r.GetDouble(3);
                passed = r.GetInt32(4); total = r.GetInt32(5); compileOutput = r.GetString(6);
            }
            bool graded = submissionId.HasValue;
            d.PointsEarned = Math.Clamp(points, 0, q.Points);
            d.StudentAnswer = graded ? "Teslim edilen kod:" : "Son çalıştırılan kod (bu kayıtta puanlanan kod işaretli değil):";
            var lines = new List<string>();

            if (status == "CompileFailed")
            {
                lines.Add("Derleme: BAŞARISIZ. Kod derlenemediği için testler çalıştırılmadı ve puan verilmedi.");
                if (!string.IsNullOrWhiteSpace(compileOutput)) lines.Add("Derleyici mesajı: " + (compileOutput.Length > 800 ? compileOutput[..800] + "…" : compileOutput));
                d.Explanation = string.Join("\n", lines);
                return;
            }

            lines.Add($"Derleme: başarılı. Testler: {passed}/{total} geçti.");
            using (var t = c.CreateCommand())
            {
                t.CommandText = @"SELECT tr.Passed, tr.ExecutionMilliseconds, COALESCE(tr.ErrorMessage,''), COALESCE(tr.ActualOutput,''),
                        COALESCE(tc.Input,''), COALESCE(tc.ExpectedOutput,''), COALESCE(tc.IsHidden,1)
                    FROM TestCaseResults tr LEFT JOIN CodingTestCases tc ON tc.Id = tr.TestCaseId
                    WHERE tr.SubmissionId=$id ORDER BY tr.Id;";
                t.Parameters.AddWithValue("$id", id);
                using var r = t.ExecuteReader();
                int n = 0;
                while (r.Read())
                {
                    n++;
                    string Short(string v) { v = v.Replace("\r", "").Replace("\n", " ⏎ ").Trim(); return v.Length > 60 ? v[..60] + "…" : v; }
                    bool ok = r.GetInt32(0) == 1;
                    bool hideData = forStudent && r.GetInt32(6) == 1;
                    string line = hideData
                        ? $"  Test {n} (gizli): {(ok ? "GEÇTİ" : "KALDI")}"
                        : $"  Test {n}: {(ok ? "GEÇTİ" : "KALDI")} • girdi: {Short(r.GetString(4))} • beklenen: {Short(r.GetString(5))}";
                    if (!ok && hideData)
                    {
                        string err = r.GetString(2);
                        if (!string.IsNullOrWhiteSpace(err)) line += $" • {err}";
                    }
                    else if (!ok)
                    {
                        if (!string.IsNullOrWhiteSpace(r.GetString(3))) line += $" • programın çıktısı: {Short(r.GetString(3))}";
                        if (!string.IsNullOrWhiteSpace(r.GetString(2))) line += $" • {r.GetString(2)}";
                    }
                    line += $" • {r.GetDouble(1):0.##} ms";
                    lines.Add(line);
                }
            }

            string time = "", space = "";
            using (var a = c.CreateCommand())
            {
                a.CommandText = "SELECT COALESCE(EstimatedTimeComplexity,''), COALESCE(EstimatedSpaceComplexity,'') FROM CodeAnalysis WHERE SubmissionId=$id LIMIT 1;";
                a.Parameters.AddWithValue("$id", id);
                using var r = a.ExecuteReader();
                if (r.Read()) { time = r.GetString(0); space = r.GetString(1); }
            }

            var settings = questionService.GetCodingQuestionSettings(q.Id) ?? new CodingQuestionSettings();
            bool timeMeasured = CodeExecutionService.IsMeasuredComplexity(time);
            bool spaceMeasured = CodeExecutionService.IsMeasuredComplexity(space);
            bool timeOk = timeMeasured && CodeExecutionService.ComplexityEquals(time, settings.ExpectedTimeComplexity);
            bool spaceOk = spaceMeasured && CodeExecutionService.ComplexityEquals(space, settings.ExpectedSpaceComplexity);
            lines.Add($"Zaman karmaşıklığı: tahmini {(string.IsNullOrWhiteSpace(time) ? "ölçülmedi" : time)}, beklenen {settings.ExpectedTimeComplexity} → " +
                (timeMeasured ? (timeOk ? "uyuyor ✓" : "uymuyor ✗") : "ölçülemediği için puanlamaya katılmadı"));
            lines.Add($"Bellek karmaşıklığı: tahmini {(string.IsNullOrWhiteSpace(space) ? "ölçülmedi" : space)}, beklenen {settings.ExpectedSpaceComplexity} → " +
                (spaceMeasured ? (spaceOk ? "uyuyor ✓" : "uymuyor ✗") : "ölçülemediği için puanlamaya katılmadı"));

            double ratio = total == 0 ? 0 : (double)passed / total;
            int measured = (timeMeasured ? 1 : 0) + (spaceMeasured ? 1 : 0);
            if (measured == 0)
            {
                lines.Add($"Puan: karmaşıklık ölçülemediği için puanın tamamı testlerden verildi → {passed}/{total} test × {q.Points:0.##} = {q.Points * ratio:0.##} puan.");
            }
            else
            {
                double testPart = q.Points * ratio * settings.TestCaseWeight / 100.0;
                double complexityRatio = ((timeOk ? 1 : 0) + (spaceOk ? 1 : 0)) / (double)measured;
                double complexityPart = q.Points * complexityRatio * settings.ComplexityWeight / 100.0;
                lines.Add($"Puan: testler (%{settings.TestCaseWeight:0.##} ağırlık) {testPart:0.##} + karmaşıklık (%{settings.ComplexityWeight:0.##} ağırlık) {complexityPart:0.##} = {testPart + complexityPart:0.##} / {q.Points:0.##}.");
            }
            if (!graded && !forStudent) lines.Add("Not: Bu kayıtta öğrencinin teslimde puanlanan çalıştırması işaretli değil (eski sürüm); gösterilen kod son çalıştırmadır.");
            d.Explanation = string.Join("\n", lines);
        }

        public List<string> GetScoreDistribution(int examId)
        {
            var rows = GetResultsForExam(examId);
            var ranges = new[] { (0, 20, "0–19"), (20, 40, "20–39"), (40, 60, "40–59"), (60, 80, "60–79"), (80, 101, "80–100") };
            return ranges.Select(r =>
            {
                int count = rows.Count(x => x.Score >= r.Item1 && x.Score < r.Item2);
                double percent = rows.Count == 0 ? 0 : count * 100.0 / rows.Count;
                return $"{r.Item3} puan  •  {count} öğrenci  •  %{percent:F0}";
            }).ToList();
        }

        public List<string> GetQuestionPerformance()
        {
            var output = new List<string>();
            using var c = DatabaseHelper.GetConnection();
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"SELECT q.QuestionText, COUNT(a.Id), SUM(CASE WHEN a.IsCorrect=1 THEN 1 ELSE 0 END)
                FROM StudentAnswers a LEFT JOIN Questions q ON q.Id=a.QuestionId
                GROUP BY a.QuestionId, q.QuestionText ORDER BY q.QuestionText;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                int total = reader.GetInt32(1);
                int correct = reader.IsDBNull(2) ? 0 : reader.GetInt32(2);
                string title = reader.IsDBNull(0) ? "Silinmiş soru" : reader.GetString(0);
                if (title.Length > 90) title = title.Substring(0, 87) + "...";
                output.Add($"{title} | Yanıt: {total} | Doğru: {correct} | Başarı: %{(total == 0 ? 0 : correct * 100.0 / total):F1}");
            }
            return output;
        }

        public List<ExamResult> GetStudentSummaries()
        {
            return _examService.GetAllExamResults()
                .GroupBy(x => x.StudentName)
                .Select(g => new ExamResult
                {
                    StudentName = g.Key,
                    ExamTitle = "Sınav sayısı: " + g.Count(),
                    Score = g.Average(x => x.Score),
                    CorrectCount = g.Sum(x => x.CorrectCount),
                    TotalQuestions = g.Sum(x => x.TotalQuestions),
                    SubmittedAt = g.Max(x => x.SubmittedAt)
                })
                .OrderByDescending(x => x.Score)
                .ToList();
        }

        private static ReportSummary BuildSummary(List<ExamResult> rows, string title, double threshold)
        {
            if (rows.Count == 0) return new ReportSummary { ExamTitle = title };
            return new ReportSummary
            {
                ExamTitle = title,
                SubmissionCount = rows.Count,
                StudentCount = rows.Select(x => x.StudentName).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                AverageScore = rows.Average(x => x.Score),
                PassRate = rows.Count(x => x.Score >= threshold) * 100.0 / rows.Count,
                HighestScore = rows.Max(x => x.Score),
                LowestScore = rows.Min(x => x.Score)
            };
        }

        /// <summary>Excel tarafından açılabilen UTF-8 BOM'lu CSV raporu üretir.</summary>
        public string ExportResultsCsv(string? destinationPath = null)
        {
            var rows = _examService.GetAllExamResults();
            destinationPath ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                $"LabYonetim_SinavRaporu_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            var sb = new StringBuilder();
            sb.AppendLine("Öğrenci;Sınav;Puan;Doğru Sayısı;Toplam Soru;Sınavda Geçirilen Süre (sn);Teslim Tarihi;Yanıt Detayları");
            foreach (var r in rows)
                sb.AppendLine(string.Join(";", Csv(r.StudentName), Csv(r.ExamTitle), r.Score.ToString("F2", CultureInfo.InvariantCulture),
                    r.CorrectCount, r.TotalQuestions, r.DurationSpentSeconds, Csv(r.SubmittedAt.ToString("dd.MM.yyyy HH:mm:ss")), Csv(r.Details)));
            File.WriteAllText(destinationPath, sb.ToString(), new UTF8Encoding(true)); // Kodlama BOM'u bir kez yazar
            return destinationPath;
        }


        public string ExportResultsExcel(int examId, string? destinationPath = null)
        {
            var rows = GetResultsForExam(examId);
            var exam = GetExamSummaries().FirstOrDefault(x => x.ExamId == examId);
            if (exam == null) throw new InvalidOperationException("Seçilen sınav bulunamadı.");
            destinationPath ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                $"LabYonetim_{SafeFileName(exam.ExamTitle)}_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx");

            using var workbook = new XLWorkbook();
            var ws = workbook.Worksheets.Add("Sınav Sonuçları");
            ws.Cell("A1").Value = exam.ExamTitle;
            ws.Range("A1:H1").Merge();
            ws.Range("A1:H1").Style.Font.Bold = true;
            ws.Range("A1:H1").Style.Font.FontSize = 16;
            ws.Range("A1:H1").Style.Font.FontColor = XLColor.FromHtml("#174B43");
            ws.Cell("A2").Value = "Teslim"; ws.Cell("B2").Value = exam.SubmissionCount;
            ws.Cell("C2").Value = "Katılımcı"; ws.Cell("D2").Value = exam.StudentCount;
            ws.Cell("E2").Value = "Ortalama"; ws.Cell("F2").Value = exam.AverageScore;
            ws.Cell("G2").Value = "Başarı (%)"; ws.Cell("H2").Value = exam.PassRate;

            string[] headers = { "Öğrenci", "Puan", "Doğru Sayısı", "Toplam Soru", "Süre (sn)", "Teslim Tarihi", "Yanıt Detayları" };
            for (int i = 0; i < headers.Length; i++) ws.Cell(4, i + 1).Value = headers[i];
            var header = ws.Range(4, 1, 4, headers.Length);
            header.Style.Font.Bold = true; header.Style.Font.FontColor = XLColor.White;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#174B43");
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i]; int row = i + 5;
                ws.Cell(row, 1).Value = r.StudentName; ws.Cell(row, 2).Value = r.Score;
                ws.Cell(row, 3).Value = r.CorrectCount; ws.Cell(row, 4).Value = r.TotalQuestions;
                ws.Cell(row, 5).Value = r.DurationSpentSeconds; ws.Cell(row, 6).Value = r.SubmittedAt;
                ws.Cell(row, 6).Style.DateFormat.Format = "dd.MM.yyyy HH:mm"; ws.Cell(row, 7).Value = r.Details;
            }
            ws.SheetView.FreezeRows(4); ws.RangeUsed()?.SetAutoFilter(); ws.Columns().AdjustToContents();
            ws.Column(7).Width = 65; ws.Column(7).Style.Alignment.WrapText = true;
            var codeRows = GetCodeAnalysisPerformance(examId);
            if (codeRows.Count > 0)
            {
                var codeWs = workbook.Worksheets.Add("C Kod Analizi");
                string[] codeHeaders = { "Değerlendirme Özeti" };
                codeWs.Cell(1, 1).Value = exam.ExamTitle + " - C Kod Değerlendirmeleri";
                codeWs.Cell(1, 1).Style.Font.Bold = true;
                codeWs.Cell(1, 1).Style.Font.FontSize = 15;
                codeWs.Cell(3, 1).Value = codeHeaders[0];
                codeWs.Cell(3, 1).Style.Font.Bold = true;
                for (int i = 0; i < codeRows.Count; i++) codeWs.Cell(i + 4, 1).Value = codeRows[i];
                codeWs.Column(1).Width = 110;
                codeWs.Column(1).Style.Alignment.WrapText = true;
                codeWs.Rows().AdjustToContents();
            }
            // Öğrenci bazında her sorunun cevabı, puanı ve puanlama gerekçesi (C kodu dahil).
            var answerWs = workbook.Worksheets.Add("Cevap Ayrıntıları");
            string[] answerHeaders = { "Öğrenci", "Soru", "Tür", "Puan", "Öğrenci Cevabı / Kod", "Doğru Cevap", "Puanlama Gerekçesi" };
            for (int i = 0; i < answerHeaders.Length; i++) answerWs.Cell(1, i + 1).Value = answerHeaders[i];
            var answerHeader = answerWs.Range(1, 1, 1, answerHeaders.Length);
            answerHeader.Style.Font.Bold = true; answerHeader.Style.Font.FontColor = XLColor.White;
            answerHeader.Style.Fill.BackgroundColor = XLColor.FromHtml("#174B43");
            int answerRow = 2;
            foreach (var r in rows)
            {
                foreach (var d in GetAnswerDetails(examId, r.StudentName))
                {
                    answerWs.Cell(answerRow, 1).Value = r.StudentName;
                    answerWs.Cell(answerRow, 2).Value = d.QuestionNumber;
                    answerWs.Cell(answerRow, 3).Value = d.TypeText;
                    answerWs.Cell(answerRow, 4).Value = $"{d.PointsEarned:0.##}/{d.PointsPossible:0.##}";
                    answerWs.Cell(answerRow, 5).Value = d.HasCode ? d.SourceCode : d.StudentAnswer;
                    answerWs.Cell(answerRow, 6).Value = d.CorrectAnswer;
                    answerWs.Cell(answerRow, 7).Value = d.Explanation;
                    answerRow++;
                }
            }
            answerWs.SheetView.FreezeRows(1);
            answerWs.Columns(1, 4).AdjustToContents();
            answerWs.Column(5).Width = 60; answerWs.Column(6).Width = 20; answerWs.Column(7).Width = 80;
            answerWs.Columns(5, 7).Style.Alignment.WrapText = true;
            answerWs.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;

            workbook.SaveAs(destinationPath);
            return destinationPath;
        }

        public string ExportResultsPdf(int examId, string? destinationPath = null)
        {
            var rows = GetResultsForExam(examId);
            var exam = GetExamSummaries().FirstOrDefault(x => x.ExamId == examId);
            if (exam == null) throw new InvalidOperationException("Seçilen sınav bulunamadı.");
            destinationPath ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                $"LabYonetim_{SafeFileName(exam.ExamTitle)}_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
            QuestPDF.Settings.License = LicenseType.Community;
            Document.Create(container => container.Page(page =>
            {
                page.Margin(32); page.Size(PageSizes.A4); page.DefaultTextStyle(x => x.FontSize(9));
                page.Header().Column(col =>
                {
                    col.Item().Text("LAB YÖNETİM SİSTEMİ").FontSize(19).Bold().FontColor("#174B43");
                    col.Item().Text(exam.ExamTitle).FontSize(14).Bold();
                    col.Item().Text($"Rapor tarihi: {DateTime.Now:dd.MM.yyyy HH:mm}");
                });
                page.Content().PaddingVertical(16).Column(col =>
                {
                    col.Spacing(12);
                    col.Item().Row(row =>
                    {
                        row.RelativeItem().Text($"Teslim: {exam.SubmissionCount}").Bold();
                        row.RelativeItem().Text($"Katılımcı: {exam.StudentCount}").Bold();
                        row.RelativeItem().Text($"Ortalama: {exam.AverageScore:F1}").Bold();
                        row.RelativeItem().Text($"Başarı: %{exam.PassRate:F0}").Bold();
                    });
                    if (rows.Count == 0) col.Item().Text("Bu sınav için henüz teslim edilmiş sonuç bulunmuyor.");
                    else col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c => { c.RelativeColumn(1.7f); c.ConstantColumn(48); c.ConstantColumn(55); c.ConstantColumn(55); c.ConstantColumn(78); });
                        table.Header(h => { foreach (var title in new[] { "Öğrenci", "Puan", "Doğru", "Toplam", "Teslim" }) h.Cell().Background("#174B43").Padding(5).Text(title).FontColor(Colors.White).Bold(); });
                        foreach (var r in rows)
                        {
                            table.Cell().BorderBottom(1).BorderColor("#DDDDDD").Padding(4).Text(r.StudentName);
                            table.Cell().BorderBottom(1).BorderColor("#DDDDDD").Padding(4).Text(r.Score.ToString("F1"));
                            table.Cell().BorderBottom(1).BorderColor("#DDDDDD").Padding(4).Text(r.CorrectCount.ToString());
                            table.Cell().BorderBottom(1).BorderColor("#DDDDDD").Padding(4).Text(r.TotalQuestions.ToString());
                            table.Cell().BorderBottom(1).BorderColor("#DDDDDD").Padding(4).Text(r.SubmittedAt.ToString("dd.MM.yy"));
                        }
                    });
                    var codeRows = GetCodeAnalysisPerformance(examId);
                    if (codeRows.Count > 0)
                    {
                        col.Item().PaddingTop(10).Text("C KOD DEĞERLENDİRMELERİ").Bold().FontSize(12).FontColor("#174B43");
                        foreach (string line in codeRows) col.Item().Text(line).FontSize(8);
                    }
                });
                page.Footer().AlignCenter().Text(x => { x.Span("Lab Yönetim Sistemi • Sayfa "); x.CurrentPageNumber(); x.Span(" / "); x.TotalPages(); });
            })).GeneratePdf(destinationPath);
            return destinationPath;
        }

        private static string SafeFileName(string value)
        {
            foreach (char invalid in Path.GetInvalidFileNameChars()) value = value.Replace(invalid, '_');
            return string.IsNullOrWhiteSpace(value) ? "Sinav" : value.Trim();
        }

        public void EnsureAnalysisTables()
        {
            using var c = DatabaseHelper.GetConnection();
            using var cmd = c.CreateCommand();
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS StudentAnswers (
 Id INTEGER PRIMARY KEY AUTOINCREMENT, ExamId INTEGER NOT NULL, StudentName TEXT NOT NULL,
 QuestionId INTEGER, QuestionNumber INTEGER, AnswerText TEXT, IsCorrect INTEGER,
 SubmittedAt TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP);
CREATE TABLE IF NOT EXISTS CodeSubmissions (
 Id INTEGER PRIMARY KEY AUTOINCREMENT, ExamId INTEGER NOT NULL, QuestionId INTEGER NOT NULL,
 StudentName TEXT NOT NULL, SourceCode TEXT NOT NULL, CompileStatus TEXT NOT NULL DEFAULT 'NotRun',
 SubmittedAt TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP);
CREATE TABLE IF NOT EXISTS TestCaseResults (
 Id INTEGER PRIMARY KEY AUTOINCREMENT, SubmissionId INTEGER NOT NULL, TestCaseId INTEGER,
 Passed INTEGER NOT NULL, ExecutionMilliseconds REAL, ErrorMessage TEXT,
 FOREIGN KEY(SubmissionId) REFERENCES CodeSubmissions(Id) ON DELETE CASCADE);
CREATE TABLE IF NOT EXISTS CodeAnalysis (
 Id INTEGER PRIMARY KEY AUTOINCREMENT, SubmissionId INTEGER NOT NULL, InputSize INTEGER,
 ExecutionMilliseconds REAL, MemoryBytes INTEGER, EstimatedTimeComplexity TEXT,
 EstimatedSpaceComplexity TEXT, ComplexityConfidence REAL,
 FOREIGN KEY(SubmissionId) REFERENCES CodeSubmissions(Id) ON DELETE CASCADE);
";
            cmd.ExecuteNonQuery();
        }

        private static string Csv(string? value) => "\"" + (value ?? "").Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ") + "\"";
    }
}
