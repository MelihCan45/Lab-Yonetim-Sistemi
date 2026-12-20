using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using App.Models;
using App.Services;
using System;
using System.Linq;
using System.Collections.Generic;

namespace App.Views
{
    public partial class TeacherView : UserControl
    {
        private enum Screen
        {
            Welcome,
            List,
            Add,
            Exam,
            Exams,
            Results,
            Reports,
            Logs,
            ActiveStudents,
            Teachers
        }

        private readonly QuestionService _questionService;
        private readonly ExamService _examService;
        private readonly LogService _logService;
        private readonly ReportingService _reportingService;

        // "Aktif Oturumlar" ekranı açıkken listeyi kendiliğinden yenileyen zamanlayıcı
        private readonly DispatcherTimer _activeStudentsTimer = new() { Interval = TimeSpan.FromSeconds(5) };

        private Screen _current = Screen.Welcome;
        private int? _pendingDeleteId = null;
        // Düzenlenen sorunun Id'si; null ise form yeni soru ekler.
        private int? _editingQuestionId = null;
        private int? _pendingDeleteExamId = null;
        private int? _editingExamId = null;

        private static readonly IBrush ActiveBrush = Brush.Parse("#6366F1");
        private static readonly IBrush PassiveBrush = Brush.Parse("#14FFFFFF");

        // Giriş yapan öğretmen (şifre değiştirme için). Tasarım önizlemesinde null olabilir.
        private readonly User? _currentUser;

        public TeacherView(User? currentUser) : this()
        {
            _currentUser = currentUser;
        }

        public TeacherView()
        {
            InitializeComponent();
            this.Loaded += (s, e) =>
            {
                var cmbType = this.FindControl<ComboBox>("CmbQuestionType");
                if (cmbType != null)
                {
                    cmbType.SelectionChanged += OnQuestionTypeChanged;
                }
            };

            _questionService = new QuestionService();
            _examService = new ExamService();
            _logService = new LogService();
            _reportingService = new ReportingService();
            _reportingService.EnsureAnalysisTables();

            // Öğretmen girişinde sunucu başlar, çıkışta (OnLogoutClick) durdurulur.
            if (NetworkService.StartServer())
            {
                string localIp = NetworkService.GetLocalIPAddress();
                int port = NetworkService.ServerPort;
                TxtServerIp.Text = port == 5000
                    ? $"Sunucu Aktif (LAN IP: {localIp}:5000)"
                    : $"Sunucu Aktif (LAN IP: {localIp}:{port}) • 5000 dolu olduğu için {port} kullanılıyor; elle bağlanırken {localIp}:{port} yazın.";
            }
            else
            {
                TxtServerIp.Foreground = Brush.Parse("#FB7185");
                TxtServerIp.Text = "Sunucu BAŞLATILAMADI: " + NetworkService.LastStartError +
                    ". macOS'ta Sistem Ayarları > Genel > AirDrop ve Handoff > AirPlay Alıcısı'nı kapatıp yeniden giriş yapın.";
            }

            _activeStudentsTimer.Tick += (s, e) => LoadActiveStudents();
            this.DetachedFromVisualTree += (s, e) => _activeStudentsTimer.Stop();

            ShowScreen(Screen.Welcome);
        }
        private void ShowScreen(Screen screen)
        {
            _current = screen;

            ResultsPanel.IsVisible = screen == Screen.Results;
            ReportsPanel.IsVisible = screen == Screen.Reports;
            LogsPanel.IsVisible = screen == Screen.Logs;
            WelcomePanel.IsVisible = screen == Screen.Welcome;
            DashboardPanel.IsVisible = screen == Screen.List;
            AddQuestionPanel.IsVisible = screen == Screen.Add;
            CreateExamPanel.IsVisible = screen == Screen.Exam;
            ExamsPanel.IsVisible = screen == Screen.Exams;
            ActiveStudentsPanel.IsVisible = screen == Screen.ActiveStudents;
            TeachersPanel.IsVisible = screen == Screen.Teachers;
            MenuTeachersButton.Background = screen == Screen.Teachers ? ActiveBrush : PassiveBrush;
            MenuActiveStudentsButton.Background = screen == Screen.ActiveStudents ? ActiveBrush : Brush.Parse("#134E4A");
            
            MenuResultsButton.Background =
                screen == Screen.Results ? ActiveBrush : PassiveBrush;
            MenuReportsButton.Background =
                screen == Screen.Reports ? ActiveBrush : PassiveBrush;

            MenuLogsButton.Background =
                screen == Screen.Logs ? ActiveBrush : PassiveBrush;

            MenuListButton.Background =
                screen == Screen.List ? ActiveBrush : PassiveBrush;

            MenuAddButton.Background =
                screen == Screen.Add ? ActiveBrush : PassiveBrush;

            MenuExamButton.Background =
                screen == Screen.Exam ? ActiveBrush : PassiveBrush;

            MenuExamsButton.Background =
                screen == Screen.Exams ? ActiveBrush : PassiveBrush;

            if (screen == Screen.Teachers)
            {
                TxtTeacherStatus.Text = string.Empty;
                TxtPasswordStatus.Text = _currentUser == null ? string.Empty : $"Giriş yapan: {_currentUser.FullName} ({_currentUser.Username})";
                TxtPasswordStatus.Foreground = Brush.Parse("#94A3B8");
                LoadTeachers();
            }
            else if (screen == Screen.Results)
            {
                LoadExamResults();
            }
            else if (screen == Screen.Reports)
            {
                LoadReports();
            }
            else if (screen == Screen.Logs)
            {
                LoadLogs();
            }
            else if (screen == Screen.List)
            {
                TxtListStatus.Text = string.Empty;
                LoadQuestions();
            }
            else if (screen == Screen.Add)
            {
                TxtStatus.Text = string.Empty;
            }
            else if (screen == Screen.Exam)
            {
                TxtExamStatus.Text = string.Empty;
                LoadExamQuestions();
            }
            else if (screen == Screen.Exams)
            {
                TxtExamsStatus.Text = string.Empty;
                LoadExams();
            }

            if (screen == Screen.ActiveStudents)
            {
                LoadActiveStudents();
                _activeStudentsTimer.Start();
            }
            else
            {
                _activeStudentsTimer.Stop();
            }
        }

        private void OnMenuResultsClicked(object? sender, RoutedEventArgs e)
        {
            ShowScreen(_current == Screen.Results ? Screen.Welcome : Screen.Results);
        }

        private void OnMenuReportsClicked(object? sender, RoutedEventArgs e)
        {
            ShowScreen(_current == Screen.Reports ? Screen.Welcome : Screen.Reports);
        }

        private int? _selectedReportExamId;

        private void OnRefreshReportsClicked(object? sender, RoutedEventArgs e) => LoadReports();

        private void LoadReports()
        {
            try
            {
                var summary = _reportingService.GetOverallSummary();
                TxtReportSummary.Text = $"{summary.StudentCount} farklı öğrenci  •  {summary.SubmissionCount} sınav teslimi  •  Genel ortalama: {summary.AverageScore:F1}  •  Başarı oranı: %{summary.PassRate:F0}";
                ExamReportsListBox.ItemsSource = _reportingService.GetExamSummaries();
                ExamReportsListBox.SelectedItem = null;
                ReportExamDetailsPanel.IsVisible = false;
                TxtReportStatus.Text = summary.SubmissionCount == 0
                    ? "Henüz raporlanabilecek bir sınav teslimi bulunmuyor."
                    : "Raporlar kayıtlı sınav sonuçlarından güncellendi.";
            }
            catch (Exception ex)
            {
                TxtReportStatus.Text = "Rapor oluşturulamadı: " + ex.Message;
            }
        }

        private void OnExamReportSelected(object? sender, SelectionChangedEventArgs e)
        {
            if (ExamReportsListBox.SelectedItem is not ReportSummary selected) return;
            _selectedReportExamId = selected.ExamId;
            TxtSelectedExamTitle.Text = selected.ExamTitle;
            TxtSelectedExamSubtitle.Text = $"Teslim: {selected.SubmissionCount}  •  Katılımcı: {selected.StudentCount}  •  Başarı: %{selected.PassRate:F0}";
            TxtExamParticipantCount.Text = selected.StudentCount.ToString();
            TxtExamAverage.Text = selected.AverageScore.ToString("F1");
            TxtExamHighest.Text = selected.HighestScore.ToString("F1");
            TxtExamLowest.Text = selected.LowestScore.ToString("F1");
            ReportDistributionListBox.ItemsSource = _reportingService.GetScoreDistribution(selected.ExamId);
            ReportAnswerDetailsList.ItemsSource = null;
            TxtAnswerDetailsTitle.IsVisible = false;
            ReportStudentsListBox.ItemsSource = _reportingService.GetResultsForExam(selected.ExamId)
                .Select(x => $"{x.StudentName}  |  {x.Score:F1} puan  |  {x.CorrectCount}/{x.TotalQuestions} doğru  |  Süre: {x.DurationSpentText}  |  {x.SubmittedAt:dd.MM.yyyy HH:mm}").ToList();
            ReportQuestionListBox.ItemsSource = _reportingService.GetQuestionPerformance(selected.ExamId);
            ReportCodeListBox.ItemsSource = _reportingService.GetCodeAnalysisPerformance(selected.ExamId);
            TxtSelectedStudentDetails.Text = "Öğrenci listesinden bir kayıt seçerek ayrıntıları görüntüleyin.";
            ReportExamDetailsPanel.IsVisible = true;
            ShowReportTab("Overview");
        }

        private void OnReportStudentSelected(object? sender, SelectionChangedEventArgs e)
        {
            if (ReportStudentsListBox.SelectedIndex < 0 || !_selectedReportExamId.HasValue) return;
            var rows = _reportingService.GetResultsForExam(_selectedReportExamId.Value);
            int index = ReportStudentsListBox.SelectedIndex;
            if (index >= rows.Count) return;
            var student = rows[index];
            var history = _reportingService.GetStudentHistory(student.StudentName);
            var answerDetails = _reportingService.GetAnswerDetails(_selectedReportExamId.Value, student.StudentName);
            ReportAnswerDetailsList.ItemsSource = answerDetails;
            TxtAnswerDetailsTitle.IsVisible = true;
            TxtAnswerDetailsTitle.Text = answerDetails.Count == 0
                ? "Cevaplar ve Puanlama (bu teslim için kayıtlı cevap bulunamadı)"
                : $"Cevaplar ve Puanlama ({student.StudentName})";
            TxtSelectedStudentDetails.Text = $"{student.StudentName}\nBu sınav: {student.Score:F1} puan  •  Doğru: {student.CorrectCount}/{student.TotalQuestions}\nSınavda geçirdiği süre: {student.DurationSpentText}\nToplam sınav geçmişi: {history.Count} sınav  •  Geçmiş puan ortalaması: {(history.Count == 0 ? 0 : history.Average(x => x.Score)):F1}\nSon katılım: {student.SubmittedAt:dd.MM.yyyy HH:mm}";
        }

        private void OnReportOverviewTabClicked(object? sender, RoutedEventArgs e) => ShowReportTab("Overview");
        private void OnReportStudentsTabClicked(object? sender, RoutedEventArgs e) => ShowReportTab("Students");
        private void OnReportQuestionsTabClicked(object? sender, RoutedEventArgs e) => ShowReportTab("Questions");

        private void ShowReportTab(string tab)
        {
            ReportOverviewTab.IsVisible = tab == "Overview";
            ReportStudentsTab.IsVisible = tab == "Students";
            ReportQuestionsTab.IsVisible = tab == "Questions";
            BtnReportOverview.Background = Brush.Parse(tab == "Overview" ? "#6366F1" : "#263052");
            BtnReportStudents.Background = Brush.Parse(tab == "Students" ? "#6366F1" : "#263052");
            BtnReportQuestions.Background = Brush.Parse(tab == "Questions" ? "#6366F1" : "#263052");
        }

        private void OnPublishReportResultsClicked(object? sender, RoutedEventArgs e)
        {
            if (!_selectedReportExamId.HasValue) return;
            try
            {
                _examService.PublishExamResults(_selectedReportExamId.Value);
                TxtReportStatus.Text = "Seçili sınavın sonuçları yayınlandı. Öğrenciler geçmiş sınavlar sekmesini yenileyerek sonuçlarını görebilir.";
            }
            catch (Exception ex) { TxtReportStatus.Text = "Sonuçlar yayınlanamadı: " + ex.Message; }
        }

        private void OnBackToExamReportsClicked(object? sender, RoutedEventArgs e)
        {
            ReportExamDetailsPanel.IsVisible = false;
            ExamReportsListBox.SelectedItem = null;
            _selectedReportExamId = null;
        }

        private void OnExportExcelClicked(object? sender, RoutedEventArgs e)
        {
            if (!_selectedReportExamId.HasValue)
            {
                TxtReportStatus.Text = "Önce raporunu dışa aktarmak istediğin sınavı seç.";
                return;
            }
            try { var path = _reportingService.ExportResultsExcel(_selectedReportExamId.Value); TxtReportStatus.Text = "Seçili sınavın Excel raporu oluşturuldu: " + path; }
            catch (Exception ex) { TxtReportStatus.Text = "Excel dışa aktarma hatası: " + ex.Message; }
        }

        private void OnExportPdfClicked(object? sender, RoutedEventArgs e)
        {
            if (!_selectedReportExamId.HasValue)
            {
                TxtReportStatus.Text = "Önce raporunu dışa aktarmak istediğin sınavı seç.";
                return;
            }
            try { var path = _reportingService.ExportResultsPdf(_selectedReportExamId.Value); TxtReportStatus.Text = "Seçili sınavın PDF raporu oluşturuldu: " + path; }
            catch (Exception ex) { TxtReportStatus.Text = "PDF dışa aktarma hatası: " + ex.Message; }
        }

        private void OnExportReportsClicked(object? sender, RoutedEventArgs e)
        {
            try
            {
                string path = _reportingService.ExportResultsCsv();
                TxtReportStatus.Text = "Rapor Excel uyumlu CSV olarak kaydedildi: " + path;
            }
            catch (Exception ex)
            {
                TxtReportStatus.Text = "Dışa aktarma başarısız: " + ex.Message;
            }
        }

        private void OnMenuLogsClicked(object? sender, RoutedEventArgs e)
        {
            ShowScreen(_current == Screen.Logs ? Screen.Welcome : Screen.Logs);
        }

        private void OnRefreshLogsClicked(object? sender, RoutedEventArgs e)
        {
            LoadLogs();
        }

        private void LoadLogs()
        {
            var logs = _logService.FormatliLoglariGetir();
            logs.Reverse(); // En yeni loglar üstte görünsün
            LogsListBox.ItemsSource = logs;
        }

        private void OnMenuListClicked(object? sender, RoutedEventArgs e)
        {
            ShowScreen(_current == Screen.List
                ? Screen.Welcome
                : Screen.List);
        }

        private void OnMenuAddClicked(object? sender, RoutedEventArgs e)
        {
            // Menüden açılan form her zaman boş "yeni soru" formudur.
            if (_editingQuestionId != null)
                ClearForm();
            ShowScreen(_current == Screen.Add
                ? Screen.Welcome
                : Screen.Add);
        }

        private void OnMenuExamClicked(object? sender, RoutedEventArgs e)
        {
            ShowScreen(_current == Screen.Exam
                ? Screen.Welcome
                : Screen.Exam);
        }

        private void OnMenuExamsClicked(object? sender, RoutedEventArgs e)
        {
            ShowScreen(_current == Screen.Exams
                ? Screen.Welcome
                : Screen.Exams);
        }

        private void OnBackClicked(object? sender, RoutedEventArgs e)
        {
            _editingExamId = null;
            ClearExamQuestionSelections();

            ClearForm();
            TxtExamTitle.Text = string.Empty;
            TxtExamDescription.Text = string.Empty;
            TxtExamDuration.Text = "15";
            ShowScreen(Screen.Welcome);
        }

        private void LoadExamQuestions()
        {
            ExamQuestionListBox.ItemsSource = _questionService.GetAllQuestions();
            UpdateSelectedQuestionSummary();
        }

        private void OnExamQuestionSelectionChanged(object? sender, RoutedEventArgs e)
        {
            if (sender is CheckBox checkBox && checkBox.DataContext is Question question)
                question.IsSelected = checkBox.IsChecked == true;

            UpdateSelectedQuestionSummary();
        }

        private void UpdateSelectedQuestionSummary()
        {
            var questions = ExamQuestionListBox.Items?
                .OfType<Question>()
                .ToList() ?? new List<Question>();
            var selected = questions.Where(q => q.IsSelected).ToList();
            double total = selected.Sum(q => q.Points);

            TxtSelectedQuestionCount.Text = $"Seçilen soru: {selected.Count}";
            TxtSelectedPoints.Text = $"Toplam puan: {total:0.##} / 100";
            bool exceedsLimit = total > 100.000001;
            TxtSelectedPoints.Foreground = Brush.Parse(exceedsLimit ? "#FB7185" : "#5EEAD4");
            TxtPointsWarning.IsVisible = exceedsLimit;
        }

        private void ClearExamQuestionSelections()
        {
            foreach (var question in ExamQuestionListBox.Items?.OfType<Question>() ?? Enumerable.Empty<Question>())
                question.IsSelected = false;
            UpdateSelectedQuestionSummary();
        }

        private void LoadExamResults()
        {
            ResultsListBox.ItemsSource = _examService.GetAllExamResults();
        }

        private void LoadExams()
        {
            var exams = _examService.GetAllExams();

            foreach (var exam in exams)
            {
                exam.QuestionCount =
                    _examService.GetQuestionCount(exam.Id);
            }

            ExamsListBox.ItemsSource = exams;
        }

        private void OnQuestionTypeChanged(object? sender, SelectionChangedEventArgs e)
        {
            var optionsPanel = this.FindControl<StackPanel>("OptionsPanel");
            var codingPanel = this.FindControl<StackPanel>("CodingPanel");
            var lblCorrectAnswer = this.FindControl<TextBlock>("LblCorrectAnswer");
            var txtCorrectAnswer = this.FindControl<TextBox>("TxtCorrectAnswer");
            var cmbType = sender as ComboBox;
            if (optionsPanel == null || codingPanel == null || lblCorrectAnswer == null || txtCorrectAnswer == null || cmbType == null)
                return;

            bool isClassic = cmbType.SelectedIndex == 1;
            bool isCoding = cmbType.SelectedIndex == 2;
            optionsPanel.IsVisible = cmbType.SelectedIndex == 0;
            codingPanel.IsVisible = isCoding;
            lblCorrectAnswer.IsVisible = !isCoding;
            txtCorrectAnswer.IsVisible = !isCoding;

            if (isClassic)
                lblCorrectAnswer.Text = "Beklenen Doğru Cevap (Anahtar Kelime):";
            else
                lblCorrectAnswer.Text = "Doğru Cevap (A, B, C, D):";
        }

        private static string[] SplitTestCaseBlocks(string text)
        {
            return System.Text.RegularExpressions.Regex.Split(text.Trim(), @"\n\s*\n+")
                .Select(block => block.Trim())
                .Where(block => !string.IsNullOrWhiteSpace(block))
                .ToArray();
        }

        private void OnAddQuestionClicked(object? sender, RoutedEventArgs e)
        {
            var cmbType = this.FindControl<ComboBox>("CmbQuestionType");
            int selectedType = cmbType?.SelectedIndex ?? 0;
            string qType = selectedType == 1 ? "Classic" : selectedType == 2 ? "Coding" : "MultipleChoice";

            bool isEditing = _editingQuestionId != null;
            var newQuestion = new Question
            {
                Id = _editingQuestionId ?? 0,
                QuestionText = TxtQuestionText.Text?.Trim() ?? string.Empty,
                Category = TxtCategory.Text?.Trim() ?? string.Empty,
                QuestionType = qType,
                OptionA = qType == "MultipleChoice" ? (TxtOptA.Text ?? string.Empty) : string.Empty,
                OptionB = qType == "MultipleChoice" ? (TxtOptB.Text ?? string.Empty) : string.Empty,
                OptionC = qType == "MultipleChoice" ? (TxtOptC.Text ?? string.Empty) : string.Empty,
                OptionD = qType == "MultipleChoice" ? (TxtOptD.Text ?? string.Empty) : string.Empty,
                CorrectAnswer = qType == "Coding" ? string.Empty : (TxtCorrectAnswer.Text?.Trim() ?? string.Empty)
            };

            if (!double.TryParse(TxtQuestionPoints.Text?.Trim()?.Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double points) || points <= 0 || points > 100)
            { TxtStatus.Text = "Soru puanı 0'dan büyük ve en fazla 100 olmalıdır."; return; }
            newQuestion.Points = points;

            if (string.IsNullOrWhiteSpace(newQuestion.QuestionText))
            {
                TxtStatus.Text = "Soru metni boş olamaz.";
                return;
            }

            try
            {
                if (qType == "Coding")
                {
                    string rawInputs = (this.FindControl<TextBox>("TxtTestInputs")?.Text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
                    string rawOutputs = (this.FindControl<TextBox>("TxtExpectedOutputs")?.Text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim();

                    if (string.IsNullOrWhiteSpace(rawInputs))
                    {
                        TxtStatus.Text = "En az bir test girdisi tanımlamalısınız.";
                        return;
                    }

                    // Boş satırlarla ayrılan bloklar çok satırlı testleri destekler.
                    // Eski kullanımda her satır ayrı test girdisiyse geriye dönük uyumluluk korunur.
                    string[] inputs = SplitTestCaseBlocks(rawInputs);
                    string[] outputs = SplitTestCaseBlocks(rawOutputs);
                    if (!rawInputs.Contains("\n\n") && !rawOutputs.Contains("\n\n"))
                    {
                        string[] legacyInputs = rawInputs.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
                        string[] legacyOutputs = rawOutputs.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
                        if (legacyInputs.Length > 1 && legacyInputs.Length == legacyOutputs.Length)
                        {
                            inputs = legacyInputs;
                            outputs = legacyOutputs;
                        }
                    }

                    if (outputs.Length == 0 || outputs.Any(string.IsNullOrWhiteSpace))
                    {
                        TxtStatus.Text = "Her test girdisi için beklenen çıktı yazmalısınız. Birden fazla testi boş satırla ayırın.";
                        return;
                    }
                    if (inputs.Length != outputs.Length)
                    {
                        TxtStatus.Text = "Test girdi blokları ile beklenen çıktı bloklarının sayısı eşit olmalıdır. Her test birden fazla satır içerebilir; testleri boş satırla ayırın.";
                        return;
                    }

                    if (!int.TryParse(this.FindControl<TextBox>("TxtCodeTimeLimit")?.Text, out int timeLimit) || timeLimit < 1 || timeLimit > 60)
                    {
                        TxtStatus.Text = "Zaman sınırı 1-60 saniye arasında olmalıdır.";
                        return;
                    }
                    if (!int.TryParse(this.FindControl<TextBox>("TxtCodeMemoryLimit")?.Text, out int memoryLimit) || memoryLimit < 16 || memoryLimit > 1024)
                    {
                        TxtStatus.Text = "Bellek sınırı 16-1024 MB arasında olmalıdır.";
                        return;
                    }

                    if (!double.TryParse(this.FindControl<TextBox>("TxtCodeTestWeight")?.Text, out double testWeight) || testWeight < 0 || testWeight > 100 ||
                        !double.TryParse(this.FindControl<TextBox>("TxtCodeComplexityWeight")?.Text, out double complexityWeight) || complexityWeight < 0 || complexityWeight > 100 ||
                        Math.Abs(testWeight + complexityWeight - 100) > 0.001)
                    {
                        TxtStatus.Text = "Test ve karmaşıklık puan ağırlıkları 0-100 arasında olmalı ve toplamları 100 olmalıdır.";
                        return;
                    }

                    var timeCombo = this.FindControl<ComboBox>("CmbExpectedTime");
                    var spaceCombo = this.FindControl<ComboBox>("CmbExpectedSpace");
                    string expectedTime = (timeCombo?.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "O(n)";
                    string expectedSpace = (spaceCombo?.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "O(1)";

                    var settings = new CodingQuestionSettings
                    {
                        ExpectedTimeComplexity = expectedTime,
                        ExpectedSpaceComplexity = expectedSpace,
                        TimeLimitSeconds = timeLimit,
                        MemoryLimitMb = memoryLimit,
                        TestCaseWeight = testWeight,
                        ComplexityWeight = complexityWeight
                    };
                    var testCases = inputs.Select((input, index) => new CodingTestCase
                    {
                        Input = input,
                        ExpectedOutput = outputs[index],
                        IsHidden = true
                    }).ToList();

                    if (isEditing)
                    {
                        if (!_questionService.UpdateCodingQuestion(newQuestion, settings, testCases))
                        {
                            TxtStatus.Foreground = Brush.Parse("#FB7185");
                            TxtStatus.Text = "Soru bulunamadı; silinmiş olabilir.";
                            return;
                        }
                    }
                    else
                    {
                        int savedId = _questionService.AddCodingQuestion(newQuestion, settings, testCases);
                        TxtStatus.Foreground = Brush.Parse("#5EEAD4");
                        TxtStatus.Text = $"C programlama sorusu ve {testCases.Count} test senaryosu kaydedildi. (Soru No: {savedId})";
                    }
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(newQuestion.CorrectAnswer))
                    {
                        TxtStatus.Text = "Doğru cevap alanı boş olamaz.";
                        return;
                    }
                    if (qType == "MultipleChoice" &&
                        (string.IsNullOrWhiteSpace(newQuestion.OptionA) || string.IsNullOrWhiteSpace(newQuestion.OptionB) ||
                         string.IsNullOrWhiteSpace(newQuestion.OptionC) || string.IsNullOrWhiteSpace(newQuestion.OptionD)))
                    {
                        TxtStatus.Text = "Çoktan seçmeli sorular için tüm şıklar doldurulmalıdır.";
                        return;
                    }

                    if (isEditing)
                    {
                        if (!_questionService.UpdateQuestion(newQuestion))
                        {
                            TxtStatus.Foreground = Brush.Parse("#FB7185");
                            TxtStatus.Text = "Soru bulunamadı; silinmiş olabilir.";
                            return;
                        }
                    }
                    else
                    {
                        _questionService.AddQuestion(newQuestion);
                        TxtStatus.Foreground = Brush.Parse("#5EEAD4");
                        TxtStatus.Text = "Soru başarıyla kaydedildi.";
                    }
                }

                ClearForm();
                ShowScreen(Screen.List);
                TxtListStatus.Foreground = Brush.Parse("#5EEAD4");
                TxtListStatus.Text = isEditing
                    ? "Soru güncellendi."
                    : qType == "Coding"
                        ? "C programlama sorusu test senaryolarıyla birlikte kaydedildi."
                        : "Soru başarıyla kaydedildi.";
            }
            catch (Exception ex)
            {
                TxtStatus.Foreground = Brush.Parse("#FB7185");
                TxtStatus.Text = "Soru kaydedilemedi: " + ex.Message;
            }
        }

        // Listeden seçilen soruyu "Soru Ekle" formuna doldurur ve formu düzenleme moduna alır.
        private void OnEditQuestionClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: int id })
                return;

            var question = _questionService.GetQuestionById(id);
            if (question == null)
            {
                TxtListStatus.Foreground = Brush.Parse("#FB7185");
                TxtListStatus.Text = "Soru bulunamadı; liste yenilendi.";
                LoadQuestions();
                return;
            }

            ClearForm();
            _editingQuestionId = question.Id;

            var cmbType = this.FindControl<ComboBox>("CmbQuestionType");
            if (cmbType != null)
            {
                cmbType.SelectedIndex = question.QuestionType switch
                {
                    "Classic" => 1,
                    "Coding" => 2,
                    _ => 0
                };
                // Türü değiştirmek eski cevapları/test caseleri anlamsız bırakır; düzenlemede kilitli.
                cmbType.IsEnabled = false;
            }

            TxtQuestionText.Text = question.QuestionText;
            TxtQuestionPoints.Text = question.Points.ToString(System.Globalization.CultureInfo.InvariantCulture);
            TxtCategory.Text = question.Category;

            if (question.QuestionType == "Coding")
            {
                var settings = _questionService.GetCodingQuestionSettings(question.Id);
                if (settings != null)
                {
                    SelectComboItem(this.FindControl<ComboBox>("CmbExpectedTime"), settings.ExpectedTimeComplexity);
                    SelectComboItem(this.FindControl<ComboBox>("CmbExpectedSpace"), settings.ExpectedSpaceComplexity);
                    this.FindControl<TextBox>("TxtCodeTimeLimit")!.Text = settings.TimeLimitSeconds.ToString();
                    this.FindControl<TextBox>("TxtCodeMemoryLimit")!.Text = settings.MemoryLimitMb.ToString();
                    this.FindControl<TextBox>("TxtCodeTestWeight")!.Text = settings.TestCaseWeight.ToString(System.Globalization.CultureInfo.CurrentCulture);
                    this.FindControl<TextBox>("TxtCodeComplexityWeight")!.Text = settings.ComplexityWeight.ToString(System.Globalization.CultureInfo.CurrentCulture);
                }

                // Testler formda boş satırla ayrılmış bloklar olarak gösterilir (kaydederken aynı biçimde okunur).
                var testCases = _questionService.GetCodingTestCases(question.Id, includeHidden: true);
                this.FindControl<TextBox>("TxtTestInputs")!.Text = string.Join("\n\n", testCases.Select(t => t.Input));
                this.FindControl<TextBox>("TxtExpectedOutputs")!.Text = string.Join("\n\n", testCases.Select(t => t.ExpectedOutput));
            }
            else
            {
                TxtOptA.Text = question.OptionA;
                TxtOptB.Text = question.OptionB;
                TxtOptC.Text = question.OptionC;
                TxtOptD.Text = question.OptionD;
                TxtCorrectAnswer.Text = question.CorrectAnswer;
            }

            TxtAddQuestionHeader.Text = $"Soruyu Düzenle (Soru No: {question.Id})";
            BtnSaveQuestion.Content = "Değişiklikleri Kaydet";
            ShowScreen(Screen.Add);
            TxtStatus.Foreground = Brush.Parse("#FCD34D");
            TxtStatus.Text = "Soru türü düzenlemede değiştirilemez. Daha önce teslim edilmiş sınav sonuçları değişmez.";
        }

        private static void SelectComboItem(ComboBox? comboBox, string value)
        {
            if (comboBox == null) return;
            var match = comboBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(item => string.Equals(item.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase));
            if (match != null)
                comboBox.SelectedItem = match;
        }

        private void OnDeleteQuestionClicked(object? sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is int id)
            {
                _pendingDeleteId = id;

                string text =
                    (button.DataContext as Question)?.QuestionText ?? "";

                TxtConfirmQuestion.Text = text.Length > 120
                    ? text.Substring(0, 120) + "..."
                    : text;

                ConfirmOverlay.IsVisible = true;
            }
        }

        private void OnConfirmDeleteClicked(object? sender, RoutedEventArgs e)
        {
            if (_pendingDeleteExamId is int examId)
            {
                try
                {
                    bool deleted = _examService.DeleteExam(examId);
                    TxtExamsStatus.Text = deleted ? "Sınav ve bu sınava bağlı sonuç/yanıt kayıtları silindi." : "Sınav bulunamadı.";
                    LoadExams();
                }
                catch (Exception ex)
                {
                    TxtExamsStatus.Text = "Sınav silinemedi: " + ex.Message;
                }
                CloseConfirm();
                return;
            }

            if (_pendingDeleteId is int id)
            {
                try
                {
                    var usedIn = _questionService.GetExamTitlesUsingQuestion(id);
                    if (usedIn.Count > 0)
                    {
                        TxtListStatus.Foreground = Brush.Parse("#FB7185");
                        TxtListStatus.Text = "Bu soru şu sınavlarda kullanıldığı için silinemez: " + string.Join(", ", usedIn) +
                            ". Önce soruyu bu sınavlardan çıkarın veya sınavları silin.";
                    }
                    else
                    {
                        TxtListStatus.Foreground = Brush.Parse("#5EEAD4");
                        TxtListStatus.Text = _questionService.DeleteQuestion(id)
                            ? "Soru silindi."
                            : "Soru bulunamadı.";
                    }
                }
                catch (Exception ex)
                {
                    TxtListStatus.Text = "Silme hatası: " + ex.Message;
                }

                LoadQuestions();
            }

            CloseConfirm();
        }

        private void OnCancelDeleteClicked(object? sender, RoutedEventArgs e)
        {
            CloseConfirm();
        }

        private void CloseConfirm()
        {
            _pendingDeleteId = null;
            _pendingDeleteExamId = null;
            TxtConfirmQuestion.Text = string.Empty;
            TxtConfirmTitle.Text = "Soruyu Sil";
            ConfirmOverlay.IsVisible = false;
        }

        private void OnRefreshClicked(object? sender, RoutedEventArgs e)
        {
            if (_current == Screen.Exams)
            {
                LoadExams();
                TxtExamsStatus.Text = "Sınav listesi yenilendi.";
            }
            else if (_current == Screen.Exam)
            {
                LoadExamQuestions();
            }
            else
            {
                LoadQuestions();
            }
        }

        private void LoadQuestions()
        {
            QuestionsListBox.ItemsSource = _questionService.GetAllQuestions();
        }

        private void ClearForm()
        {
            TxtQuestionText.Text = string.Empty;
            TxtQuestionPoints.Text = "10";
            TxtCategory.Text = string.Empty;
            TxtOptA.Text = string.Empty;
            TxtOptB.Text = string.Empty;
            TxtOptC.Text = string.Empty;
            TxtOptD.Text = string.Empty;
            TxtCorrectAnswer.Text = string.Empty;
            var cmbType = this.FindControl<ComboBox>("CmbQuestionType");
            if (cmbType != null)
            {
                cmbType.SelectedIndex = 0;
                cmbType.IsEnabled = true;
            }
            this.FindControl<ComboBox>("CmbExpectedTime")!.SelectedIndex = 2;
            this.FindControl<ComboBox>("CmbExpectedSpace")!.SelectedIndex = 0;
            _editingQuestionId = null;
            TxtAddQuestionHeader.Text = "Yeni Soru Ekle";
            BtnSaveQuestion.Content = "Soruyu Kaydet";
            this.FindControl<TextBox>("TxtTestInputs")!.Text = string.Empty;
            this.FindControl<TextBox>("TxtExpectedOutputs")!.Text = string.Empty;
            this.FindControl<TextBox>("TxtCodeTimeLimit")!.Text = "5";
            this.FindControl<TextBox>("TxtCodeMemoryLimit")!.Text = "128";
            this.FindControl<TextBox>("TxtCodeTestWeight")!.Text = "80";
            this.FindControl<TextBox>("TxtCodeComplexityWeight")!.Text = "20";
            TxtStatus.Text = string.Empty;
        }

        private void OnSaveExamDraftClicked(object? sender, RoutedEventArgs e)
        {
            SaveExam(publish: false);
        }

        private void OnPublishExamClicked(object? sender, RoutedEventArgs e)
        {
            SaveExam(publish: true);
        }

        private void SaveExam(bool publish)
        {
            string title = TxtExamTitle.Text?.Trim() ?? string.Empty;
            string description = TxtExamDescription.Text?.Trim() ?? string.Empty;
            if (!int.TryParse(TxtExamDuration.Text, out int duration) || duration < 1 || duration > 600)
            {
                TxtExamStatus.Foreground = Brush.Parse("#FB7185");
                TxtExamStatus.Text = "Sınav süresi 1 ile 600 dakika arasında tam sayı olmalıdır.";
                return;
            }

            if (string.IsNullOrWhiteSpace(title))
            {
                TxtExamStatus.Foreground = Brush.Parse("#FB7185");
                TxtExamStatus.Text = "Lütfen sınav adı girin.";
                return;
            }

            var selectedQuestionItems = ExamQuestionListBox.Items?
                .OfType<Question>()
                .Where(q => q.IsSelected)
                .ToList() ?? new List<Question>();
            var selectedQuestions = selectedQuestionItems.Select(q => q.Id).ToList();
            double selectedPointsTotal = selectedQuestionItems.Sum(q => q.Points);

            if (selectedPointsTotal > 100.000001)
            {
                TxtExamStatus.Foreground = Brush.Parse("#FB7185");
                TxtExamStatus.Text = $"Seçilen soruların toplamı {selectedPointsTotal:0.##} puan. Sınav toplamı 100 puanı aşamaz. Lütfen soru seçimini düzeltin.";
                return;
            }

            if (publish && selectedQuestions.Count == 0)
            {
                TxtExamStatus.Foreground = Brush.Parse("#FB7185");
                TxtExamStatus.Text = "Yayınlamak için en az bir soru seçmelisiniz.";
                return;
            }

            try
            {
                if (_editingExamId.HasValue)
                {
                    int examId = _editingExamId.Value;

                    // Öğrenci girdikten sonra soru listesi değişirse sınavdaki öğrenciler görmedikleri
                    // sorulara göre puanlanır; bu yüzden yalnızca başlık/açıklama/süre değiştirilebilir.
                    var currentIds = _examService.GetQuestionIdsForExam(examId);
                    bool questionsChanged = !currentIds.OrderBy(x => x).SequenceEqual(selectedQuestions.OrderBy(x => x));
                    if (questionsChanged && _examService.HasAttempts(examId))
                    {
                        TxtExamStatus.Foreground = Brush.Parse("#FB7185");
                        TxtExamStatus.Text = "Bu sınava öğrenci giriş yaptığı için soruları değiştirilemez. Başlık, açıklama ve süreyi değiştirebilir ya da yeni bir sınav oluşturabilirsiniz.";
                        return;
                    }

                    _examService.UpdateExam(new Exam { Id = examId, Title = title, Description = description, DurationMinutes = duration });
                    _examService.SetExamQuestions(examId, selectedQuestions);

                    if (publish)
                    {
                        _examService.PublishExam(examId);
                    }

                    TxtExamStatus.Foreground = Brush.Parse("#5EEAD4");
                    TxtExamStatus.Text = publish ? "Sınav güncellendi ve yayınlandı." : "Sınav güncellendi.";

                    // Form temizlenir; aksi halde tekrar "Yayınla"ya basmak aynı sınavın kopyasını oluşturuyordu.
                    _editingExamId = null;
                    TxtExamTitle.Text = string.Empty;
                    TxtExamDescription.Text = string.Empty;
                    TxtExamDuration.Text = "15";
                    ClearExamQuestionSelections();
                }
                else
                {
                    var exam = new Exam
                    {
                        Title = title,
                        Description = description,
                        DurationMinutes = duration,
                        Status = publish ? "Published" : "Draft",
                        CreatedAt = DateTime.Now
                    };

                    int newExamId = _examService.CreateExamAndGetId(exam);

                    _examService.SetExamQuestions(newExamId, selectedQuestions);

                    TxtExamStatus.Foreground = Brush.Parse("#5EEAD4");
                    TxtExamStatus.Text = publish
                        ? "Sınav oluşturuldu ve yayınlandı!"
                        : "Sınav taslak olarak kaydedildi.";

                    TxtExamTitle.Text = string.Empty;
                    TxtExamDescription.Text = string.Empty;
                    TxtExamDuration.Text = "15";
                    ClearExamQuestionSelections();
                }

                LoadExams();
            }
            catch (Exception ex)
            {
                TxtExamStatus.Foreground = Brush.Parse("#FB7185");
                TxtExamStatus.Text = "İşlem hatası: " + ex.Message;
            }
        }

        private void OnLogoutClick(object? sender, RoutedEventArgs e)
        {
            _activeStudentsTimer.Stop();
            NetworkService.StopServer();

            if (TopLevel.GetTopLevel(this) is MainWindow mainWindow)
            {
                mainWindow.ShowLogin();
            }
        }

        private void OnDeleteExamClicked(object? sender, RoutedEventArgs e)
        {
            if (ExamsListBox.SelectedItem is not Exam exam)
            {
                TxtExamsStatus.Text = "Silmek için önce bir sınav seçin.";
                return;
            }
            _pendingDeleteExamId = exam.Id;
            TxtConfirmTitle.Text = "Sınavı Sil";
            TxtConfirmQuestion.Text = $"{exam.Title}\nBu sınavın sonuçları ve analiz kayıtları da silinecek.";
            ConfirmOverlay.IsVisible = true;
        }

        private void OnCloseExamClicked(object? sender, RoutedEventArgs e)
        {
            if (ExamsListBox.SelectedItem is not Exam exam)
            {
                TxtExamsStatus.Text = "Kapatmak için önce bir sınav seçin.";
                return;
            }
            if (exam.Status != "Published")
            {
                TxtExamsStatus.Text = "Yalnızca yayındaki bir sınav kapatılabilir.";
                return;
            }
            try
            {
                _examService.CloseExam(exam.Id);
                TxtExamsStatus.Text = $"\"{exam.Title}\" yeni girişlere kapatıldı. Süresi devam eden öğrenciler teslim edebilir. Tekrar açmak için \"Soruları Düzenle\" ekranından yayınlayın.";
                LoadExams();
            }
            catch (Exception ex)
            {
                TxtExamsStatus.Text = "Sınav kapatılamadı: " + ex.Message;
            }
        }

        private void OnEditExamQuestionsClicked(object? sender, RoutedEventArgs e)
        {
            if (ExamsListBox.SelectedItem is not Exam exam)
            {
                TxtExamsStatus.Text = "Lütfen önce bir sınav seçin.";
                return;
            }

            _editingExamId = exam.Id;

            TxtExamTitle.Text = exam.Title;
            TxtExamDescription.Text = exam.Description;
            TxtExamDuration.Text = exam.DurationMinutes.ToString();

            ShowScreen(Screen.Exam);

            var selectedIds = _examService.GetQuestionIdsForExam(exam.Id);

            foreach (var question in ExamQuestionListBox.Items?.OfType<Question>() ?? Enumerable.Empty<Question>())
                question.IsSelected = selectedIds.Contains(question.Id);
            UpdateSelectedQuestionSummary();

            TxtExamStatus.Text = "Seçili sınavı düzenliyorsunuz. Soruları işaretleyip kaydedin.";
        }
        private void OnMenuTeachersClicked(object? sender, RoutedEventArgs e)
        {
            ShowScreen(_current == Screen.Teachers ? Screen.Welcome : Screen.Teachers);
        }

        private void LoadTeachers()
        {
            TeachersListBox.ItemsSource = new AuthService().GetUsersByRole("Teacher")
                .Select(t => $"{t.FullName}  •  Kullanıcı adı: {t.Username}")
                .ToList();
        }

        // Yeni öğretmen hesabını yalnızca giriş yapmış bir öğretmen açabilir.
        private void OnAddTeacherClicked(object? sender, RoutedEventArgs e)
        {
            string password = TxtNewTeacherPassword.Text ?? string.Empty;
            if (password != (TxtNewTeacherPasswordRepeat.Text ?? string.Empty))
            {
                TxtTeacherStatus.Foreground = Brush.Parse("#FB7185");
                TxtTeacherStatus.Text = "Parolalar birbiriyle aynı değil.";
                return;
            }

            try
            {
                string? error = new AuthService().CreateUser(TxtNewTeacherUsername.Text ?? string.Empty, password,
                    TxtNewTeacherName.Text ?? string.Empty, "Teacher");
                if (error != null)
                {
                    TxtTeacherStatus.Foreground = Brush.Parse("#FB7185");
                    TxtTeacherStatus.Text = error;
                    return;
                }

                TxtTeacherStatus.Foreground = Brush.Parse("#5EEAD4");
                TxtTeacherStatus.Text = $"Öğretmen hesabı oluşturuldu: {TxtNewTeacherUsername.Text?.Trim()}. Bu bilgisayarda bu kullanıcı adı ve parolayla giriş yapılabilir.";
                TxtNewTeacherName.Text = string.Empty;
                TxtNewTeacherUsername.Text = string.Empty;
                TxtNewTeacherPassword.Text = string.Empty;
                TxtNewTeacherPasswordRepeat.Text = string.Empty;
                LoadTeachers();
            }
            catch (Exception ex)
            {
                TxtTeacherStatus.Foreground = Brush.Parse("#FB7185");
                TxtTeacherStatus.Text = "Hesap oluşturulamadı: " + ex.Message;
            }
        }

        private void OnChangePasswordClicked(object? sender, RoutedEventArgs e)
        {
            if (_currentUser == null)
            {
                TxtPasswordStatus.Foreground = Brush.Parse("#FB7185");
                TxtPasswordStatus.Text = "Oturum bilgisi bulunamadı; çıkış yapıp tekrar giriş yapın.";
                return;
            }
            string newPassword = TxtNewPassword.Text ?? string.Empty;
            if (newPassword != (TxtNewPasswordRepeat.Text ?? string.Empty))
            {
                TxtPasswordStatus.Foreground = Brush.Parse("#FB7185");
                TxtPasswordStatus.Text = "Yeni parolalar birbiriyle aynı değil.";
                return;
            }
            try
            {
                string? error = new AuthService().ChangePassword(_currentUser.Username, TxtCurrentPassword.Text ?? string.Empty, newPassword);
                TxtPasswordStatus.Foreground = Brush.Parse(error == null ? "#5EEAD4" : "#FB7185");
                TxtPasswordStatus.Text = error ?? "Parolanız değiştirildi. Bir sonraki girişte yeni parolayı kullanın.";
                if (error == null)
                {
                    TxtCurrentPassword.Text = string.Empty;
                    TxtNewPassword.Text = string.Empty;
                    TxtNewPasswordRepeat.Text = string.Empty;
                }
            }
            catch (Exception ex)
            {
                TxtPasswordStatus.Foreground = Brush.Parse("#FB7185");
                TxtPasswordStatus.Text = "Parola değiştirilemedi: " + ex.Message;
            }
        }

        private void OnMenuActiveStudentsClicked(object? sender, RoutedEventArgs e)
        {
            ShowScreen(_current == Screen.ActiveStudents ? Screen.Welcome : Screen.ActiveStudents);
        }

        private void OnRefreshActiveStudentsClicked(object? sender, RoutedEventArgs e)
        {
            LoadActiveStudents();
        }

        private void LoadActiveStudents()
        {
            var activeList = NetworkService.GetActiveStudents();
            ActiveStudentsListBox.ItemsSource = activeList;
            TxtActiveCount.Text = $"{activeList.Count} Çevrimiçi";
        }
    }
}