using System.Collections.Generic;

namespace App.Models;

public sealed class CodeExecutionRequest
{
    public int ExamId { get; set; }
    public int QuestionId { get; set; }
    public string StudentName { get; set; } = string.Empty;
    public string SourceCode { get; set; } = string.Empty;
}

public sealed class CodeTestResult
{
    public int TestNumber { get; set; }
    public int InputSize { get; set; }
    public bool Passed { get; set; }
    public bool IsHidden { get; set; }
    public double ExecutionMilliseconds { get; set; }
    public long MemoryBytes { get; set; }
    public string Output { get; set; } = string.Empty;
    // Programın gerçek çıktısı; yalnızca öğretmen veritabanına kaydedilir, öğrenciye gönderilmez.
    public string RawOutput { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
}

public sealed class CompileCheckResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public string Output { get; set; } = string.Empty;
    public int ErrorCount { get; set; }
    public int WarningCount { get; set; }
}

public sealed class CodeExecutionResponse
{
    public bool Success { get; set; }
    public bool Compiled { get; set; }
    public string CompileOutput { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public int TestsPassed { get; set; }
    public int TotalTests { get; set; }
    public double PointsAwarded { get; set; }
    public double PointsPossible { get; set; }
    public string EstimatedTimeComplexity { get; set; } = "Yeterli ölçüm yok";
    public string ExpectedTimeComplexity { get; set; } = string.Empty;
    public bool? TimeComplexityMatched { get; set; }
    public bool? SpaceComplexityMatched { get; set; }
    public string EstimatedSpaceComplexity { get; set; } = "Ölçülemedi";
    public string AnalysisNote { get; set; } = string.Empty;
    public List<CodeTestResult> TestResults { get; set; } = new();
}
