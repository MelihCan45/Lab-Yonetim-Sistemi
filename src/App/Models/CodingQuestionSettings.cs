namespace App.Models;

/// <summary>C kodlama sorusuna ait değerlendirme ve kaynak sınırları.</summary>
public class CodingQuestionSettings
{
    public int QuestionId { get; set; }
    public string ExpectedTimeComplexity { get; set; } = "O(n)";
    public string ExpectedSpaceComplexity { get; set; } = "O(1)";
    public int TimeLimitSeconds { get; set; } = 5;
    public int MemoryLimitMb { get; set; } = 128;
    public double TestCaseWeight { get; set; } = 80;
    public double ComplexityWeight { get; set; } = 20;
}
