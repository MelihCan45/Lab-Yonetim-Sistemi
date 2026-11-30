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

    public class NetworkService
    {
        private static TcpListener? _listener;
        private static bool _isServerRunning = false;
        private static readonly ExamService _examService = new ExamService();
        private static readonly LogService _logService = new LogService();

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
                Console.WriteLine($">>> TCP SUNUCU BAŞLATILDI (Port: {port}) <<<");

                Task.Run(ListenClientsAsync);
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
}