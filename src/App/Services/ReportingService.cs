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
