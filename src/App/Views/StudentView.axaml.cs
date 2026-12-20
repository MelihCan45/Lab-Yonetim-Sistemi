using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using App.Models;
using App.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace App.Views
{
    public partial class StudentView : UserControl
    {
        private readonly ExamService _examService;
        private readonly LogService _logService;
        private Exam? _currentExam;
        private readonly User? _currentUser;
        private List<Question> _currentQuestions = new();

        // Sadece sunucudan (eğitmenden) gelen sınavlar
        private List<Exam> _networkExams = new();
        private List<ServerDiscoveryInfo> _discoveredServers = new();
        private int _selectedServerPort = 5000;
        // Bağlanılan öğretmen bilgisayarının IP adresi (port ayrı tutulur).
        private string _serverIp = string.Empty;
        private int _autoSubmitRetries;

        // Geri sayım sayacı değişkenleri
        private DispatcherTimer? _examTimer;
        private TimeSpan _remainingTime;
        private DateTime _examStartedAt;
        private bool _submissionInProgress;

        // Eğitmene canlı durum sinyali (HEARTBEAT) gönderen zamanlayıcı
        private DispatcherTimer? _heartbeatTimer;
        private string _currentActivityStatus = "Çevrimiçi (Beklemede)";

        public StudentView(User? currentUser)
        {
            InitializeComponent();
            _examService = new ExamService();
            _logService = new LogService();
            _currentUser = currentUser;
            TxtStudentWelcome.Text = currentUser == null ? "Hoş geldin!" : $"Merhaba, {currentUser.FullName} 👋";
            UpdateStudentDashboardStats();

            StartHeartbeat();
            ShowConnectionPrompt();
        }

        public StudentView()
        {
            InitializeComponent();
            _examService = new ExamService();
            _logService = new LogService();

            StartHeartbeat();
            ShowConnectionPrompt();
        }

        private void ShowConnectionPrompt()
        {
            ActiveExamsListBox.ItemsSource = null;
            TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Orange;
            TxtStudentStatus.Text = "Öğretmen sunucusunu bulmak için 'Sunucuları Tara' düğmesine basın veya öğretmenin IP adresini yazıp 'Bağlan'a basın.";
        }

        // Tarama öğretmeni bulamazsa (ör. ağ broadcast'i engelliyorsa) IP elle girilir.
        private void OnConnectManualClick(object? sender, RoutedEventArgs e)
        {
            // "192.168.1.25" veya port farklıysa "192.168.1.25:5050" biçiminde yazılabilir.
            string text = TxtServerIpInput?.Text?.Trim() ?? string.Empty;
            string ip = text;
            int port = 5000;
            int colon = text.LastIndexOf(':');
            if (colon > 0 && int.TryParse(text[(colon + 1)..], out int parsedPort) && parsedPort > 0 && parsedPort <= 65535)
            {
                ip = text[..colon];
                port = parsedPort;
            }
            if (!System.Net.IPAddress.TryParse(ip, out _))
            {
                TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Orange;
                TxtStudentStatus.Text = "Geçerli bir IP adresi yazın (ör. 192.168.1.25 veya 192.168.1.25:5050). Öğretmen ekranının üstünde 'LAN IP' olarak görünür.";
                return;
            }

            CmbTeacherServers.SelectedItem = null;
            _serverIp = ip;
            _selectedServerPort = port;
            LoadPublishedExams();
        }

        private void OnTeacherServerSelectionChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (CmbTeacherServers.SelectedItem is not ServerDiscoveryInfo selected)
                return;

            TxtServerIpInput.Text = selected.Port == 5000 ? selected.IpAddress : $"{selected.IpAddress}:{selected.Port}";
            _serverIp = selected.IpAddress;
            _selectedServerPort = selected.Port > 0 ? selected.Port : 5000;
            LoadPublishedExams();
        }

        private async void OnDiscoverServersClick(object? sender, RoutedEventArgs e)
        {
            CmbTeacherServers.IsEnabled = false;
            TxtStudentStatus.Foreground = Avalonia.Media.Brushes.LightBlue;
            TxtStudentStatus.Text = "Ağdaki öğretmen bilgisayarları aranıyor...";
            ActiveExamsListBox.ItemsSource = null;

            try
            {
                _discoveredServers = await NetworkService.DiscoverServersAsync();
                CmbTeacherServers.ItemsSource = _discoveredServers;

                if (_discoveredServers.Count == 0)
                {
                    TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Orange;
                    TxtStudentStatus.Text = "Öğretmen sunucusu bulunamadı. Öğretmen hesabıyla giriş yapıldığından ve iki bilgisayarın aynı ağda olduğundan emin olun. Olmazsa öğretmenin IP adresini yazıp 'Bağlan'a basın.";
                    return;
                }

                // Tek sunucu varsa otomatik seçilir; birden fazlaysa ilk sonuç seçili gelir.
                CmbTeacherServers.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Red;
                TxtStudentStatus.Text = $"Sunucu araması başarısız: {ex.Message}";
            }
            finally
            {
                CmbTeacherServers.IsEnabled = true;
            }
        }

        private void StartHeartbeat()
        {
            SendHeartbeatNow();

            _heartbeatTimer?.Stop();
            _heartbeatTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(15)
            };
            _heartbeatTimer.Tick += (s, e) => SendHeartbeatNow();
            _heartbeatTimer.Start();
        }

        private void StopHeartbeat()
        {
            if (_heartbeatTimer != null)
            {
                _heartbeatTimer.Stop();
                _heartbeatTimer = null;
            }
        }

        private void SendHeartbeatNow()
        {
            string serverIp = _serverIp;
            if (string.IsNullOrWhiteSpace(serverIp)) return;

            string studentName = _currentUser?.FullName ?? "Bilinmeyen Öğrenci";
            string payload = $"{studentName}|{_currentActivityStatus}";

            Task.Run(async () =>
            {
                await NetworkService.SendRequestAsync(serverIp, _selectedServerPort, "HEARTBEAT", payload);
            });
        }

        private async void LoadPublishedExams()
        {
            string serverIp = _serverIp;
            _networkExams = new List<Exam>();

            if (string.IsNullOrWhiteSpace(serverIp))
            {
                ActiveExamsListBox.ItemsSource = null;
                TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Orange;
                TxtStudentStatus.Text = "Sınavları görmek için önce öğretmen sunucusunu seçin.";
                return;
            }

            try
            {
                string jsonResponse = await NetworkService.SendRequestAsync(serverIp, _selectedServerPort, "GET_EXAMS");

                if (string.IsNullOrEmpty(jsonResponse))
                    throw new Exception("Sunucudan yanıt alınamadı.");

                var examsFromNetwork = System.Text.Json.JsonSerializer.Deserialize<List<Exam>>(jsonResponse);
                if (examsFromNetwork != null)
                {
                    _networkExams = examsFromNetwork.Where(e => e.Status == "Published").ToList();
                }

                // Sunucuya başarıyla bağlanıldığında anında sinyal gönder
                SendHeartbeatNow();
            }
            catch
            {
                // Sunucuya ulaşılamadı: hiçbir sınav gösterme (yerel DB'ye düşme yok)
                _networkExams = new List<Exam>();
                ActiveExamsListBox.ItemsSource = null;
                TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Red;
                TxtStudentStatus.Text = "Öğretmen sunucusuna bağlanılamadı. Sunucunun açık ve erişilebilir olduğunu kontrol edin.";
                return;
            }

            ActiveExamsListBox.ItemsSource = _networkExams;

            if (_networkExams.Count == 0)
            {
                TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Orange;
                TxtStudentStatus.Text = "Şu an aktif yayınlanmış bir sınav bulunmuyor.";
            }
            else
            {
                TxtStudentStatus.Text = string.Empty;
            }
        }

        private async void OnStartExamClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is int examId)
            {
                string serverIp = _serverIp;

                // Sunucu hâlâ erişilebilir mi ve sınav hâlâ yayında mı?
                List<Exam>? freshExams = null;
                try
                {
                    if (string.IsNullOrWhiteSpace(serverIp))
                        throw new Exception();

                    string check = await NetworkService.SendRequestAsync(serverIp, _selectedServerPort, "GET_EXAMS");
                    if (string.IsNullOrEmpty(check))
                        throw new Exception();

                    freshExams = System.Text.Json.JsonSerializer.Deserialize<List<Exam>>(check);
                    if (freshExams == null)
                        throw new Exception();
                }
                catch
                {
                    _networkExams = new List<Exam>();
                    ActiveExamsListBox.ItemsSource = null;
                    TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Red;
                    TxtStudentStatus.Text = "Eğitmen sunucusuna ulaşılamıyor. Sınava girilemez.";
                    return;
                }

                _networkExams = freshExams.Where(x => x.Status == "Published").ToList();
                _currentExam = _networkExams.FirstOrDefault(x => x.Id == examId);

                if (_currentExam == null)
                {
                    ActiveExamsListBox.ItemsSource = _networkExams;
                    TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Orange;
                    TxtStudentStatus.Text = "Bu sınav artık aktif değil.";
                    return;
                }

                // Soruları önce sunucudan iste
                _currentQuestions = new List<Question>();
                try
                {
                    string qJson = await NetworkService.SendRequestAsync(serverIp, _selectedServerPort, "GET_QUESTIONS", examId.ToString());
                    if (!string.IsNullOrEmpty(qJson))
                    {
                        var qFromNetwork = System.Text.Json.JsonSerializer.Deserialize<List<Question>>(qJson);
                        if (qFromNetwork != null)
                            _currentQuestions = qFromNetwork;
                    }
                }
                catch { }

                // Sorular yalnızca öğretmen sunucusundan alınır; öğrencinin yerel veritabanındaki
                // aynı numaralı sınav bambaşka bir sınav olabileceği için yedek olarak kullanılmaz.
                if (_currentQuestions.Count == 0)
                {
                    TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Red;
                    TxtStudentStatus.Text = "Bu sınava henüz soru eklenmemiş.";
                    return;
                }

                int durationMinutes = _currentExam.DurationMinutes;
                if (durationMinutes <= 0)
                {
                    TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Red;
                    TxtStudentStatus.Text = "Sınav süresi geçersiz. Öğretmenle iletişime geçin.";
                    return;
                }

                // Sınav girişini öğretmen bilgisayarındaki veritabanında tek seferlik ayır.
                // Sunucu "STARTED|kalanSaniye" döner; uygulaması kapanan öğrenci süresi bitmediyse kaldığı yerden devam eder.
                int remainingSeconds = durationMinutes * 60;
                try
                {
                    var startRequest = new ExamStartRequest
                    {
                        ExamId = examId,
                        StudentKey = _currentUser?.Username ?? _currentUser?.FullName ?? "Bilinmeyen Öğrenci",
                        StudentName = _currentUser?.FullName ?? "Bilinmeyen Öğrenci"
                    };
                    string startResponse = await NetworkService.SendRequestAsync(serverIp, _selectedServerPort, "START_EXAM", System.Text.Json.JsonSerializer.Serialize(startRequest));
                    string[] startParts = (startResponse ?? string.Empty).Split('|');
                    if (!string.Equals(startParts[0], "STARTED", StringComparison.OrdinalIgnoreCase))
                    {
                        TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Orange;
                        TxtStudentStatus.Text = startResponse switch
                        {
                            "ALREADY_ATTEMPTED" => "Bu sınava daha önce katıldın. Aynı sınava yalnızca bir kez girebilirsin.",
                            "NAME_CONFLICT" => "Bu ad-soyadla başka bir hesap bu sınava zaten girmiş. Öğretmeninle görüş.",
                            "EXAM_NOT_AVAILABLE" => "Bu sınav artık aktif değil.",
                            _ => "Sınav başlatılamadı. Öğretmen sunucusunu kontrol edip tekrar dene."
                        };
                        return;
                    }
                    if (startParts.Length > 1 && int.TryParse(startParts[1], out int serverRemaining))
                        remainingSeconds = serverRemaining;
                    if (remainingSeconds <= 0)
                    {
                        TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Orange;
                        TxtStudentStatus.Text = "Bu sınavdaki süren dolmuş.";
                        return;
                    }
                }
                catch
                {
                    TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Red;
                    TxtStudentStatus.Text = "Sınav giriş hakkı sunucuda doğrulanamadı. Bağlantını kontrol et.";
                    return;
                }

                TxtExamTitleHeader.Text = _currentExam.Title;
                ExamQuestionsTakeListBox.ItemsSource = _currentQuestions;
                StartLiveCompile(_currentQuestions);
                SetExamMode(true);

                ExamListPanel.IsVisible = false;
                TakeExamPanel.IsVisible = true;

                // Eğitmene sınava başladığını canlı bildir
                _currentActivityStatus = $"Sınavda: {_currentExam.Title}";
                SendHeartbeatNow();

                // Arayüz elemanları oluştuktan sonra soru türüne göre panelleri ayarla
                Dispatcher.UIThread.Post(AdjustQuestionControls, DispatcherPriority.Loaded);

                // Sınav süresi öğretmenin kaydettiği sınav kaydından alınır.
                _examStartedAt = DateTime.Now;
                _submissionInProgress = false;
                UpdateAnsweredCount();
                _currentActivityStatus = $"Sınavda: {_currentExam.Title}";
                SendHeartbeatNow();
                _autoSubmitRetries = 0;
                StartTimer(remainingSeconds);
            }
        }

        private void AdjustQuestionControls()
        {
            var borders = ExamQuestionsTakeListBox.GetVisualDescendants().OfType<Border>().ToList();

            foreach (var border in borders)
            {
                if (border.DataContext is Question q)
                {
                    var stackPanels = border.GetVisualDescendants().OfType<StackPanel>().ToList();
                    var mcPanel = stackPanels.FirstOrDefault(p => (p.Tag as string) == "MC_Panel");
                    var classicPanel = stackPanels.FirstOrDefault(p => (p.Tag as string) == "Classic_Panel");

                    if (q.QuestionType == "Classic")
                    {
                        if (mcPanel != null) mcPanel.IsVisible = false;
                        if (classicPanel != null) classicPanel.IsVisible = true;
                    }
                    else
                    {
                        if (mcPanel != null) mcPanel.IsVisible = true;
                        if (classicPanel != null) classicPanel.IsVisible = false;
                    }
                }
            }
        }

        private void StartTimer(int seconds)
        {
            _remainingTime = TimeSpan.FromSeconds(seconds);
            UpdateTimerText();

            _examTimer?.Stop();
            _examTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _examTimer.Tick += OnTimerTick;
            _examTimer.Start();
        }

        private void OnTimerTick(object? sender, EventArgs e)
        {
            if (_remainingTime.TotalSeconds > 0)
            {
                _remainingTime = _remainingTime.Subtract(TimeSpan.FromSeconds(1));
                UpdateTimerText();
                UpdateAnsweredCount();

                if (_remainingTime.TotalSeconds <= 60)
                {
                    var timerBox = this.FindControl<TextBlock>("TxtTimer");
                    if (timerBox != null)
                    {
                        timerBox.Foreground = Avalonia.Media.Brushes.Red;
                    }
                }
            }
            else
            {
                StopTimer();
                AutoSubmitOnTimeOut();
            }
        }

        private void UpdateTimerText()
        {
            var timerBox = this.FindControl<TextBlock>("TxtTimer");
            if (timerBox != null)
            {
                int totalMinutes = (int)Math.Floor(_remainingTime.TotalMinutes);
                timerBox.Text = $"{totalMinutes:00}:{_remainingTime.Seconds:00}";
            }
        }

        private void StopTimer()
        {
            if (_examTimer != null)
            {
                _examTimer.Stop();
                _examTimer.Tick -= OnTimerTick;
                _examTimer = null;
            }
        }

        private async void AutoSubmitOnTimeOut()
        {
            Console.WriteLine(">>> SÜRE DOLDU! OTOMATİK TESLİM EDİLİYOR... <<<");
            await SubmitExamAsync(isAutoSubmit: true);
        }

        private void OnOptionChecked(object? sender, RoutedEventArgs e)
        {
            if (sender is RadioButton rb && rb.IsChecked == true && rb.DataContext is Question question)
            {
                question.StudentAnswer = rb.Tag?.ToString() ?? "";
            }
        }

        private async void OnSubmitExamClick(object? sender, RoutedEventArgs e)
        {
            // Sayaç teslim başarılı olunca durur; ağ hatasında sayaç ve otomatik teslim çalışmaya devam eder.
            await SubmitExamAsync(isAutoSubmit: false);
        }

        /// <summary>Sınav sırasında sekmeler ve sunucu ayarları kilitlenir; öğrenci sınav ekranından yanlışlıkla çıkamaz.</summary>
        private void SetExamMode(bool inExam)
        {
            if (!inExam) StopLiveCompile();
            BtnTabActiveExams.IsEnabled = !inExam;
            BtnTabMyExams.IsEnabled = !inExam;
            BtnTabPastExams.IsEnabled = !inExam;
            BtnTabAccount.IsEnabled = !inExam;
            CmbTeacherServers.IsEnabled = !inExam;
            BtnDiscoverServers.IsEnabled = !inExam;
            TxtServerIpInput.IsEnabled = !inExam;
            BtnConnectManual.IsEnabled = !inExam;
            BtnLogout.Content = inExam ? "Teslim Et ve Çık" : "Çıkış Yap";
        }

        private bool IsInExam => TakeExamPanel.IsVisible && _currentExam != null;

        /// <summary>Süre dolduktan sonra teslim ağ hatası yüzünden başarısız olursa birkaç kez yeniden dener.</summary>
        private void ScheduleAutoSubmitRetry()
        {
            if (_autoSubmitRetries >= 10) return;
            _autoSubmitRetries++;
            DispatcherTimer.RunOnce(() => { if (IsInExam) AutoSubmitOnTimeOut(); }, TimeSpan.FromSeconds(10));
        }

        // --- CANLI DERLEME ---
        // Öğrenci yazmayı 2 saniye bırakınca kod öğretmen bilgisayarında yalnızca derlenir
        // (test çalışmaz, puan değişmez) ve derleyici hataları editörün altında gösterilir.
        private readonly Dictionary<int, DispatcherTimer> _compileTimers = new();
        private readonly HashSet<Question> _liveCompileQuestions = new();

        private void StartLiveCompile(IEnumerable<Question> questions)
        {
            StopLiveCompile();
            foreach (var q in questions.Where(q => q.IsCoding))
            {
                _liveCompileQuestions.Add(q);
                q.PropertyChanged += OnCodingQuestionPropertyChanged;
            }
        }

        private void StopLiveCompile()
        {
            foreach (var q in _liveCompileQuestions) q.PropertyChanged -= OnCodingQuestionPropertyChanged;
            _liveCompileQuestions.Clear();
            foreach (var t in _compileTimers.Values) t.Stop();
            _compileTimers.Clear();
        }

        private void OnCodingQuestionPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(Question.StudentCode) || sender is not Question q) return;
            if (!_compileTimers.TryGetValue(q.Id, out var timer))
            {
                timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                timer.Tick += async (_, _) => { timer.Stop(); await CompileQuestionAsync(q, force: false); };
                _compileTimers[q.Id] = timer;
            }
            timer.Stop();
            if (string.IsNullOrWhiteSpace(q.StudentCode))
            {
                q.CompileStatus = string.Empty;
                q.CompileOutput = string.Empty;
                q.CompileHasErrors = false;
                q.LastCompiledSourceCode = string.Empty;
                return;
            }
            timer.Start();
        }

        private async void OnCompileCodeClick(object? sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.DataContext is not Question question) return;
            if (_compileTimers.TryGetValue(question.Id, out var t)) t.Stop();
            button.IsEnabled = false;
            try { await CompileQuestionAsync(question, force: true); }
            finally { button.IsEnabled = true; }
        }

        private async Task CompileQuestionAsync(Question question, bool force)
        {
            string code = question.StudentCode;
            if (string.IsNullOrWhiteSpace(code))
            {
                if (force) { question.CompileStatus = "Önce C kodunuzu yazın."; question.CompileHasErrors = true; }
                return;
            }
            // Kod değişmediyse yeniden derlenmez (öğretmen bilgisayarı gereksiz yere yorulmasın).
            if (!force && code == question.LastCompiledSourceCode) return;
            string serverIp = _serverIp;
            if (string.IsNullOrWhiteSpace(serverIp) || _currentExam == null) return;

            question.CompileStatus = "Derleniyor...";
            question.CompileHasErrors = false;
            try
            {
                string json = System.Text.Json.JsonSerializer.Serialize(new CodeExecutionRequest
                {
                    ExamId = _currentExam.Id,
                    QuestionId = question.Id,
                    StudentName = _currentUser?.FullName ?? "Bilinmeyen Öğrenci",
                    SourceCode = code
                });
                string raw = await NetworkService.SendRequestAsync(serverIp, _selectedServerPort, "COMPILE_CODE", json);
                // Derleme sürerken öğrenci yazmaya devam ettiyse eski sonuç gösterilmez.
                if (question.StudentCode != code) return;
                var result = string.IsNullOrWhiteSpace(raw) || !raw.TrimStart().StartsWith("{")
                    ? null : System.Text.Json.JsonSerializer.Deserialize<CompileCheckResponse>(raw);
                if (result == null)
                {
                    question.CompileStatus = "Derleme kontrolü yapılamadı: öğretmen sunucusundan yanıt alınamadı.";
                    question.CompileHasErrors = true;
                    return;
                }
                question.LastCompiledSourceCode = code;
                question.CompileHasErrors = !result.Success;
                question.CompileStatus = (result.Success ? "✓ " : "✗ ") + result.Message;
                question.CompileOutput = result.Output;
            }
            catch (Exception ex)
            {
                question.CompileStatus = "Derleme kontrolü yapılamadı: " + ex.Message;
                question.CompileHasErrors = true;
            }
        }

        private async void OnRunCodeClick(object? sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.DataContext is not Question question)
                return;
            await RunCodeForQuestionAsync(question, button, showStatus: true);
        }

        private async Task RunCodeForQuestionAsync(Question question, Button? button = null, bool showStatus = true)
        {
            if (string.IsNullOrWhiteSpace(question.StudentCode))
            {
                question.CodeStatus = "Önce C kodunuzu yazın.";
                return;
            }
            string serverIp = _serverIp;
            if (string.IsNullOrWhiteSpace(serverIp) || _currentExam == null)
            {
                question.CodeStatus = "Öğretmen sunucusuna bağlantı kurulamadı.";
                return;
            }

            if (button != null) button.IsEnabled = false;
            question.CodeStatus = "Kod öğretmen bilgisayarında güvenli Docker ortamında derleniyor ve test ediliyor...";
            try
            {
                var request = new CodeExecutionRequest
                {
                    ExamId = _currentExam.Id,
                    QuestionId = question.Id,
                    StudentName = _currentUser?.FullName ?? "Bilinmeyen Öğrenci",
                    SourceCode = question.StudentCode
                };
                string json = System.Text.Json.JsonSerializer.Serialize(request);
                string raw = await NetworkService.SendRequestAsync(serverIp, _selectedServerPort, "RUN_CODE", json);
                if (string.IsNullOrWhiteSpace(raw))
                    throw new Exception("Öğretmen sunucusundan yanıt alınamadı.");
                var result = System.Text.Json.JsonSerializer.Deserialize<CodeExecutionResponse>(raw);
                if (result == null) throw new Exception("Sunucu yanıtı okunamadı.");

                question.CodeWasRun = result.Compiled;
                question.LastRunSourceCode = question.StudentCode;
                question.CodePointsEarned = result.PointsAwarded;
                question.CodePassedCount = result.TestsPassed;
                question.CodeTotalCount = result.TotalTests;
                if (!result.Compiled)
                {
                    question.CodePointsEarned = 0;
                    question.CodeStatus = "Derleme başarısız: " + result.ErrorMessage +
                        (string.IsNullOrWhiteSpace(result.CompileOutput) ? "" : Environment.NewLine + result.CompileOutput);
                }
                else
                {
                    string tests = string.Join(" | ", result.TestResults.Select(t =>
                        $"Test {t.TestNumber}: {(t.Passed ? "GEÇTİ" : "KALDI")}" +
                        (string.IsNullOrWhiteSpace(t.ErrorMessage) ? "" : $" ({t.ErrorMessage})")));
                    // Puan ve karmaşıklık teslimden önce gösterilmez; yalnızca derleme ve test sonuçları.
                    question.CodeStatus = $"Derleme başarılı. Geçen test: {result.TestsPassed}/{result.TotalTests}" +
                        Environment.NewLine + tests;
                }
                UpdateAnsweredCount();
            }
            catch (Exception ex)
            {
                question.CodeWasRun = false;
                question.CodePointsEarned = 0;
                question.CodeStatus = "Kod değerlendirme yapılamadı: " + ex.Message;
            }
            finally
            {
                if (button != null) button.IsEnabled = true;
            }
        }

        private async Task SubmitExamAsync(bool isAutoSubmit)
        {
            if (_currentQuestions.Count == 0 || _currentExam == null)
            {
                return;
            }

            if (_submissionInProgress) return;
            _submissionInProgress = true;
            foreach (var codingQuestion in _currentQuestions.Where(q => q.IsCoding && !string.IsNullOrWhiteSpace(q.StudentCode)))
            {
                if (!codingQuestion.CodeWasRun || codingQuestion.LastRunSourceCode != codingQuestion.StudentCode)
                    await RunCodeForQuestionAsync(codingQuestion, showStatus: false);
            }
            // Öğrenci bilgisayarında doğru cevap yoktur; yalnızca cevaplar gönderilir.
            // Puan, doğru sayısı ve süre öğretmen bilgisayarında (sunucuda) hesaplanır.
            var answerRecords = new List<StudentAnswerRecord>();
            for (int i = 0; i < _currentQuestions.Count; i++)
            {
                var question = _currentQuestions[i];
                answerRecords.Add(new StudentAnswerRecord
                {
                    QuestionId = question.Id,
                    QuestionNumber = i + 1,
                    // Kodlama sorusunda kodun kendisi gönderilir; sunucu bu kodun çalıştırma sonucunu bulup puanlar.
                    AnswerText = question.IsCoding ? (question.StudentCode ?? string.Empty) : (question.StudentAnswer?.Trim() ?? string.Empty),
                    QuestionType = question.QuestionType
                });
            }

            string studentName = _currentUser?.FullName ?? "Bilinmeyen Öğrenci";
            var submission = new ExamResult
            {
                ExamId = _currentExam.Id,
                ExamTitle = _currentExam.Title,
                StudentName = studentName,
                TotalQuestions = _currentQuestions.Count,
                SubmittedAt = DateTime.Now,
                Answers = answerRecords
            };

            // 1. Önce Ağ Üzerinden Eğitmen Bilgisayarına Gönder
            string serverIp = _serverIp;
            string resultJson = System.Text.Json.JsonSerializer.Serialize(submission);

            string submitResponse = await NetworkService.SendRequestAsync(serverIp, _selectedServerPort, "SUBMIT_RESULT", resultJson);
            SubmitResultResponse? response = null;
            try
            {
                response = System.Text.Json.JsonSerializer.Deserialize<SubmitResultResponse>(submitResponse);
            }
            catch (System.Text.Json.JsonException) { }

            if (response?.Status == "TIME_EXPIRED")
            {
                StopTimer();
                SetExamMode(false);
                TakeExamPanel.IsVisible = false;
                ExamListPanel.IsVisible = true;
                _submissionInProgress = false;
                _currentActivityStatus = $"Süre doldu, teslim reddedildi: {_currentExam.Title}";
                SendHeartbeatNow();
                TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Red;
                TxtStudentStatus.Text = string.IsNullOrWhiteSpace(response.Message)
                    ? "Sınav süreniz dolduğu için teslim kabul edilmedi."
                    : response.Message;
                LoadPublishedExams();
                return;
            }

            if (response?.Status != "SUCCESS" || response.Result == null)
            {
                _submissionInProgress = false;
                TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Red;
                TxtStudentStatus.Text = string.IsNullOrWhiteSpace(response?.Message)
                    ? "Teslim sunucuya iletilemedi. Bağlantıyı kontrol edip yeniden deneyin."
                    : "Teslim kabul edilmedi: " + response!.Message;
                // Sınav ekranında da görünsün (durum metni sınav ekranı açıkken gizli olan listede).
                TxtExamTitleHeader.Text = $"{_currentExam.Title} • Teslim gönderilemedi, tekrar deneniyor/deneyin";
                if (_remainingTime <= TimeSpan.Zero)
                    ScheduleAutoSubmitRetry();
                return;
            }

            StopTimer();
            SetExamMode(false);

            var result = response.Result;
            int correctCount = result.CorrectCount;
            int totalQuestions = result.TotalQuestions;
            double score = result.Score;

            // 2. Sunucunun hesapladığı sonucu yerel veritabanı ve log dosyasına kaydet
            _examService.SaveExamResult(result);
            _logService.SinavGonderimKaydet(studentName, $"{_currentExam.Title} -> {result.Details}", (int)score);
            UpdateStudentDashboardStats();
            // Eğitmene sınavı teslim ettiğini canlı bildir
            _currentActivityStatus = $"Teslim Etti: {_currentExam.Title} (Puan: {score:F0})";
            SendHeartbeatNow();

            TakeExamPanel.IsVisible = false;
            ExamListPanel.IsVisible = true;
            _submissionInProgress = false;

            if (isAutoSubmit)
            {
                TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Red;
                TxtStudentStatus.Text = $"Süreniz doldu! Sınavınız otomatik olarak teslim edildi. Doğru: {correctCount}/{totalQuestions} | Puanınız: {score:F0}";
            }
            else
            {
                TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Green;
                TxtStudentStatus.Text = $"Sınav başarıyla tamamlandı! Doğru: {correctCount}/{totalQuestions} | Puanınız: {score:F0}";
            }

            LoadPublishedExams();
        }

        private void SetStudentTab(string activeTab)
        {
            BtnTabActiveExams.Background = Avalonia.Media.Brush.Parse(activeTab == "active" ? "#6366F1" : "#14FFFFFF");
            BtnTabMyExams.Background = Avalonia.Media.Brush.Parse(activeTab == "mine" ? "#6366F1" : "#14FFFFFF");
            BtnTabPastExams.Background = Avalonia.Media.Brush.Parse(activeTab == "results" ? "#6366F1" : "#14FFFFFF");
            BtnTabAccount.Background = Avalonia.Media.Brush.Parse(activeTab == "account" ? "#6366F1" : "#14FFFFFF");
            AccountPanel.IsVisible = activeTab == "account";
            ExamListPanel.IsVisible = activeTab == "active";
            MyExamsPanel.IsVisible = activeTab == "mine";
            PastExamsPanel.IsVisible = activeTab == "results";
            TakeExamPanel.IsVisible = false;
        }

        private void OnAccountTabClick(object? sender, RoutedEventArgs e)
        {
            SetStudentTab("account");
            TxtPasswordStatus.Foreground = Avalonia.Media.Brush.Parse("#94A3B8");
            TxtPasswordStatus.Text = _currentUser == null ? string.Empty : $"Giriş yapan: {_currentUser.FullName} ({_currentUser.Username})";
        }

        private void OnChangePasswordClicked(object? sender, RoutedEventArgs e)
        {
            var errorBrush = Avalonia.Media.Brush.Parse("#FB7185");
            if (_currentUser == null)
            {
                TxtPasswordStatus.Foreground = errorBrush;
                TxtPasswordStatus.Text = "Oturum bilgisi bulunamadı; çıkış yapıp tekrar giriş yapın.";
                return;
            }
            string newPassword = TxtNewPassword.Text ?? string.Empty;
            if (newPassword != (TxtNewPasswordRepeat.Text ?? string.Empty))
            {
                TxtPasswordStatus.Foreground = errorBrush;
                TxtPasswordStatus.Text = "Yeni parolalar birbiriyle aynı değil.";
                return;
            }
            try
            {
                string? error = new AuthService().ChangePassword(_currentUser.Username, TxtCurrentPassword.Text ?? string.Empty, newPassword);
                TxtPasswordStatus.Foreground = error == null ? Avalonia.Media.Brush.Parse("#5EEAD4") : errorBrush;
                TxtPasswordStatus.Text = error ?? "Parolan değiştirildi. Bir sonraki girişte yeni parolayı kullan.";
                if (error == null)
                {
                    TxtCurrentPassword.Text = string.Empty;
                    TxtNewPassword.Text = string.Empty;
                    TxtNewPasswordRepeat.Text = string.Empty;
                }
            }
            catch (Exception ex)
            {
                TxtPasswordStatus.Foreground = errorBrush;
                TxtPasswordStatus.Text = "Parola değiştirilemedi: " + ex.Message;
            }
        }

        private void OnActiveExamsTabClick(object? sender, RoutedEventArgs e)
        {
            SetStudentTab("active");
            LoadPublishedExams();
        }

        private async void OnMyExamsTabClick(object? sender, RoutedEventArgs e)
        {
            SetStudentTab("mine");
            string studentName = _currentUser?.FullName ?? string.Empty;
            var myExams = _examService.GetResultsByStudent(studentName);
            try
            {
                string serverIp = _serverIp;
                if (!string.IsNullOrWhiteSpace(serverIp))
                {
                    string json = await NetworkService.SendRequestAsync(serverIp, _selectedServerPort, "GET_MY_EXAMS", studentName);
                    var remote = System.Text.Json.JsonSerializer.Deserialize<List<ExamResult>>(json);
                    if (remote != null) myExams = remote;
                }
            }
            catch { /* Yerel geçmiş sunucuya erişilemediğinde yedek olarak gösterilir. */ }

            MyExamsListBox.ItemsSource = myExams;
            TxtMyExamsStatus.Text = myExams.Count == 0
                ? "Henüz katıldığın bir sınav bulunmuyor."
                : $"Toplam {myExams.Count} sınava katıldın. Tekrar giriş yapılamayan sınavlar da burada görünür.";
        }

        private async void OnPastExamsTabClick(object? sender, RoutedEventArgs e)
        {
            SetStudentTab("results");
            string studentName = _currentUser?.FullName ?? string.Empty;
            // Katıldığı tüm sınavlar listelenir; yayınlanmamış olanlar puansız "Değerlendiriliyor" olarak görünür.
            var pastResults = _examService.GetResultsByStudent(studentName);
            try
            {
                string serverIp = _serverIp;
                if (!string.IsNullOrWhiteSpace(serverIp))
                {
                    string json = await NetworkService.SendRequestAsync(serverIp, _selectedServerPort, "GET_MY_EXAMS", studentName);
                    var remote = System.Text.Json.JsonSerializer.Deserialize<List<ExamResult>>(json);
                    if (remote != null) pastResults = remote;
                }
            }
            catch { /* Sunucuya erişilemiyorsa yerel yayınlanmış sonuçlar gösterilir. */ }

            PastExamsListBox.ItemsSource = pastResults;
            int publishedCount = pastResults.Count(r => r.IsPublished);
            TxtPastExamsStatus.Text = pastResults.Count == 0
                ? (string.IsNullOrWhiteSpace(_serverIp) ? "Sonuçlarını görmek için önce öğretmen sunucusuna bağlan." : "Henüz katıldığın bir sınav bulunmuyor.")
                : $"{pastResults.Count} sınavdan {publishedCount} tanesinin sonucu yayınlandı. Diğerleri öğretmen yayınlayınca görünecek.";
            UpdateStudentDashboardStats();
        }

        private async void OnPastExamSelected(object? sender, SelectionChangedEventArgs e)
        {
            MyAnswerDetailsList.ItemsSource = null;
            if (PastExamsListBox.SelectedItem is not ExamResult result)
            {
                TxtMyAnswerDetailsTitle.Text = "Cevaplarını görmek için yukarıdan sonucu yayınlanmış bir sınav seç.";
                return;
            }
            if (!result.IsPublished)
            {
                TxtMyAnswerDetailsTitle.Text = $"{result.ExamTitle}: sonuç henüz yayınlanmadı. Öğretmen yayınlayınca doğru ve yanlışlarını burada görebileceksin.";
                return;
            }

            string studentName = _currentUser?.FullName ?? string.Empty;
            TxtMyAnswerDetailsTitle.Text = $"{result.ExamTitle}: cevapların yükleniyor...";
            List<AnswerDetail>? details = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(_serverIp))
                {
                    string payload = System.Text.Json.JsonSerializer.Serialize(new AnswerDetailsRequest { ExamId = result.ExamId, StudentName = studentName });
                    string json = await NetworkService.SendRequestAsync(_serverIp, _selectedServerPort, "GET_MY_ANSWER_DETAILS", payload);
                    if (json.TrimStart().StartsWith("["))
                        details = System.Text.Json.JsonSerializer.Deserialize<List<AnswerDetail>>(json);
                }
                else if (_examService.GetPublishedResultsByStudent(studentName).Any(r => r.ExamId == result.ExamId))
                {
                    // Sunucuya bağlı değilken sonuç bu bilgisayarın veritabanındaysa (tek bilgisayarda deneme) oradan okunur.
                    details = new ReportingService().GetAnswerDetails(result.ExamId, studentName, forStudent: true);
                }
            }
            catch { details = null; }

            if (PastExamsListBox.SelectedItem != result) return;
            if (details == null || details.Count == 0)
            {
                TxtMyAnswerDetailsTitle.Text = string.IsNullOrWhiteSpace(_serverIp)
                    ? "Cevaplarını görmek için önce öğretmen sunucusuna bağlan."
                    : $"{result.ExamTitle}: cevap ayrıntıları alınamadı.";
                return;
            }
            int wrong = details.Count(d => !d.IsCorrect);
            TxtMyAnswerDetailsTitle.Text = $"{result.ExamTitle} • {details.Count} sorudan {details.Count - wrong} doğru, {wrong} yanlış/eksik";
            MyAnswerDetailsList.ItemsSource = details;
        }

        private void UpdateStudentDashboardStats()
        {
            if (TxtStudentQuickStats == null) return;
            string studentName = _currentUser?.FullName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(studentName)) return;
            var results = _examService.GetPublishedResultsByStudent(studentName);
            double average = results.Count == 0 ? 0 : results.Average(x => x.Score);
            TxtStudentQuickStats.Text = $"Tamamlanan sınav: {results.Count}   •   Ortalama puan: {average:F1}   •   Toplam sınav süresi: {TimeSpan.FromSeconds(results.Sum(x => x.DurationSpentSeconds)):g}";
        }

        private void UpdateAnsweredCount()
        {
            if (TxtAnsweredCount == null || _currentQuestions.Count == 0) return;
            int answered = _currentQuestions.Count(q => q.IsCoding
                ? !string.IsNullOrWhiteSpace(q.StudentCode)
                : !string.IsNullOrWhiteSpace(q.StudentAnswer));
            TxtAnsweredCount.Text = $"Cevaplanan: {answered}/{_currentQuestions.Count}";
        }

        private async void OnLogoutClick(object? sender, RoutedEventArgs e)
        {
            // Sınav sırasında çıkış, sınavı teslim etmeden yapılamaz; aksi halde giriş hakkı boşa giderdi.
            if (IsInExam)
            {
                await SubmitExamAsync(isAutoSubmit: false);
                if (IsInExam) return; // Teslim başarısız oldu; öğrenci sınav ekranında kalır.
            }
            StopTimer();
            StopHeartbeat();
            if (TopLevel.GetTopLevel(this) is MainWindow mainWindow)
            {
                mainWindow.ShowLogin();
            }
        }
        private void SendHeartbeat(string status)
        {
            string serverIp = _serverIp;
            if (string.IsNullOrWhiteSpace(serverIp)) return;

            string studentName = _currentUser?.FullName ?? "Bilinmeyen Öğrenci";
            Task.Run(() => NetworkService.SendRequestAsync(serverIp, _selectedServerPort, "HEARTBEAT", $"{studentName}|{status}"));
        }
    }
}