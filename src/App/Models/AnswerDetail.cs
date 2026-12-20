namespace App.Models
{
    /// <summary>Öğretmen raporunda bir öğrencinin bir soruya verdiği cevabın ve puanlamanın dökümü.</summary>
    public class AnswerDetail
    {
        public int QuestionNumber { get; set; }
        public string QuestionText { get; set; } = string.Empty;
        public string QuestionType { get; set; } = string.Empty;
        public bool IsCorrect { get; set; }
        public double PointsEarned { get; set; }
        public double PointsPossible { get; set; }
        public string StudentAnswer { get; set; } = string.Empty;
        public string CorrectAnswer { get; set; } = string.Empty;
        /// <summary>Puanın nasıl verildiğini anlatan metin (test sonuçları, karmaşıklık vb.).</summary>
        public string Explanation { get; set; } = string.Empty;
        public string SourceCode { get; set; } = string.Empty;
        public bool HasCode => !string.IsNullOrWhiteSpace(SourceCode);

        public string TypeText => QuestionType switch
        {
            "Coding" => "C Programlama",
            "Classic" => "Klasik",
            _ => "Çoktan Seçmeli"
        };

        public string HeaderText => $"Soru {QuestionNumber} • {TypeText} • {PointsEarned:0.##}/{PointsPossible:0.##} puan • " +
            (QuestionType == "Coding"
                ? (PointsEarned >= PointsPossible - 0.01 && PointsPossible > 0 ? "Tam puan" : PointsEarned > 0 ? "Kısmi puan" : "Puan alamadı")
                : (IsCorrect ? "Doğru" : "Yanlış"));
    }
}
