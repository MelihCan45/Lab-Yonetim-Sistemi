using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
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

    public class NetworkService
    {
        private static TcpListener? _listener;
        private static UdpClient? _discoveryListener;
        private static bool _isServerRunning = false;
        private const int DiscoveryPort = 5001;
        private const string DiscoveryRequest = "LAB_SERVER_DISCOVER";
        private static int _serverPort = 5000;
        private static readonly ExamService _examService = new ExamService();
        private static readonly LogService _logService = new LogService();
        private static readonly CodeExecutionService _codeExecutionService = new CodeExecutionService();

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
        public static void StartServer(int port = 5000)
        {
            if (_isServerRunning) return;

            try
            {
                _listener = new TcpListener(IPAddress.Any, port);
                _listener.Start();
                _isServerRunning = true;
                _serverPort = port;
                Console.WriteLine($">>> TCP SUNUCU BAŞLATILDI (Port: {port}) <<<");

                Task.Run(ListenClientsAsync);
                Task.Run(ListenForDiscoveryAsync);
            }
            catch (Exception ex)
            {
                Console.WriteLine($">>> SUNUCU BAŞLATMA HATASI: {ex.Message} <<<");
            }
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

            // Önce ağdaki diğer öğretmen bilgisayarlarını UDP broadcast ile ara.
            // UDP kullanılamazsa yerel bilgisayar kontrolünü yine de yapabilmeliyiz.
            try
            {
                using var udp = new UdpClient(AddressFamily.InterNetwork);
                udp.EnableBroadcast = true;
                byte[] requestBytes = Encoding.UTF8.GetBytes(DiscoveryRequest);
                await udp.SendAsync(requestBytes, requestBytes.Length,
                    new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));

                using var cancellation = new System.Threading.CancellationTokenSource(timeoutMilliseconds);
                try
                {
                    while (!cancellation.IsCancellationRequested)
                    {
                        UdpReceiveResult received = await udp.ReceiveAsync(cancellation.Token);
                        var server = JsonSerializer.Deserialize<ServerDiscoveryInfo>(
                            Encoding.UTF8.GetString(received.Buffer));
                        if (server == null || string.IsNullOrWhiteSpace(server.IpAddress))
                            continue;

                        server.IpAddress = received.RemoteEndPoint.Address.ToString();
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

            // Aynı bilgisayarda UDP broadcast loopback'e dönmeyebilir.
            // TCP portunu doğrudan kontrol ederek bu bilgisayarı listeye ekle.
            try
            {
                using var localClient = new TcpClient();
                using var localTimeout = new System.Threading.CancellationTokenSource(1500);
                await localClient.ConnectAsync(IPAddress.Loopback, _serverPort, localTimeout.Token);
                foundServers[IPAddress.Loopback.ToString()] = new ServerDiscoveryInfo
                {
                    Name = Environment.MachineName + " (Bu bilgisayar)",
                    IpAddress = IPAddress.Loopback.ToString(),
                    Port = _serverPort
                };
            }
            catch (Exception ex)
            {
                Console.WriteLine($">>> YEREL SUNUCU KONTROLÜ BAŞARISIZ: {ex.Message} <<<");
            }

            return foundServers.Values.OrderBy(x => x.Name).ToList();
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

                case "GET_EXAMS":
                    var exams = _examService.GetAllExams();
                    return JsonSerializer.Serialize(exams);

                case "GET_QUESTIONS":
                    if (int.TryParse(packet.Data, out int examId))
                    {
                        var questions = _examService.GetQuestionsForExam(examId);
                        return JsonSerializer.Serialize(questions);
                    }
                    return "[]";

                case "GET_PUBLISHED_RESULTS":
                    return JsonSerializer.Serialize(_examService.GetPublishedResultsByStudent(packet.Data ?? string.Empty));

                case "GET_MY_EXAMS":
                    return JsonSerializer.Serialize(_examService.GetResultsByStudent(packet.Data ?? string.Empty));

                case "START_EXAM":
                {
                    var startRequest = JsonSerializer.Deserialize<ExamStartRequest>(packet.Data ?? string.Empty);
                    if (startRequest == null) return "INVALID_REQUEST";
                    var publishedExam = _examService.GetAllExams().FirstOrDefault(x => x.Id == startRequest.ExamId && x.Status == "Published");
                    if (publishedExam == null) return "EXAM_NOT_AVAILABLE";
                    return _examService.TryStartExam(startRequest.ExamId, startRequest.StudentKey, startRequest.StudentName)
                        ? "STARTED" : "ALREADY_ATTEMPTED";
                }

                case "RUN_CODE":
                {
                    var codeRequest = JsonSerializer.Deserialize<CodeExecutionRequest>(packet.Data ?? string.Empty);
                    if (codeRequest == null) return JsonSerializer.Serialize(new CodeExecutionResponse { ErrorMessage = "Geçersiz kod değerlendirme isteği." });
                    var publishedExam = _examService.GetAllExams().FirstOrDefault(x => x.Id == codeRequest.ExamId && x.Status == "Published");
                    if (publishedExam == null) return JsonSerializer.Serialize(new CodeExecutionResponse { ErrorMessage = "Sınav aktif değil." });
                    codeRequest.StudentName = string.IsNullOrWhiteSpace(codeRequest.StudentName) ? "Bilinmeyen Öğrenci" : codeRequest.StudentName;
                    if (!_examService.HasActiveAttempt(codeRequest.ExamId, codeRequest.StudentName))
                        return JsonSerializer.Serialize(new CodeExecutionResponse { ErrorMessage = "Bu sınav için aktif katılım kaydınız bulunamadı." });
                    var evaluation = _codeExecutionService.ExecuteAndEvaluateAsync(codeRequest).GetAwaiter().GetResult();
                    return JsonSerializer.Serialize(evaluation);
                }

                case "SUBMIT_RESULT":
                    var result = JsonSerializer.Deserialize<ExamResult>(packet.Data);
                    if (result != null)
                    {
                        _examService.SaveExamResult(result);
                        _logService.SinavGonderimKaydet(result.StudentName, $"{result.ExamTitle} -> Ağ Üzerinden Teslim", (int)result.Score);
                        return "SUCCESS";
                    }
                    return "FAIL";

                default:
                    return "UNKNOWN_COMMAND";
            }
        }

        public static string GetLocalIPAddress()
        {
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
    public class ServerDiscoveryInfo
    {
        public string Name { get; set; } = "Öğretmen Bilgisayarı";
        public string IpAddress { get; set; } = string.Empty;
        public int Port { get; set; } = 5000;

        public override string ToString() => $"{Name} ({IpAddress})";
    }
}