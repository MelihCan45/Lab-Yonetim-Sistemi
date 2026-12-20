using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using App.Models;

namespace App.Services
{
    public class NetworkPacket
    {
        public string Command { get; set; } = string.Empty;
        public string Data { get; set; } = string.Empty;
    }

    public class ExamStartRequest
    {
        public int ExamId { get; set; }
        public string StudentKey { get; set; } = string.Empty;
        public string StudentName { get; set; } = string.Empty;
    }

    /// <summary>Sunucunun SUBMIT_RESULT isteğine verdiği cevap.</summary>
    public class SubmitResultResponse
    {
        // SUCCESS, TIME_EXPIRED, NO_ACTIVE_ATTEMPT, EXAM_NOT_AVAILABLE, INVALID_REQUEST
        public string Status { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        // Sunucunun hesapladığı sonuç (yalnızca SUCCESS durumunda dolu).
        public ExamResult? Result { get; set; }
    }

    public class NetworkService
    {
        private static TcpListener? _listener;
        private static UdpClient? _discoveryListener;
        private static bool _isServerRunning = false;
        public static bool IsServerRunning => _isServerRunning;
        private const int DiscoveryPort = 5001;
        private const string DiscoveryRequest = "LAB_SERVER_DISCOVER";
        private static int _serverPort = 5000;
        // 5000 doluysa (ör. macOS'ta AirPlay Alıcısı bu portu kullanır) sıradaki port denenir.
        public static readonly int[] CandidatePorts = { 5000, 5050, 5100 };
        public static int ServerPort => _serverPort;
        public static string LastStartError { get; private set; } = string.Empty;
        private static readonly ExamService _examService = new ExamService();
        private static readonly LogService _logService = new LogService();
        private static readonly CodeExecutionService _codeExecutionService = new CodeExecutionService();
        private static readonly ExamGradingService _gradingService = new ExamGradingService();

        // Süre dolunca öğrenci otomatik teslim eder; kodlama sorularını son kez çalıştırma ve
        // ağ gecikmesi için sınav süresine bu kadar ek pay tanınır. Sonrasındaki teslimler reddedilir.
        private static readonly TimeSpan SubmissionGracePeriod = TimeSpan.FromMinutes(2);
        private static readonly object SubmitLock = new();

        /// <summary>Öğrencinin sınav süresi (ek pay dahil) hâlâ devam ediyor mu?</summary>
        private static bool IsWithinExamTime(Exam exam, DateTime startedAt, bool includeGrace = true)
        {
            int durationMinutes = exam.DurationMinutes > 0 ? exam.DurationMinutes : 15;
            var deadline = startedAt.AddMinutes(durationMinutes);
            return DateTime.Now <= (includeGrace ? deadline.Add(SubmissionGracePeriod) : deadline);
        }

        /// <summary>Öğrencinin sınavda kalan süresi (saniye); sayaç öğretmen bilgisayarının saatine göre ayarlanır.</summary>
        private static int GetRemainingSeconds(Exam exam, DateTime startedAt)
        {
            int durationMinutes = exam.DurationMinutes > 0 ? exam.DurationMinutes : 15;
            return Math.Max(0, (int)(startedAt.AddMinutes(durationMinutes) - DateTime.Now).TotalSeconds);
        }

        // Aktif öğrencileri sunucu hafızasında tutan liste
        private static readonly ConcurrentDictionary<string, ActiveStudentInfo> _activeStudents = new();

        public static List<ActiveStudentInfo> GetActiveStudents()
        {
            var cutoff = DateTime.Now.AddMinutes(-2);
            return _activeStudents.Values
                .Where(s => s.LastSeen >= cutoff)
                .OrderByDescending(s => s.LastSeen)
                .ToList();
        }

        // --- SUNUCU KISMI (Eğitmen Bilgisayarı İçin) ---
        /// <summary>Sunucuyu ilk boş adaydaki portta başlatır. Başarılıysa true döner.</summary>
        public static bool StartServer()
        {
            if (_isServerRunning) return true;

            var errors = new List<string>();
            foreach (int port in CandidatePorts)
            {
                try
                {
                    var listener = new TcpListener(IPAddress.Any, port);
                    listener.Start();
                    _listener = listener;
                    _isServerRunning = true;
                    _serverPort = port;
                    LastStartError = string.Empty;
                    Console.WriteLine($">>> TCP SUNUCU BAŞLATILDI (Port: {port}) <<<");

                    Task.Run(ListenClientsAsync);
                    Task.Run(ListenForDiscoveryAsync);
                    return true;
                }
                catch (Exception ex)
                {
                    errors.Add($"{port}: {ex.Message}");
                    Console.WriteLine($">>> SUNUCU BAŞLATMA HATASI (Port {port}): {ex.Message} <<<");
                }
            }

            LastStartError = "Portlar kullanımda (" + string.Join("; ", errors) + ")";
            return false;
        }

        // Öğretmen oturumu kapatılınca sunucu da kapanır; böylece aynı bilgisayarda
        // öğrenci olarak giriş yapıldığında bu bilgisayar öğretmen sunucusu gibi görünmez.
        public static void StopServer()
        {
            if (!_isServerRunning) return;

            _isServerRunning = false;
            try { _listener?.Stop(); } catch { }
            try { _discoveryListener?.Close(); } catch { }
            _listener = null;
            _discoveryListener = null;
            _activeStudents.Clear();
            Console.WriteLine(">>> TCP SUNUCU DURDURULDU <<<");
        }

        private static async Task ListenClientsAsync()
        {
            while (_isServerRunning && _listener != null)
            {
                try
                {
                    TcpClient client = await _listener.AcceptTcpClientAsync();
                    _ = Task.Run(() => HandleClientAsync(client));
                }
                catch
                {
                    break;
                }
            }
        }

        // Öğretmen bilgisayarı UDP üzerinden gelen keşif isteklerine yanıt verir.
        private static async Task ListenForDiscoveryAsync()
        {
            try
            {
                _discoveryListener = new UdpClient(DiscoveryPort);

                while (_isServerRunning)
                {
                    UdpReceiveResult received = await _discoveryListener.ReceiveAsync();
                    string message = Encoding.UTF8.GetString(received.Buffer);

                    if (!string.Equals(message, DiscoveryRequest, StringComparison.Ordinal))
                        continue;

                    var response = new ServerDiscoveryInfo
                    {
                        Name = Environment.MachineName,
                        IpAddress = GetLocalIPAddress(),
                        Port = _serverPort
                    };

                    byte[] responseBytes = Encoding.UTF8.GetBytes(
                        JsonSerializer.Serialize(response));

                    await _discoveryListener.SendAsync(
                        responseBytes, responseBytes.Length, received.RemoteEndPoint);
                }
            }
            catch (ObjectDisposedException)
            {
                // Sunucu kapatılırken UDP dinleyicisi kapatılırsa normaldir.
            }
            catch (SocketException ex)
            {
                Console.WriteLine($">>> UDP KEŞİF HATASI: {ex.Message} <<<");
            }
            catch (Exception ex)
            {
                Console.WriteLine($">>> UDP KEŞİF HATASI: {ex.Message} <<<");
            }
        }

        // Öğrenci bilgisayarı aynı yerel ağdaki öğretmen sunucularını arar.
        public static async Task<List<ServerDiscoveryInfo>> DiscoverServersAsync(
            int timeoutMilliseconds = 3000)
        {
            var foundServers = new Dictionary<string, ServerDiscoveryInfo>();
            var ownAddresses = new HashSet<string>(
                GetLocalIPv4Interfaces().Select(x => x.Address.ToString()));

            // Ağdaki öğretmen bilgisayarlarını UDP broadcast ile ara.
            // Windows 255.255.255.255 adresine yalnızca tek bir ağ kartından gönderir;
            // Docker/VirtualBox gibi sanal kartlar varsa istek yanlış karttan çıkabilir.
            // Bu yüzden her ağ kartının kendi alt ağ yayın adresine de ayrıca gönderilir.
            try
            {
                using var udp = new UdpClient(AddressFamily.InterNetwork);
                udp.EnableBroadcast = true;
                byte[] requestBytes = Encoding.UTF8.GetBytes(DiscoveryRequest);

                var targets = new HashSet<IPAddress> { IPAddress.Broadcast };
                foreach (var nic in GetLocalIPv4Interfaces())
                {
                    if (nic.Broadcast != null)
                        targets.Add(nic.Broadcast);
                }

                foreach (var target in targets)
                {
                    try
                    {
                        await udp.SendAsync(requestBytes, requestBytes.Length,
                            new IPEndPoint(target, DiscoveryPort));
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($">>> UDP YAYIN HATASI ({target}): {ex.Message} <<<");
                    }
                }

                using var cancellation = new System.Threading.CancellationTokenSource(timeoutMilliseconds);
                try
                {
                    while (!cancellation.IsCancellationRequested)
                    {
                        UdpReceiveResult received = await udp.ReceiveAsync(cancellation.Token);
                        ServerDiscoveryInfo? server;
                        try
                        {
                            server = JsonSerializer.Deserialize<ServerDiscoveryInfo>(
                                Encoding.UTF8.GetString(received.Buffer));
                        }
                        catch (JsonException)
                        {
                            continue;
                        }
                        if (server == null)
                            continue;

                        string senderIp = received.RemoteEndPoint.Address.ToString();

                        // Bu bilgisayarın kendi cevabı aşağıdaki yerel kontrolde ele alınır.
                        if (ownAddresses.Contains(senderIp) || IPAddress.IsLoopback(received.RemoteEndPoint.Address))
                            continue;

                        server.IpAddress = senderIp;
                        if (!foundServers.ContainsKey(server.IpAddress))
                            foundServers.Add(server.IpAddress, server);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Arama süresi doldu.
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($">>> UDP SUNUCU ARAMA HATASI: {ex.Message} <<<");
            }

            // Bazı Wi-Fi ağları ve güvenlik duvarları UDP yayınını engeller; o zaman
            // IP elle yazılınca bağlanılır ama tarama bir şey bulamaz. Bu durumda
            // aynı alt ağdaki adresleri doğrudan TCP ile yoklayarak öğretmeni ara.
            if (foundServers.Count == 0)
            {
                foreach (var server in await ScanSubnetForServersAsync(ownAddresses))
                {
                    if (!foundServers.ContainsKey(server.IpAddress))
                        foundServers.Add(server.IpAddress, server);
                }
            }

            var result = foundServers.Values.OrderBy(x => x.Name).ToList();

            // Aynı bilgisayarda öğretmen oturumu gerçekten açıksa (ör. tek bilgisayarda deneme)
            // bu bilgisayarı da listeye ekle; ama ağdaki öğretmenlerden sonra gelsin ki
            // otomatik seçim öğrencinin kendi bilgisayarına düşmesin.
            // Portun açık olması yetmez: sunucunun PING isteğine doğru cevap vermesi gerekir.
            int? localPort = await FindLocalTeacherServerPortAsync();
            if (localPort.HasValue)
            {
                result.Add(new ServerDiscoveryInfo
                {
                    Name = Environment.MachineName + " (Bu bilgisayar)",
                    IpAddress = IPAddress.Loopback.ToString(),
                    Port = localPort.Value
                });
            }

            return result;
        }

        // Gerçek ağ kartlarının /24 aralığındaki her adresin aday portlarına bağlanmayı dener.
        // Yanıt veren ve kendini öğretmen sunucusu olarak tanıtan adresler listelenir.
        private static async Task<List<ServerDiscoveryInfo>> ScanSubnetForServersAsync(HashSet<string> ownAddresses)
        {
            var hosts = new HashSet<string>();
            foreach (var nic in GetLocalIPv4Interfaces()
                         .Where(x => !x.IsVirtual && !x.Address.ToString().StartsWith("169.254.")))
            {
                byte[] b = nic.Address.GetAddressBytes();
                for (int i = 1; i < 255; i++)
                {
                    string ip = $"{b[0]}.{b[1]}.{b[2]}.{i}";
                    if (!ownAddresses.Contains(ip))
                        hosts.Add(ip);
                }
            }

            var found = new System.Collections.Concurrent.ConcurrentDictionary<string, ServerDiscoveryInfo>();
            using var limiter = new System.Threading.SemaphoreSlim(128);
            var tasks = hosts.SelectMany(ip => CandidatePorts.Select(port => Task.Run(async () =>
            {
                await limiter.WaitAsync();
                try
                {
                    var info = await TryGetServerInfoAsync(ip, port);
                    if (info != null)
                        found.TryAdd(ip, info);
                }
                finally
                {
                    limiter.Release();
                }
            }))).ToList();
            await Task.WhenAll(tasks);
            return found.Values.ToList();
        }

        private static async Task<ServerDiscoveryInfo?> TryGetServerInfoAsync(string ip, int port)
        {
            try
            {
                using var client = new TcpClient();
                using (var connectTimeout = new System.Threading.CancellationTokenSource(400))
                    await client.ConnectAsync(IPAddress.Parse(ip), port, connectTimeout.Token);

                using var timeout = new System.Threading.CancellationTokenSource(1500);
                using NetworkStream stream = client.GetStream();
                using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                using var reader = new StreamReader(stream, Encoding.UTF8);

                string request = JsonSerializer.Serialize(new NetworkPacket { Command = "SERVER_INFO" });
                await writer.WriteLineAsync(request.AsMemory(), timeout.Token);
                string? response = await reader.ReadLineAsync(timeout.Token);
                if (string.IsNullOrWhiteSpace(response) || !response.TrimStart().StartsWith("{"))
                    return null;

                var info = JsonSerializer.Deserialize<ServerDiscoveryInfo>(response);
                if (info == null)
                    return null;
                info.IpAddress = ip;
                info.Port = port;
                return info;
            }
            catch
            {
                return null;
            }
        }

        // Bu bilgisayarda çalışan bir öğretmen sunucusu var mı? Aday portlarda PING dener.
        private static async Task<int?> FindLocalTeacherServerPortAsync()
        {
            foreach (int port in CandidatePorts)
            {
                if (await IsLocalTeacherServerRunningAsync(port))
                    return port;
            }
            return null;
        }

        private static async Task<bool> IsLocalTeacherServerRunningAsync(int port)
        {
            try
            {
                using var localClient = new TcpClient();
                using var localTimeout = new System.Threading.CancellationTokenSource(1500);
                await localClient.ConnectAsync(IPAddress.Loopback, port, localTimeout.Token);

                using NetworkStream stream = localClient.GetStream();
                using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                using var reader = new StreamReader(stream, Encoding.UTF8);

                string request = JsonSerializer.Serialize(new NetworkPacket { Command = "PING" });
                await writer.WriteLineAsync(request.AsMemory(), localTimeout.Token);
                string? response = await reader.ReadLineAsync(localTimeout.Token);
                return string.Equals(response, "PONG", StringComparison.Ordinal);
            }
            catch (Exception ex)
            {
                Console.WriteLine($">>> YEREL SUNUCU KONTROLÜ BAŞARISIZ: {ex.Message} <<<");
                return false;
            }
        }

        private static async Task HandleClientAsync(TcpClient client)
        {
            using (client)
            using (NetworkStream stream = client.GetStream())
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
            using (StreamWriter writer = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true })
            {
                try
                {
                    string clientIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "Bilinmiyor";
                    string? rawMessage = await reader.ReadLineAsync();
                    if (string.IsNullOrEmpty(rawMessage)) return;

                    var packet = JsonSerializer.Deserialize<NetworkPacket>(rawMessage);
                    if (packet == null) return;

                    string responseJson = ProcessCommand(packet, clientIp);
                    await writer.WriteLineAsync(responseJson);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($">>> İSTEMCİ İŞLEME HATASI: {ex.Message} <<<");
                }
            }
        }

        private static string ProcessCommand(NetworkPacket packet, string clientIp = "")
        {
            switch (packet.Command)
            {
                case "HEARTBEAT":
                    var parts = (packet.Data ?? "").Split('|');
                    string name = parts.Length > 0 && !string.IsNullOrWhiteSpace(parts[0]) ? parts[0] : "Bilinmeyen Öğrenci";
                    string status = parts.Length > 1 ? parts[1] : "Çevrimiçi";

                    _activeStudents[name] = new ActiveStudentInfo
                    {
                        StudentName = name,
                        Status = status,
                        IpAddress = clientIp,
                        LastSeen = DateTime.Now
                    };
                    return "OK";

                case "PING":
                    return "PONG";

                // UDP keşfi engellendiğinde öğrenci TCP ile tarar; öğretmen kendini tanıtır.
                case "SERVER_INFO":
                    return JsonSerializer.Serialize(new ServerDiscoveryInfo
                    {
                        Name = Environment.MachineName,
                        IpAddress = GetLocalIPAddress(),
                        Port = _serverPort
                    });

                case "GET_EXAMS":
                    var exams = _examService.GetAllExams();
                    return JsonSerializer.Serialize(exams);

                case "GET_QUESTIONS":
                    // Taslak sınavların soruları öğrencilere gönderilmez.
                    if (int.TryParse(packet.Data, out int examId) &&
                        _examService.GetAllExams().Any(x => x.Id == examId && x.Status != "Draft"))
                    {
                        var questions = _examService.GetQuestionsForExam(examId);
                        // Doğru cevaplar öğrenci bilgisayarına gönderilmez; puanlama sunucuda yapılır.
                        foreach (var question in questions)
                            question.CorrectAnswer = string.Empty;
                        return JsonSerializer.Serialize(questions);
                    }
                    return "[]";

                case "GET_PUBLISHED_RESULTS":
                    return JsonSerializer.Serialize(_examService.GetPublishedResultsByStudent(packet.Data ?? string.Empty));

                // Öğrenci, sonucu yayınlanmış sınavında soru soru cevaplarını ve hatalarını görür.
                case "GET_MY_ANSWER_DETAILS":
                {
                    var req = JsonSerializer.Deserialize<AnswerDetailsRequest>(packet.Data ?? "{}");
                    if (req == null || string.IsNullOrWhiteSpace(req.StudentName))
                        return "[]";
                    var saved = GetSavedResult(req.ExamId, req.StudentName);
                    if (saved == null || !saved.IsPublished)
                        return "NOT_PUBLISHED";
                    return JsonSerializer.Serialize(new ReportingService().GetAnswerDetails(req.ExamId, req.StudentName, forStudent: true));
                }

                case "GET_MY_EXAMS":
                {
                    // Yayınlanmamış sonuçların puanı ve ayrıntıları öğrenciye gönderilmez.
                    var myResults = _examService.GetResultsByStudent(packet.Data ?? string.Empty);
                    foreach (var r in myResults.Where(r => !r.IsPublished))
                    {
                        r.Score = 0;
                        r.CorrectCount = 0;
                        r.Details = string.Empty;
                        r.Answers = new List<StudentAnswerRecord>();
                    }
                    return JsonSerializer.Serialize(myResults);
                }

                case "START_EXAM":
                {
                    var startRequest = JsonSerializer.Deserialize<ExamStartRequest>(packet.Data ?? string.Empty);
                    if (startRequest == null || string.IsNullOrWhiteSpace(startRequest.StudentKey) || string.IsNullOrWhiteSpace(startRequest.StudentName))
                        return "INVALID_REQUEST";
                    string startKey = startRequest.StudentKey.Trim();
                    string startName = startRequest.StudentName.Trim();
                    var publishedExam = _examService.GetAllExams().FirstOrDefault(x => x.Id == startRequest.ExamId && x.Status == "Published");
                    if (publishedExam == null) return "EXAM_NOT_AVAILABLE";

                    // Sonuçlar ad-soyadla tutulduğu için aynı adla başka bir hesabın girmesine izin verilmez.
                    if (_examService.HasAttemptWithOtherKey(publishedExam.Id, startName, startKey))
                        return "NAME_CONFLICT";

                    if (!_examService.TryStartExam(publishedExam.Id, startKey, startName))
                    {
                        // Uygulama kapanan/çöken öğrenci süresi bitmediyse kaldığı yerden devam eder.
                        var existing = _examService.GetAttemptByKey(publishedExam.Id, startKey);
                        if (existing == null || existing.Value.Status != "Started" || !IsWithinExamTime(publishedExam, existing.Value.StartedAt, includeGrace: false))
                            return "ALREADY_ATTEMPTED";
                        return $"STARTED|{GetRemainingSeconds(publishedExam, existing.Value.StartedAt)}";
                    }

                    var created = _examService.GetAttemptByKey(publishedExam.Id, startKey);
                    return $"STARTED|{(created == null ? publishedExam.DurationMinutes * 60 : GetRemainingSeconds(publishedExam, created.Value.StartedAt))}";
                }

                case "RUN_CODE":
                {
                    var codeRequest = JsonSerializer.Deserialize<CodeExecutionRequest>(packet.Data ?? string.Empty);
                    if (codeRequest == null) return JsonSerializer.Serialize(new CodeExecutionResponse { ErrorMessage = "Geçersiz kod değerlendirme isteği." });
                    // Öğretmen sınavı kapatsa da (Closed) süresi devam eden öğrenciler kodunu test edebilir.
                    var publishedExam = _examService.GetAllExams().FirstOrDefault(x => x.Id == codeRequest.ExamId && x.Status != "Draft");
                    if (publishedExam == null) return JsonSerializer.Serialize(new CodeExecutionResponse { ErrorMessage = "Sınav aktif değil." });
                    codeRequest.StudentName = string.IsNullOrWhiteSpace(codeRequest.StudentName) ? "Bilinmeyen Öğrenci" : codeRequest.StudentName;
                    var codeAttempt = _examService.GetAttempt(codeRequest.ExamId, codeRequest.StudentName);
                    if (codeAttempt == null || codeAttempt.Value.Status != "Started")
                        return JsonSerializer.Serialize(new CodeExecutionResponse { ErrorMessage = "Bu sınav için aktif katılım kaydınız bulunamadı." });
                    if (!IsWithinExamTime(publishedExam, codeAttempt.Value.StartedAt))
                        return JsonSerializer.Serialize(new CodeExecutionResponse { ErrorMessage = "Sınav süreniz doldu; kod artık değerlendirilemez." });
                    var evaluation = _codeExecutionService.ExecuteAndEvaluateAsync(codeRequest).GetAwaiter().GetResult();
                    // Puan ve karmaşıklık tahmini teslimden önce öğrenciye gösterilmez; sunucuda kaydedilir,
                    // öğretmen raporlarında görünür. Öğrenciye yalnızca derleme ve test geçti/kaldı bilgisi gider.
                    evaluation.PointsAwarded = 0;
                    evaluation.EstimatedTimeComplexity = string.Empty;
                    evaluation.EstimatedSpaceComplexity = string.Empty;
                    evaluation.ExpectedTimeComplexity = string.Empty;
                    evaluation.TimeComplexityMatched = null;
                    evaluation.SpaceComplexityMatched = null;
                    evaluation.AnalysisNote = string.Empty;
                    foreach (var test in evaluation.TestResults)
                    {
                        test.ExecutionMilliseconds = 0;
                        test.MemoryBytes = 0;
                        test.RawOutput = string.Empty;
                    }
                    return JsonSerializer.Serialize(evaluation);
                }

                // Canlı derleme kontrolü: yalnızca derler, test çalıştırmaz ve puan kaydetmez.
                case "COMPILE_CODE":
                {
                    var compileRequest = JsonSerializer.Deserialize<CodeExecutionRequest>(packet.Data ?? string.Empty);
                    if (compileRequest == null) return JsonSerializer.Serialize(new CompileCheckResponse { Message = "Geçersiz derleme isteği." });
                    var compileExam = _examService.GetAllExams().FirstOrDefault(x => x.Id == compileRequest.ExamId && x.Status != "Draft");
                    var compileAttempt = compileExam == null ? null : _examService.GetAttempt(compileRequest.ExamId, compileRequest.StudentName ?? string.Empty);
                    if (compileExam == null || compileAttempt == null || compileAttempt.Value.Status != "Started")
                        return JsonSerializer.Serialize(new CompileCheckResponse { Message = "Bu sınav için aktif katılım kaydınız bulunamadı." });
                    return JsonSerializer.Serialize(_codeExecutionService.CompileOnlyAsync(compileRequest).GetAwaiter().GetResult());
                }

                case "SUBMIT_RESULT":
                    // Aynı anda gelen iki teslim (çift tıklama, iki bilgisayardan aynı hesap) mükerrer sonuç
                    // oluşturmasın diye teslimler sırayla işlenir.
                    lock (SubmitLock)
                        return JsonSerializer.Serialize(HandleSubmitResult(packet.Data));

                default:
                    return "UNKNOWN_COMMAND";
            }
        }

        // Öğrencinin teslimini doğrular: aktif katılım ve süre kontrolü yapılır,
        // puan öğrencinin gönderdiği değerle değil sunucudaki doğru cevaplarla hesaplanır.
        private static SubmitResultResponse HandleSubmitResult(string? data)
        {
            ExamResult? submitted;
            try
            {
                submitted = JsonSerializer.Deserialize<ExamResult>(data ?? string.Empty);
            }
            catch (JsonException)
            {
                submitted = null;
            }
            if (submitted == null || submitted.ExamId <= 0 || string.IsNullOrWhiteSpace(submitted.StudentName))
                return new SubmitResultResponse { Status = "INVALID_REQUEST", Message = "Teslim bilgisi okunamadı." };

            string studentName = submitted.StudentName.Trim();
            var exam = _examService.GetAllExams().FirstOrDefault(x => x.Id == submitted.ExamId);
            if (exam == null)
                return new SubmitResultResponse { Status = "EXAM_NOT_AVAILABLE", Message = "Sınav bulunamadı." };

            var attempt = _examService.GetAttempt(exam.Id, studentName);
            if (attempt == null)
                return new SubmitResultResponse { Status = "NO_ACTIVE_ATTEMPT", Message = "Bu sınav için katılım kaydınız bulunamadı." };

            if (attempt.Value.Status == "Submitted")
                return new SubmitResultResponse { Status = "SUCCESS", Message = "Sınav zaten teslim edilmiş.", Result = GetSavedResult(exam.Id, studentName) };

            if (attempt.Value.Status != "Started")
                return new SubmitResultResponse { Status = "TIME_EXPIRED", Message = "Sınav süreniz dolduğu için teslim kabul edilmedi." };

            if (!IsWithinExamTime(exam, attempt.Value.StartedAt))
            {
                _examService.MarkAttemptExpired(exam.Id, studentName);
                _logService.SinavGonderimKaydet(studentName, $"{exam.Title} -> Süre dolduktan sonra teslim denemesi REDDEDİLDİ", 0);
                return new SubmitResultResponse { Status = "TIME_EXPIRED", Message = "Sınav süreniz dolduğu için teslim kabul edilmedi." };
            }

            var graded = _gradingService.Grade(exam, studentName, submitted.Answers, attempt.Value.StartedAt);
            _examService.SaveExamResult(graded);
            _logService.SinavGonderimKaydet(studentName, $"{exam.Title} -> Ağ Üzerinden Teslim", (int)graded.Score);
            return new SubmitResultResponse { Status = "SUCCESS", Result = graded };
        }

        private static ExamResult? GetSavedResult(int examId, string studentName)
        {
            return _examService.GetResultsByStudent(studentName).FirstOrDefault(x => x.ExamId == examId);
        }

        private sealed record LocalIPv4Interface(IPAddress Address, IPAddress? Broadcast, bool HasGateway, bool IsVirtual);

        // Bu bilgisayarın açık, gerçek IPv4 ağ kartlarını döndürür.
        private static List<LocalIPv4Interface> GetLocalIPv4Interfaces()
        {
            var list = new List<LocalIPv4Interface>();
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                        continue;

                    IPInterfaceProperties props = nic.GetIPProperties();
                    bool hasGateway = props.GatewayAddresses.Any(g =>
                        g.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !g.Address.Equals(IPAddress.Any));

                    string description = (nic.Name + " " + nic.Description).ToLowerInvariant();
                    bool isVirtual = description.Contains("virtual") || description.Contains("vethernet") ||
                                     description.Contains("docker") || description.Contains("vmware") ||
                                     description.Contains("hyper-v") || description.Contains("wsl") ||
                                     description.Contains("vbox");

                    foreach (var unicast in props.UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily != AddressFamily.InterNetwork ||
                            IPAddress.IsLoopback(unicast.Address))
                            continue;

                        IPAddress? broadcast = null;
                        IPAddress? mask = unicast.IPv4Mask;
                        if (mask != null && !mask.Equals(IPAddress.Any))
                        {
                            byte[] ip = unicast.Address.GetAddressBytes();
                            byte[] m = mask.GetAddressBytes();
                            byte[] b = new byte[4];
                            for (int i = 0; i < 4; i++)
                                b[i] = (byte)(ip[i] | ~m[i]);
                            broadcast = new IPAddress(b);
                        }

                        list.Add(new LocalIPv4Interface(unicast.Address, broadcast, hasGateway, isVirtual));
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($">>> AĞ KARTI LİSTELEME HATASI: {ex.Message} <<<");
            }
            return list;
        }

        // Öğretmen ekranında gösterilen LAN IP'si: önce varsayılan ağ geçidi olan
        // gerçek ağ kartı seçilir, sanal kartlar (Docker, Hyper-V vb.) en sona kalır.
        public static string GetLocalIPAddress()
        {
            var best = GetLocalIPv4Interfaces()
                .Where(x => !x.Address.ToString().StartsWith("169.254."))
                .OrderByDescending(x => x.HasGateway)
                .ThenBy(x => x.IsVirtual)
                .FirstOrDefault();
            if (best != null)
                return best.Address.ToString();

            try
            {
                var host = Dns.GetHostEntry(Dns.GetHostName());
                foreach (var ip in host.AddressList)
                {
                    if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                    {
                        return ip.ToString();
                    }
                }
            }
            catch { }
            return "127.0.0.1";
        }

        // --- İSTEMCİ KISMI (Öğrenci Bilgisayarı İçin) ---
        public static async Task<string> SendRequestAsync(string serverIp, int port, string command, string data = "")
        {
            try
            {
                using TcpClient client = new TcpClient();
                var connectTask = client.ConnectAsync(serverIp, port);
                if (await Task.WhenAny(connectTask, Task.Delay(3000)) != connectTask)
                {
                    throw new TimeoutException("Sunucuya bağlanılamadı.");
                }

                using NetworkStream stream = client.GetStream();
                using StreamReader reader = new StreamReader(stream, Encoding.UTF8);
                using StreamWriter writer = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true };

                var packet = new NetworkPacket { Command = command, Data = data };
                string jsonPacket = JsonSerializer.Serialize(packet);

                await writer.WriteLineAsync(jsonPacket);
                string? response = await reader.ReadLineAsync();

                return response ?? string.Empty;
            }
            catch (Exception ex)
            {
                Console.WriteLine($">>> AĞ İSTEK HATASI ({serverIp}): {ex.Message} <<<");
                return string.Empty;
            }
        }
    }
    public class AnswerDetailsRequest
    {
        public int ExamId { get; set; }
        public string StudentName { get; set; } = string.Empty;
    }

    public class ServerDiscoveryInfo
    {
        public string Name { get; set; } = "Öğretmen Bilgisayarı";
        public string IpAddress { get; set; } = string.Empty;
        public int Port { get; set; } = 5000;

        public override string ToString() => $"{Name} ({IpAddress})";
    }
}