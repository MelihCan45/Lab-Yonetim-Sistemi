using System;
namespace App.Models
{
    public class Exam
    {
        public int Id { get; set; }

        public string Title { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        public string Status { get; set; } = "Draft";

        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public int QuestionCount { get; set; }
        public int DurationMinutes { get; set; } = 15; // Varsayılan 15 dakika
    }
}
