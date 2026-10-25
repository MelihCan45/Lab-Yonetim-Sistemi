namespace App.Models
{
    public class Question
    {
        public int Id { get; set; }
        public string Text { get; set; } = string.Empty;       // Soru metni
        public string Category { get; set; } = string.Empty;   // Kategori (Örn: C Programlama, Genel)
        public string QuestionType { get; set; } = "MCQ";     // "MCQ" (Çoktan Seçmeli) veya "Classic" (Klasik)
        
        // Çoktan seçmeli sorular için şıklar
        public string OptionA { get; set; } = string.Empty;
        public string OptionB { get; set; } = string.Empty;
        public string OptionC { get; set; } = string.Empty;
        public string OptionD { get; set; } = string.Empty;
        
        public string CorrectAnswer { get; set; } = string.Empty; // "A", "B", "C", "D" veya klasik soru cevap anahtarı
    }
}