namespace App.Models;

/// <summary>Bir C programlama sorusu için eğitmenin tanımladığı test senaryosu.</summary>
public class CodingTestCase
{
    public int Id { get; set; }
    public int QuestionId { get; set; }
    public string Input { get; set; } = string.Empty;
    public string ExpectedOutput { get; set; } = string.Empty;
    public bool IsHidden { get; set; } = true;
}
