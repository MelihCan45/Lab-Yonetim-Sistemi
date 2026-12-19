using System;

namespace App.Models
{
    public class ExamResult
    {
        public int Id { get; set; }
        public int ExamId { get; set; }
        public string StudentName { get; set; } = string.Empty;
        public string ExamTitle { get; set; } = string.Empty;
        public double Score { get; set; }
        public int CorrectCount { get; set; }
        public int TotalQuestions { get; set; }
        public DateTime SubmittedAt { get; set; } = DateTime.Now;
        public string Details { get; set; } = string.Empty;
        public int DurationSpentSeconds { get; set; }
        public string DurationSpentText => DurationSpentSeconds <= 0 ? "Belirtilmemiş" : TimeSpan.FromSeconds(DurationSpentSeconds).ToString(@"hh\:mm\:ss");
        public System.Collections.Generic.List<StudentAnswerRecord> Answers { get; set; } = new();
    }
}