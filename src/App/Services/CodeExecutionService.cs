using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using App.Database;
using App.Models;
using Microsoft.Data.Sqlite;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace App.Services;

/// <summary>
/// C kodunu yalnızca Docker içinde, ağ erişimi kapalı ve kaynak sınırları uygulanmış
/// geçici bir konteynerde derler/çalıştırır. Docker bulunmuyorsa kod ana makinede çalıştırılmaz.
/// </summary>
public sealed class CodeExecutionService
{
    private const string DockerImage = "gcc:14";
    private readonly QuestionService _questionService = new();

    public async Task<CodeExecutionResponse> ExecuteAndEvaluateAsync(CodeExecutionRequest request, CancellationToken cancellationToken = default)
    {
        var response = new CodeExecutionResponse();
        if (request.ExamId <= 0 || request.QuestionId <= 0 || string.IsNullOrWhiteSpace(request.SourceCode))
        {
            response.ErrorMessage = "Sınav, soru ve C kodu bilgileri zorunludur.";
            return response;
        }
        if (request.SourceCode.Length > 100_000)
        {
            response.ErrorMessage = "Kod boyutu 100 KB sınırını aşamaz.";
            return response;
        }

        var question = _questionService.GetAllQuestions().FirstOrDefault(q => q.Id == request.QuestionId && q.QuestionType == "Coding");
        if (question == null || !_questionService.IsQuestionInExam(request.ExamId, request.QuestionId))
        {
            response.ErrorMessage = "Kodlama sorusu bu sınava ait değil.";
            return response;
        }

        var settings = _questionService.GetCodingQuestionSettings(request.QuestionId);
        var testCases = _questionService.GetCodingTestCases(request.QuestionId, includeHidden: true);
        if (settings == null || testCases.Count == 0)
        {
            response.ErrorMessage = "Bu kodlama sorusu için test senaryosu tanımlanmamış.";
            return response;
        }

        response.PointsPossible = question.Points;
        response.ExpectedTimeComplexity = settings.ExpectedTimeComplexity;

        string? dockerError = await CheckDockerAsync(cancellationToken);
        if (dockerError != null)
        {
            response.ErrorMessage = dockerError;
            return response;
        }

        string workDirectory = Path.Combine(Path.GetTempPath(), "LabC_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDirectory);
        string sourcePath = Path.Combine(workDirectory, "main.c");
        await File.WriteAllTextAsync(sourcePath, request.SourceCode, new UTF8Encoding(false), cancellationToken);
        string runnerPath = Path.Combine(workDirectory, "runner.c");
        await File.WriteAllTextAsync(runnerPath, RunnerSource, new UTF8Encoding(false), cancellationToken);

        try
        {
            string mountPath = workDirectory;
            var compile = await RunDockerAsync(mountPath, Math.Max(256, settings.MemoryLimitMb), 60,
                "gcc -std=c11 -O2 -pipe -Wall -Wextra main.c -o main && gcc -std=c11 -O2 runner.c -o runner", string.Empty,
                Math.Max(30, settings.TimeLimitSeconds + 10), cancellationToken);

            response.CompileOutput = TrimOutput(compile.StdOut + (string.IsNullOrWhiteSpace(compile.StdErr) ? "" : Environment.NewLine + compile.StdErr));
            if (compile.ExitCode != 0 || compile.TimedOut)
            {
                response.Compiled = false;
                response.ErrorMessage = compile.TimedOut ? "Derleme zaman sınırını aştı." : "C kodu derlenemedi. Derleyici mesajlarını kontrol et.";
                SaveSubmission(request, response);
                return response;
            }
            response.Compiled = true;

            var timings = new List<(int Size, double Ms)>();
            var memorySamples = new List<(int Size, double Bytes)>();
            int testNumber = 0;
            foreach (var testCase in testCases)
            {
                cancellationToken.ThrowIfCancellationRequested();
                testNumber++;
                var run = await RunDockerAsync(mountPath, settings.MemoryLimitMb, settings.TimeLimitSeconds,
                    "./runner", testCase.Input, settings.TimeLimitSeconds + 3, cancellationToken, readOnlyWorkspace: true);
                var metrics = ParseMetrics(run.StdErr);
                string cleanError = RemoveMetrics(run.StdErr);
                string actual = NormalizeOutput(run.StdOut);
                string expected = NormalizeOutput(testCase.ExpectedOutput);
                bool passed = !run.TimedOut && run.ExitCode == 0 && string.Equals(actual, expected, StringComparison.Ordinal);
                int inputSize = GetInputSize(testCase.Input);
                response.TestResults.Add(new CodeTestResult
                {
                    TestNumber = testNumber,
                    InputSize = inputSize,
                    Passed = passed,
                    IsHidden = testCase.IsHidden,
                    ExecutionMilliseconds = metrics.Milliseconds > 0 ? metrics.Milliseconds : run.ElapsedMilliseconds,
                    MemoryBytes = metrics.MemoryBytes,
                    Output = testCase.IsHidden ? (passed ? "Gizli test geçti." : "Gizli test başarısız.") : TrimOutput(run.StdOut),
                    ErrorMessage = run.TimedOut ? "Zaman sınırı aşıldı" : run.ExitCode == 137 ? "Bellek sınırı aşıldı" : run.ExitCode == 152 ? "CPU süresi sınırı aşıldı" : run.ExitCode != 0 ? TrimOutput(cleanError) : string.Empty
                });
                if (passed) response.TestsPassed++;
                timings.Add((inputSize, metrics.Milliseconds > 0 ? metrics.Milliseconds : run.ElapsedMilliseconds));
                if (metrics.MemoryBytes > 0) memorySamples.Add((inputSize, metrics.MemoryBytes));
            }

            response.TotalTests = response.TestResults.Count;
            response.EstimatedTimeComplexity = EstimateComplexity(timings);
            response.EstimatedSpaceComplexity = EstimateComplexity(memorySamples.Select(x => (x.Size, x.Bytes)).ToList());
            if (response.EstimatedTimeComplexity != "Yeterli ölçüm yok")
                response.TimeComplexityMatched = NormalizeComplexity(response.EstimatedTimeComplexity) == NormalizeComplexity(settings.ExpectedTimeComplexity);
            if (response.EstimatedSpaceComplexity != "Yeterli ölçüm yok")
                response.SpaceComplexityMatched = NormalizeComplexity(response.EstimatedSpaceComplexity) == NormalizeComplexity(settings.ExpectedSpaceComplexity);

            response.AnalysisNote = "Karmaşıklık tahmini, farklı boyutlardaki test girdilerinde ölçülen süre ve tepe bellek kullanımına dayalı yaklaşık deneysel analizdir; matematiksel/statik kesinlik sağlamaz. En az üç farklı girdi boyutu önerilir.";
            double testWeight = settings.TestCaseWeight;
            double complexityWeight = settings.ComplexityWeight;
            double passedRatio = response.TotalTests == 0 ? 0 : (double)response.TestsPassed / response.TotalTests;
            var complexityMatches = new[] { response.TimeComplexityMatched, response.SpaceComplexityMatched }.Where(x => x.HasValue).Select(x => x!.Value).ToList();
            double complexityRatio = complexityMatches.Count == 0 ? -1 : complexityMatches.Count(x => x) / (double)complexityMatches.Count;
            double earnedPercent = complexityRatio < 0
                ? passedRatio * 100.0
                : passedRatio * testWeight + complexityRatio * complexityWeight;
            response.PointsAwarded = Math.Round(question.Points * earnedPercent / 100.0, 2);
            response.Success = response.Compiled && response.TotalTests > 0;
            SaveSubmission(request, response);
            return response;
        }
        catch (OperationCanceledException)
        {
            response.ErrorMessage = "Kod değerlendirmesi iptal edildi.";
            return response;
        }
        catch (Exception ex)
        {
            response.ErrorMessage = "Kod değerlendirme hatası: " + ex.Message;
            return response;
        }
        finally
        {
            try { Directory.Delete(workDirectory, recursive: true); } catch { }
        }
    }

    private static async Task<string?> CheckDockerAsync(CancellationToken cancellationToken)
    {
        try
        {
            var info = await RunProcessAsync("docker", new[] { "info", "--format", "{{.ServerVersion}}" }, "", 8, cancellationToken);
            if (info.ExitCode != 0 || string.IsNullOrWhiteSpace(info.StdOut))
                return "C kodu değerlendirmek için öğretmen bilgisayarında Docker Desktop açık olmalıdır. Kod güvenlik nedeniyle ana bilgisayarda çalıştırılmadı.";
            var image = await RunProcessAsync("docker", new[] { "image", "inspect", DockerImage }, "", 8, cancellationToken);
            if (image.ExitCode != 0)
                return $"Docker çalışıyor ancak {DockerImage} derleyici imajı bulunamadı. Öğretmen bilgisayarında terminalden 'docker pull {DockerImage}' komutunu çalıştırın.";
            return null;
        }
        catch (Exception ex)
        {
            return "Docker CLI başlatılamadı. Docker Desktop kurulu ve açık olmalı. Ayrıntı: " + ex.Message;
        }
    }

    private static async Task<ProcessResult> RunDockerAsync(string directory, int memoryMb, int timeLimitSeconds, string command, string input, int timeoutSeconds, CancellationToken cancellationToken, bool readOnlyWorkspace = false)
    {
        string containerName = "labc-" + Guid.NewGuid().ToString("N");
        var args = new List<string>
        {
            "run", "--rm", "--name", containerName, "--network", "none", "--memory", $"{Math.Clamp(memoryMb, 16, 1024)}m",
            "--memory-swap", $"{Math.Clamp(memoryMb, 16, 1024)}m", "--cpus", "1", "--pids-limit", "64",
            "--ulimit", $"cpu={Math.Clamp(timeLimitSeconds, 1, 600)}", "--ulimit", "fsize=10485760",
            "--ulimit", "nofile=64", "--ulimit", "core=0",
            "--read-only", "--cap-drop", "ALL", "--security-opt", "no-new-privileges",
            "--tmpfs", "/tmp:rw,noexec,nosuid,size=16m", "--mount", $"type=bind,source={directory},target=/workspace{(readOnlyWorkspace ? ",readonly" : "")}",
            "--workdir", "/workspace", DockerImage, "sh", "-lc", command
        };
        try
        {
            return await RunProcessAsync("docker", args, input, timeoutSeconds, cancellationToken);
        }
        finally
        {
            // İstemci zaman aşımında kapansa bile Docker daemon üzerinde konteyner bırakma.
            try { await RunProcessAsync("docker", new[] { "rm", "-f", containerName }, "", 6, CancellationToken.None); } catch { }
        }
    }

    private static async Task<ProcessResult> RunProcessAsync(string fileName, IEnumerable<string> args, string input, int timeoutSeconds, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        var stopwatch = Stopwatch.StartNew();
        if (!process.Start()) throw new InvalidOperationException("Alt süreç başlatılamadı.");
        Task<string> stdoutTask = ReadBoundedAsync(process.StandardOutput, cancellationToken, () => { try { process.Kill(entireProcessTree: true); } catch { } });
        Task<string> stderrTask = ReadBoundedAsync(process.StandardError, cancellationToken, () => { try { process.Kill(entireProcessTree: true); } catch { } });
        await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken);
        process.StandardInput.Close();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        bool timedOut = false;
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            timedOut = true;
            try { process.Kill(entireProcessTree: true); } catch { }
            await process.WaitForExitAsync(CancellationToken.None);
        }
        stopwatch.Stop();
        return new ProcessResult(process.ExitCode, await stdoutTask, await stderrTask, stopwatch.Elapsed.TotalMilliseconds, timedOut);
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, CancellationToken cancellationToken, Action onLimit)
    {
        const int maxCharacters = 200_000;
        var builder = new StringBuilder();
        var buffer = new char[4096];
        while (true)
        {
            int read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read == 0) break;
            int remaining = maxCharacters - builder.Length;
            if (read > remaining)
            {
                if (remaining > 0) builder.Append(buffer, 0, remaining);
                builder.Append("\n[Çıktı güvenlik sınırı nedeniyle kesildi]");
                onLimit();
                break;
            }
            builder.Append(buffer, 0, read);
        }
        return builder.ToString();
    }

    // Boşluk, tab ve satır sonlarını yok sayar; token sırası ve değerleri aynen korunur.
    private static string NormalizeOutput(string value) => string.Join(" ", (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    private static string TrimOutput(string value) => value.Length > 4000 ? value[..4000] + "\n[çıktı kısaltıldı]" : value;

    private static int GetInputSize(string input)
    {
        var first = Regex.Match(input ?? string.Empty, @"^\s*(\d+)");
        return first.Success && int.TryParse(first.Groups[1].Value, out int n) && n > 0 ? n : Math.Max(1, (input ?? string.Empty).Length);
    }

    private static string EstimateComplexity(List<(int Size, double Value)> values)
    {
        var samples = values.GroupBy(x => x.Size).Select(g => (Size: g.Key, Value: Math.Max(0.05, g.Average(x => x.Value)))).OrderBy(x => x.Size).ToList();
        if (samples.Count < 3 || samples[^1].Size <= samples[0].Size) return "Yeterli ölçüm yok";
        double meanX = samples.Average(x => Math.Log(x.Size));
        double meanY = samples.Average(x => Math.Log(x.Value));
        double numerator = samples.Sum(x => (Math.Log(x.Size) - meanX) * (Math.Log(x.Value) - meanY));
        double denominator = samples.Sum(x => Math.Pow(Math.Log(x.Size) - meanX, 2));
        if (denominator < 1e-9) return "Yeterli ölçüm yok";
        double slope = numerator / denominator;
        if (slope < 0.2) return "O(1)";
        if (slope < 0.75) return "O(log n)";
        if (slope < 1.15) return "O(n)";
        if (slope < 1.65) return "O(n log n)";
        if (slope < 2.5) return "O(n²)";
        if (slope < 3.5) return "O(n³)";
        return "O(2ⁿ)";
    }

    private static (double Milliseconds, long MemoryBytes) ParseMetrics(string error)
    {
        var match = Regex.Match(error ?? string.Empty, @"__LAB_METRICS__([0-9.]+),([0-9]+)");
        if (!match.Success) return (0, 0);
        double ms = double.TryParse(match.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out double parsedMs) ? parsedMs : 0;
        long bytes = long.TryParse(match.Groups[2].Value, out long kb) ? kb * 1024 : 0;
        return (ms, bytes);
    }

    private static string RemoveMetrics(string error) => Regex.Replace(error ?? string.Empty, @"__LAB_METRICS__[0-9.]+,[0-9]+", string.Empty).Trim();

    private const string RunnerSource = @"#define _DEFAULT_SOURCE
#include <stdio.h>
#include <stdlib.h>
#include <unistd.h>
#include <sys/wait.h>
#include <sys/resource.h>
#include <time.h>
int main(void) {
    struct timespec a, b; clock_gettime(CLOCK_MONOTONIC, &a);
    pid_t pid = fork(); if (pid < 0) return 120;
    if (pid == 0) { execl(""./main"", ""./main"", (char*)NULL); _exit(127); }
    int status = 0; struct rusage usage;
    if (wait4(pid, &status, 0, &usage) < 0) return 121;
    clock_gettime(CLOCK_MONOTONIC, &b);
    double ms = ((b.tv_sec-a.tv_sec)*1000.0) + ((b.tv_nsec-a.tv_nsec)/1000000.0);
    fprintf(stderr, ""__LAB_METRICS__%.4f,%ld\n"", ms, usage.ru_maxrss);
    if (WIFEXITED(status)) return WEXITSTATUS(status);
    return 122;
}";

    private static string NormalizeComplexity(string value) => Regex.Replace(value ?? "", "\\s+", "").Replace("²", "^2").ToUpperInvariant();

    private static void SaveSubmission(CodeExecutionRequest request, CodeExecutionResponse response)
    {
        using var connection = DatabaseHelper.GetConnection();
        using var transaction = connection.BeginTransaction();
        try
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = @"INSERT INTO CodeSubmissions (ExamId, QuestionId, StudentName, SourceCode, CompileStatus, PointsAwarded, TestsPassed, TotalTests)
                VALUES ($exam, $question, $student, $code, $status, $points, $passed, $total); SELECT last_insert_rowid();";
            insert.Parameters.AddWithValue("$points", response.Compiled ? response.PointsAwarded : 0);
            insert.Parameters.AddWithValue("$passed", response.TestsPassed);
            insert.Parameters.AddWithValue("$total", response.TotalTests);
            insert.Parameters.AddWithValue("$exam", request.ExamId);
            insert.Parameters.AddWithValue("$question", request.QuestionId);
            insert.Parameters.AddWithValue("$student", request.StudentName);
            insert.Parameters.AddWithValue("$code", request.SourceCode);
            insert.Parameters.AddWithValue("$status", response.Compiled ? (response.Success ? "Evaluated" : "Compiled") : "CompileFailed");
            long submissionId = Convert.ToInt64(insert.ExecuteScalar());
            foreach (var test in response.TestResults)
            {
                using var result = connection.CreateCommand();
                result.Transaction = transaction;
                result.CommandText = @"INSERT INTO TestCaseResults (SubmissionId, TestCaseId, Passed, ExecutionMilliseconds, ErrorMessage)
                    VALUES ($submission, (SELECT Id FROM CodingTestCases WHERE QuestionId=$question ORDER BY Id LIMIT 1 OFFSET $offset), $passed, $ms, $error);";
                result.Parameters.AddWithValue("$submission", submissionId);
                result.Parameters.AddWithValue("$question", request.QuestionId);
                result.Parameters.AddWithValue("$offset", test.TestNumber - 1);
                result.Parameters.AddWithValue("$passed", test.Passed ? 1 : 0);
                result.Parameters.AddWithValue("$ms", test.ExecutionMilliseconds);
                result.Parameters.AddWithValue("$error", test.ErrorMessage);
                result.ExecuteNonQuery();
            }
            using var analysis = connection.CreateCommand();
            analysis.Transaction = transaction;
            analysis.CommandText = @"INSERT INTO CodeAnalysis (SubmissionId, InputSize, ExecutionMilliseconds, MemoryBytes, EstimatedTimeComplexity, EstimatedSpaceComplexity, ComplexityConfidence)
                VALUES ($submission, $input, $ms, $memory, $time, $space, $confidence);";
            analysis.Parameters.AddWithValue("$submission", submissionId);
            analysis.Parameters.AddWithValue("$input", response.TestResults.Count == 0 ? 0 : (int)Math.Round(response.TestResults.Average(x => x.InputSize)));
            analysis.Parameters.AddWithValue("$ms", response.TestResults.Count == 0 ? 0 : response.TestResults.Average(x => x.ExecutionMilliseconds));
            analysis.Parameters.AddWithValue("$memory", response.TestResults.Count == 0 ? 0 : response.TestResults.Max(x => x.MemoryBytes));
            analysis.Parameters.AddWithValue("$time", response.EstimatedTimeComplexity);
            analysis.Parameters.AddWithValue("$space", response.EstimatedSpaceComplexity);
            analysis.Parameters.AddWithValue("$confidence", response.EstimatedTimeComplexity == "Yeterli ölçüm yok" ? 0 : 0.35);
            analysis.ExecuteNonQuery();
            transaction.Commit();
        }
        catch { transaction.Rollback(); throw; }
    }

    private sealed record ProcessResult(int ExitCode, string StdOut, string StdErr, double ElapsedMilliseconds, bool TimedOut);
}
