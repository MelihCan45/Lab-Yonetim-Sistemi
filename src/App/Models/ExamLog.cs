using System;

namespace App.Models
{
    public class ExamLog
    {
        public string TimeStamp { get; set; } = string.Empty;
        public string StudentName { get; set; } = string.Empty;
        public string ExamTitle { get; set; } = string.Empty;
        public int Score { get; set; }
    }
}