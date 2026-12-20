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
    private const string NotEnoughSamples = "Yeterli ölçüm yok";
    private const string NoMeasurableGrowth = "Ölçülebilir büyüme yok (daha büyük N gerekir)";
    // Sabit süreç başlatma maliyetinin üstünde kalan bu değerlerden küçük farklar gürültü sayılır.
    private const double MinMeasurableMilliseconds = 1.0;
    private const double MinMeasurableBytes = 512 * 1024;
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
                "gcc -std=c11 -O0 -pipe -Wall -Wextra main.c -o main && gcc -std=c11 -O2 runner.c -o runner && echo 'int main(void){return 0;}' > baseline.c && gcc -std=c11 -O0 baseline.c -o baseline", string.Empty,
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

            // Boş bir programın süresi = her çalıştırmadaki sabit süreç başlatma maliyeti.
            // Karmaşıklık tahmininden önce ölçümlerden çıkarılır; yoksa bu sabit maliyet her şeyi O(1) gösterir.
            var baselineRun = await RunDockerAsync(mountPath, settings.MemoryLimitMb, settings.TimeLimitSeconds,
                "./runner ./baseline </dev/null >/dev/null", string.Empty, settings.TimeLimitSeconds + 10,
                cancellationToken, readOnlyWorkspace: true);
            double baselineMs = ParseAllMetrics(baselineRun.StdErr).Select(m => m.Milliseconds).Where(ms => ms > 0).DefaultIfEmpty(0).Min();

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
                    RawOutput = run.StdOut.Length > 1000 ? run.StdOut[..1000] + "…" : run.StdOut,
                    ErrorMessage = DescribeRunError(run.TimedOut, run.ExitCode, ParseSignal(run.StdErr), cleanError, passed)
                });
                if (passed) response.TestsPassed++;
                // Yalnızca normal biten çalıştırmaların runner ölçümleri analize girer
                // (Docker'ın toplam süresi konteyner açılışını da içerdiği için kullanılmaz).
                if (!run.TimedOut && run.ExitCode == 0 && metrics.Milliseconds > 0)
                {
                    timings.Add((inputSize, metrics.Milliseconds));
                    if (metrics.MemoryBytes > 0) memorySamples.Add((inputSize, metrics.MemoryBytes));
                }
            }

            response.TotalTests = response.TestResults.Count;
            // Bellekte sabit kısım (çalışma zamanı kütüphanesi vb.) en küçük girdideki ölçümle çıkarılır.
            double baselineBytes = memorySamples.Count == 0 ? 0 : memorySamples.Min(x => x.Bytes);
            response.EstimatedTimeComplexity = EstimateTimeComplexity(timings, baselineMs);
            response.EstimatedSpaceComplexity = EstimateSpaceComplexity(memorySamples, baselineBytes);
            if (IsComplexityClass(response.EstimatedTimeComplexity))
                response.TimeComplexityMatched = ComplexityEquals(response.EstimatedTimeComplexity, settings.ExpectedTimeComplexity);
            if (IsComplexityClass(response.EstimatedSpaceComplexity))
                response.SpaceComplexityMatched = ComplexityEquals(response.EstimatedSpaceComplexity, settings.ExpectedSpaceComplexity);

            response.AnalysisNote = "Karmaşıklık tahmini, farklı boyutlardaki test girdilerinde ölçülen süre ve tepe bellek kullanımına dayalı yaklaşık deneysel analizdir; matematiksel/statik kesinlik sağlamaz. " +
                "Ölçülebilir büyüme yoksa karmaşıklık puanı uygulanmaz ve puan yalnızca testlerden hesaplanır. Güvenilir sonuç için ilk değeri N olan en az üç test ve büyük N değerleri (ör. O(n) için 1000000, 10000000, 100000000) kullanılmalıdır.";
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

    // Canlı derleme: kod yalnızca derlenir (testler çalışmaz, puan kaydedilmez).
    // Aynı anda en fazla birkaç derleme çalışır ki çok öğrenci yazarken öğretmen bilgisayarı yorulmasın.
    private static readonly SemaphoreSlim CompileGate = new(3);

    public async Task<CompileCheckResponse> CompileOnlyAsync(CodeExecutionRequest request, CancellationToken cancellationToken = default)
    {
        var response = new CompileCheckResponse();
        if (string.IsNullOrWhiteSpace(request.SourceCode))
        {
            response.Message = "Kod boş.";
            return response;
        }
        if (Encoding.UTF8.GetByteCount(request.SourceCode) > 100_000)
        {
            response.Message = "Kod boyutu 100 KB sınırını aşamaz.";
            return response;
        }
        if (!_questionService.IsQuestionInExam(request.ExamId, request.QuestionId))
        {
            response.Message = "Kodlama sorusu bu sınava ait değil.";
            return response;
        }
        string? dockerError = await CheckDockerAsync(cancellationToken);
        if (dockerError != null)
        {
            response.Message = dockerError;
            return response;
        }

        await CompileGate.WaitAsync(cancellationToken);
        string workDirectory = Path.Combine(Path.GetTempPath(), "LabCC_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(workDirectory);
            await File.WriteAllTextAsync(Path.Combine(workDirectory, "main.c"), request.SourceCode, new UTF8Encoding(false), cancellationToken);
            var compile = await RunDockerAsync(workDirectory, 256, 20,
                "gcc -std=c11 -O0 -pipe -Wall -Wextra -fdiagnostics-color=never main.c -o /tmp/main", string.Empty, 30,
                cancellationToken, readOnlyWorkspace: true);
            string output = (compile.StdOut + Environment.NewLine + compile.StdErr).Trim();
            response.Output = output.Length > 4000 ? output[..4000] + "…" : output;
            response.ErrorCount = Regex.Matches(output, @"\berror:").Count;
            response.WarningCount = Regex.Matches(output, @"\bwarning:").Count;
            response.Success = compile.ExitCode == 0 && !compile.TimedOut;
            response.Message = compile.TimedOut
                ? "Derleme zaman sınırını aştı."
                : response.Success
                    ? (response.WarningCount > 0 ? $"Derleme başarılı, {response.WarningCount} uyarı var." : "Derleme başarılı, hata yok.")
                    : $"Derleme hatası: {Math.Max(1, response.ErrorCount)} hata" + (response.WarningCount > 0 ? $", {response.WarningCount} uyarı" : "") + ".";
            return response;
        }
        catch (Exception ex)
        {
            response.Message = "Derleme kontrolü yapılamadı: " + ex.Message;
            return response;
        }
        finally
        {
            CompileGate.Release();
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
            // -i: test girdisinin (stdin) konteynerdeki programa ulaşması için gerekli; yoksa program girdi bekleyip zaman aşımına düşer.
            "run", "-i", "--rm", "--name", containerName, "--network", "none", "--memory", $"{Math.Clamp(memoryMb, 16, 1024)}m",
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

    private static bool IsComplexityClass(string value) => value.StartsWith("O(", StringComparison.Ordinal);

    /// <summary>Ölçümlerden sabit maliyeti çıkarır ve belirgin şekilde ölçülebilen örnekleri döndürür.</summary>
    private static List<(double Size, double Value)>? PrepareSamples(List<(int Size, double Value)> values, double baseline, double minMeasurable, out string? verdict)
    {
        var samples = values.GroupBy(x => x.Size)
            .Select(g => (Size: (double)g.Key, Value: g.Average(x => x.Value) - baseline))
            .OrderBy(x => x.Size).ToList();
        verdict = null;
        if (samples.Count < 3 || samples[^1].Size <= samples[0].Size) { verdict = NotEnoughSamples; return null; }
        // Mutlak eşiğin yanında göreli eşik: en büyük ölçümün %2'sinden küçük değerler
        // (ör. 200 ms'lik ölçümün yanında 2 ms) zamanlayıcı/zamanlama gürültüsü içinde kalır
        // ve eğimi aşağı çekerek O(n) bir kodu O(log n) gibi gösterebilir; analize alınmaz.
        double largest = samples.Max(x => x.Value);
        double threshold = Math.Max(minMeasurable, largest * 0.02);
        var measurable = samples.Where(x => x.Value >= threshold).ToList();
        if (measurable.Count == 0) { verdict = NoMeasurableGrowth; return null; }
        if (measurable.Count < 2) { verdict = NotEnoughSamples; return null; }
        return measurable;
    }

    /// <summary>log(değer) - log(N) doğrusunun eğimi: büyüme üssü.</summary>
    private static double FitSlope(List<(double Size, double Value)> samples)
    {
        double meanX = samples.Average(x => Math.Log(x.Size));
        double meanY = samples.Average(x => Math.Log(x.Value));
        double numerator = samples.Sum(x => (Math.Log(x.Size) - meanX) * (Math.Log(x.Value) - meanY));
        double denominator = samples.Sum(x => Math.Pow(Math.Log(x.Size) - meanX, 2));
        return denominator < 1e-9 ? double.NaN : numerator / denominator;
    }

    /// <summary>değer / model(N) oranının ne kadar sabit kaldığı (küçük = model daha uygun).</summary>
    private static double ModelSpread(List<(double Size, double Value)> samples, Func<double, double> model)
    {
        var logs = samples.Select(x => Math.Log(x.Value / model(x.Size))).ToList();
        return logs.Max() - logs.Min();
    }

    internal static string EstimateTimeComplexity(List<(int Size, double Ms)> values, double baselineMs)
    {
        // Test çalıştırmalarında boş programda olmayan sabit bir ek süre olabilir (ör. Docker Desktop'ta paylaşılan
        // klasörden yükleme, girdi borusu). En küçük girdideki süre bu sabiti de içerdiği için taban olarak kullanılır.
        double smallestSample = values.Count == 0 ? 0 : values.OrderBy(x => x.Size).First().Ms;
        double effectiveBaseline = Math.Max(baselineMs, smallestSample);
        var samples = PrepareSamples(values.Select(x => (x.Size, x.Ms)).ToList(), effectiveBaseline, MinMeasurableMilliseconds, out string? verdict);
        if (samples == null) return verdict!;
        double slope = FitSlope(samples);
        if (double.IsNaN(slope)) return NotEnoughSamples;
        if (slope < 0.25) return "O(1)";
        if (slope < 0.75) return "O(log n)";
        if (slope < 1.4)
        {
            // n ile n log n eğimleri birbirine çok yakındır; hangisinde süre/model oranı daha sabitse o seçilir.
            double linear = ModelSpread(samples, n => n);
            double linearithmic = ModelSpread(samples, n => n * Math.Log(Math.Max(2, n)));
            return linearithmic < linear ? "O(n log n)" : "O(n)";
        }
        if (slope < 2.5) return "O(n²)";
        if (slope < 3.5) return "O(n³)";
        return "O(2ⁿ)";
    }

    internal static string EstimateSpaceComplexity(List<(int Size, double Bytes)> values, double baselineBytes)
    {
        var samples = PrepareSamples(values, baselineBytes, MinMeasurableBytes, out string? verdict);
        if (samples == null) return verdict!;
        double slope = FitSlope(samples);
        if (double.IsNaN(slope)) return NotEnoughSamples;
        if (slope < 0.25) return "O(1)";
        if (slope < 0.75) return "O(log n)";
        if (slope < 1.5) return "O(n)";
        return "O(n²)";
    }

    private static List<(double Milliseconds, long MemoryBytes)> ParseAllMetrics(string error)
        => Regex.Matches(error ?? string.Empty, @"__LAB_METRICS__([0-9.]+),([0-9]+)")
            .Select(m => (double.TryParse(m.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out double ms) ? ms : 0,
                          long.TryParse(m.Groups[2].Value, out long kb) ? kb * 1024 : 0L))
            .ToList();

    private static (double Milliseconds, long MemoryBytes) ParseMetrics(string error)
    {
        var match = Regex.Match(error ?? string.Empty, @"__LAB_METRICS__([0-9.]+),([0-9]+)");
        if (!match.Success) return (0, 0);
        double ms = double.TryParse(match.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out double parsedMs) ? parsedMs : 0;
        long bytes = long.TryParse(match.Groups[2].Value, out long kb) ? kb * 1024 : 0;
        return (ms, bytes);
    }

    private static string RemoveMetrics(string error) => Regex.Replace(error ?? string.Empty, @"__LAB_METRICS__[0-9.]+,[0-9]+|__LAB_SIGNAL__[0-9]+", string.Empty).Trim();

    private static int? ParseSignal(string error)
    {
        var match = Regex.Match(error ?? string.Empty, @"__LAB_SIGNAL__([0-9]+)");
        return match.Success && int.TryParse(match.Groups[1].Value, out int sig) ? sig : null;
    }

    // Programın neden başarısız olduğunu öğrencinin anlayacağı dille açıklar.
    internal static string DescribeRunError(bool timedOut, int exitCode, int? signal, string cleanError, bool passed)
    {
        if (timedOut) return "Zaman sınırı aşıldı (sonsuz döngü veya çok yavaş algoritma olabilir)";
        if (signal.HasValue)
        {
            return signal.Value switch
            {
                11 => "Segmentation fault (core dumped): geçersiz bellek erişimi, ör. NULL işaretçi, dizi sınırı dışına çıkma veya çok derin özyineleme",
                8 => "Floating point exception (SIGFPE): sıfıra bölme veya geçersiz aritmetik işlem",
                6 => "Program çöktü (abort, SIGABRT): ör. assert başarısız oldu veya bellek yönetimi hatası (double free)",
                7 => "Bus error (SIGBUS): hizalanmamış veya geçersiz bellek erişimi",
                4 => "Illegal instruction (SIGILL): geçersiz komut",
                9 => "Program sonlandırıldı (SIGKILL): bellek sınırı veya CPU süresi aşılmış olabilir",
                24 => "CPU süresi sınırı aşıldı (SIGXCPU)",
                25 => "Dosya boyutu sınırı aşıldı: program çok fazla çıktı üretti (SIGXFSZ)",
                _ => $"Program {signal.Value} numaralı sinyalle çöktü"
            };
        }
        if (exitCode == 137) return "Bellek sınırı aşıldı";
        if (exitCode == 152) return "CPU süresi sınırı aşıldı";
        if (exitCode != 0)
        {
            string detail = string.IsNullOrWhiteSpace(cleanError) ? "" : ": " + TrimOutput(cleanError);
            return $"Program hata koduyla bitti ({exitCode}). main fonksiyonu 0 döndürmeli{detail}";
        }
        return passed ? string.Empty : "Çıktı beklenenden farklı";
    }

    // Ölçüm yardımcısı: öğrenci programını çalıştırır, süre ve tepe belleği stderr'e yazar.
    // Kısa süren programlar 3 kez çalıştırılıp en kısa süre alınır: ilk çalıştırmada programın
    // paylaşılan klasörden (Windows/macOS Docker Desktop) yüklenmesi ve sistem gürültüsü birkaç ms
    // ekleyebiliyor; bu sabit ek, küçük ölçümleri bastırıp karmaşıklığı yanlışlıkla O(1) gösteriyordu.
    // Çıktı ve çıkış kodu yalnızca ilk çalıştırmadan alınır; tekrarların çıktısı atılır.
    private const string RunnerSource = @"#define _DEFAULT_SOURCE
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <signal.h>
#include <fcntl.h>
#include <unistd.h>
#include <sys/wait.h>
#include <sys/resource.h>
#include <time.h>
static char *input = NULL; static size_t input_len = 0;
static int run_once(const char *program, int quiet, double *ms, long *rss, int *status) {
    int fds[2]; if (pipe(fds) < 0) return -1;
    struct timespec a, b; clock_gettime(CLOCK_MONOTONIC, &a);
    pid_t pid = fork(); if (pid < 0) return -1;
    if (pid == 0) {
        dup2(fds[0], 0); close(fds[0]); close(fds[1]);
        if (quiet) { int nul = open(""/dev/null"", O_WRONLY); if (nul >= 0) { dup2(nul, 1); close(nul); } }
        execl(program, program, (char*)NULL); _exit(127);
    }
    close(fds[0]);
    size_t off = 0;
    while (off < input_len) { ssize_t w = write(fds[1], input + off, input_len - off); if (w <= 0) break; off += (size_t)w; }
    close(fds[1]);
    struct rusage usage;
    if (wait4(pid, status, 0, &usage) < 0) return -1;
    clock_gettime(CLOCK_MONOTONIC, &b);
    *ms = ((b.tv_sec-a.tv_sec)*1000.0) + ((b.tv_nsec-a.tv_nsec)/1000000.0);
    *rss = usage.ru_maxrss;
    return 0;
}
int main(int argc, char **argv) {
    const char *program = argc > 1 ? argv[1] : ""./main"";
    signal(SIGPIPE, SIG_IGN);
    size_t cap = 65536; input = malloc(cap); if (!input) return 123;
    size_t r;
    while ((r = fread(input + input_len, 1, cap - input_len, stdin)) > 0) {
        input_len += r;
        if (input_len == cap) { cap *= 2; char *grown = realloc(input, cap); if (!grown) return 123; input = grown; }
    }
    double ms = 0, best; long rss = 0, rss2; int status = 0, status2;
    if (run_once(program, 0, &ms, &rss, &status) < 0) return 121;
    best = ms;
    if (WIFEXITED(status) && WEXITSTATUS(status) == 0 && ms < 500.0) {
        for (int i = 0; i < 2; i++) {
            double again;
            if (run_once(program, 1, &again, &rss2, &status2) == 0 && again < best) best = again;
        }
    }
    fprintf(stderr, ""__LAB_METRICS__%.4f,%ld\n"", best, rss);
    if (WIFEXITED(status)) return WEXITSTATUS(status);
    if (WIFSIGNALED(status)) { fprintf(stderr, ""__LAB_SIGNAL__%d\n"", WTERMSIG(status)); return 128 + WTERMSIG(status); }
    return 122;
}";

    internal static bool IsMeasuredComplexity(string? value) => value != null && IsComplexityClass(value);
    // Tahmin beklenenle uyumlu mu? Deneysel ölçümde O(n) ile O(n log n), O(1) ile O(log n)
    // birbirinden güvenilir biçimde ayrılamaz (log çarpanı ölçüm gürültüsü içinde kalır);
    // bu yüzden bu çiftler uyumlu sayılır, diğer sınıflar birebir eşleşmelidir.
    internal static bool ComplexityEquals(string? estimated, string? expected)
    {
        string a = NormalizeComplexity(estimated ?? "");
        string b = NormalizeComplexity(expected ?? "");
        if (a == b) return true;
        static bool Pair(string x, string y, string p, string q) => (x == p && y == q) || (x == q && y == p);
        return Pair(a, b, "O(N)", "O(NLOGN)") || Pair(a, b, "O(1)", "O(LOGN)");
    }

    private static string NormalizeComplexity(string value) => Regex.Replace(value ?? "", "\\s+", "").Replace("²", "^2").ToUpperInvariant();

    private static void SaveSubmission(CodeExecutionRequest request, CodeExecutionResponse response)
    {
        using var connection = DatabaseHelper.GetConnection();
        using var transaction = connection.BeginTransaction();
        try
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = @"INSERT INTO CodeSubmissions (ExamId, QuestionId, StudentName, SourceCode, CompileStatus, PointsAwarded, TestsPassed, TotalTests, CompileOutput)
                VALUES ($exam, $question, $student, $code, $status, $points, $passed, $total, $compileOutput); SELECT last_insert_rowid();";
            insert.Parameters.AddWithValue("$compileOutput", response.CompileOutput ?? string.Empty);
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
                result.CommandText = @"INSERT INTO TestCaseResults (SubmissionId, TestCaseId, Passed, ExecutionMilliseconds, ErrorMessage, ActualOutput)
                    VALUES ($submission, (SELECT Id FROM CodingTestCases WHERE QuestionId=$question ORDER BY Id LIMIT 1 OFFSET $offset), $passed, $ms, $error, $actual);";
                result.Parameters.AddWithValue("$actual", test.RawOutput ?? string.Empty);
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
            analysis.Parameters.AddWithValue("$confidence", IsComplexityClass(response.EstimatedTimeComplexity) ? 0.35 : 0);
            analysis.ExecuteNonQuery();
            transaction.Commit();
        }
        catch { transaction.Rollback(); throw; }
    }

    private sealed record ProcessResult(int ExitCode, string StdOut, string StdErr, double ElapsedMilliseconds, bool TimedOut);
}
