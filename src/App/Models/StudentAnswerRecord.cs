namespace App.Models
{
    public class StudentAnswerRecord
    {
        public int QuestionId { get; set; }
        public int QuestionNumber { get; set; }
        public string AnswerText { get; set; } = string.Empty;
        public bool IsCorrect { get; set; }
        public string QuestionType { get; set; } = string.Empty;
    }
}
