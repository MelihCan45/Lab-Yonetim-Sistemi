namespace App.Models
{
    public class ReportSummary
    {
        public int ExamId { get; set; }
        public int SubmissionCount { get; set; }
        public int StudentCount { get; set; }
        public double AverageScore { get; set; }
        public double PassRate { get; set; }
        public double HighestScore { get; set; }
        public double LowestScore { get; set; }
        public string ExamTitle { get; set; } = "Tüm Sınavlar";
        public string ExamStatus { get; set; } = string.Empty;
        public string CreatedAt { get; set; } = string.Empty;
        public string AverageScoreText => AverageScore.ToString("F1");
        public override string ToString() => $"{ExamTitle} | Katılım: {SubmissionCount} | Öğrenci: {StudentCount} | Ortalama: {AverageScore:F1} | Başarı: %{PassRate:F1} | En yüksek: {HighestScore:F1} | En düşük: {LowestScore:F1}";
    }
}
