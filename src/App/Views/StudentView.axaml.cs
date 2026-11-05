using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using App.Models;
using App.Services;
using System;
using System.Collections.Generic;
using System.Linq;

namespace App.Views
{
    public partial class StudentView : UserControl
    {
        private readonly ExamService _examService;
        private readonly LogService _logService;
        private Exam? _currentExam;
        private readonly User? _currentUser;
        private List<Question> _currentQuestions = new();

        // Geri sayım sayacı değişkenleri
        private DispatcherTimer? _examTimer;
        private TimeSpan _remainingTime;

        public StudentView(User? currentUser)
        {
            InitializeComponent();
            _examService = new ExamService();
            _logService = new LogService();
            _currentUser = currentUser;

            LoadPublishedExams();
        }

        public StudentView()
        {
            InitializeComponent();
            _examService = new ExamService();
            _logService = new LogService();
            LoadPublishedExams();
        }

        private void LoadPublishedExams()
        {
            var allExams = _examService.GetAllExams();
            var publishedExams = allExams.Where(e => e.Status == "Published").ToList();
            ActiveExamsListBox.ItemsSource = publishedExams;

            if (publishedExams.Count == 0)
            {
                TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Orange;
                TxtStudentStatus.Text = "Şu an aktif yayınlanmış bir sınav bulunmuyor.";
            }
            else
            {
                TxtStudentStatus.Text = string.Empty;
            }
        }

        private void OnStartExamClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is int examId)
            {
                var exams = _examService.GetAllExams();
                _currentExam = exams.FirstOrDefault(x => x.Id == examId);

                if (_currentExam != null)
                {
                    _currentQuestions = _examService.GetQuestionsForExam(examId);

                    if (_currentQuestions.Count == 0)
                    {
                        TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Red;
                        TxtStudentStatus.Text = "Bu sınava henüz soru eklenmemiş.";
                        return;
                    }

                    TxtExamTitleHeader.Text = _currentExam.Title;
                    ExamQuestionsTakeListBox.ItemsSource = _currentQuestions;

                    ExamListPanel.IsVisible = false;
                    TakeExamPanel.IsVisible = true;

                    // Arayüz elemanları oluştuktan sonra soru türüne göre panelleri ayarla
                    Dispatcher.UIThread.Post(AdjustQuestionControls, DispatcherPriority.Loaded);

                    // Sınav süresini başlat (varsayılan 15 dk)
                    int durationMinutes = _currentExam.DurationMinutes > 0 ? _currentExam.DurationMinutes : 15;
                    StartTimer(durationMinutes);
                }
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

        private void StartTimer(int minutes)
        {
            _remainingTime = TimeSpan.FromMinutes(minutes);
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
                timerBox.Text = _remainingTime.ToString(@"mm\:ss");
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

        private void AutoSubmitOnTimeOut()
        {
            Console.WriteLine(">>> SÜRE DOLDU! OTOMATİK TESLİM EDİLİYOR... <<<");
            SubmitExam(isAutoSubmit: true);
        }

        private void OnSubmitExamClick(object? sender, RoutedEventArgs e)
        {
            StopTimer();
            SubmitExam(isAutoSubmit: false);
        }

        private void SubmitExam(bool isAutoSubmit)
        {
            if (_currentQuestions.Count == 0 || _currentExam == null)
            {
                return;
            }

            int correctCount = 0;
            int totalQuestions = _currentQuestions.Count;
            var detailsList = new List<string>();

            var radioButtons = ExamQuestionsTakeListBox.GetVisualDescendants().OfType<RadioButton>().ToList();
            var textBoxes = ExamQuestionsTakeListBox.GetVisualDescendants().OfType<TextBox>().ToList();

            for (int i = 0; i < _currentQuestions.Count; i++)
            {
                var question = _currentQuestions[i];
                string studentAnswer = "";
                bool isCorrect = false;

                if (question.QuestionType == "Classic")
                {
                    var txtAnswer = textBoxes.FirstOrDefault(t => t.Tag is int qId && qId == question.Id);
                    studentAnswer = txtAnswer?.Text?.Trim() ?? "";

                    if (!string.IsNullOrEmpty(studentAnswer))
                    {
                        string expected = question.CorrectAnswer.Trim();

                        // 1. Durum: Büyük/küçük harf duyarsız tam eşleşme
                        bool exactMatch = studentAnswer.Equals(expected, StringComparison.OrdinalIgnoreCase);

                        // 2. Durum: Boşluklar önemsiz (örn: "kerem küçük" == "keremküçük")
                        string cleanStudent = studentAnswer.Replace(" ", "");
                        string cleanExpected = expected.Replace(" ", "");
                        bool noSpaceMatch = cleanStudent.Equals(cleanExpected, StringComparison.OrdinalIgnoreCase);

                        // 3. Durum: İçerme kontrolü
                        bool containsMatch = studentAnswer.Contains(expected, StringComparison.OrdinalIgnoreCase) ||
                                             expected.Contains(studentAnswer, StringComparison.OrdinalIgnoreCase);

                        if (exactMatch || noSpaceMatch || containsMatch)
                        {
                            correctCount++;
                            isCorrect = true;
                        }
                    }
                    detailsList.Add($"{i + 1}. Soru (Klasik): \"{studentAnswer}\" [{(isCorrect ? "Doğru" : "Yanlış")}]");
                }
                else
                {
                    var selectedRadio = radioButtons
                        .FirstOrDefault(r => r.GroupName == question.Id.ToString() && r.IsChecked == true);

                    if (selectedRadio != null && selectedRadio.Tag is string answerTag)
                    {
                        studentAnswer = answerTag.Trim();
                        if (studentAnswer.Equals(question.CorrectAnswer.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            correctCount++;
                            isCorrect = true;
                        }
                    }
                    detailsList.Add($"{i + 1}. Soru (Test): Seçilen [{studentAnswer}] [{(isCorrect ? "Doğru" : "Yanlış")}]");
                }
            }

            string allDetails = string.Join(" | ", detailsList);
            double score = ((double)correctCount / totalQuestions) * 100;
            string studentName = _currentUser?.FullName ?? "Bilinmeyen Öğrenci";

            var result = new ExamResult
            {
                ExamId = _currentExam.Id,
                ExamTitle = _currentExam.Title,
                StudentName = studentName,
                Score = score,
                CorrectCount = correctCount,
                TotalQuestions = totalQuestions,
                SubmittedAt = DateTime.Now,
                Details = allDetails
            };

            // Veritabanına kaydet
            _examService.SaveExamResult(result);

            // Log kütüğüne yaz (detaylı format)
            _logService.SinavGonderimKaydet(studentName, $"{_currentExam.Title} -> {allDetails}", (int)score);

            TakeExamPanel.IsVisible = false;
            ExamListPanel.IsVisible = true;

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
        private void OnActiveExamsTabClick(object? sender, RoutedEventArgs e)
        {
            BtnTabActiveExams.Background = Avalonia.Media.Brush.Parse("#0e639c");
            BtnTabPastExams.Background = Avalonia.Media.Brush.Parse("#333333");

            ExamListPanel.IsVisible = true;
            PastExamsPanel.IsVisible = false;
            TakeExamPanel.IsVisible = false;

            LoadPublishedExams();
        }

        private void OnPastExamsTabClick(object? sender, RoutedEventArgs e)
        {
            try
            {
                BtnTabActiveExams.Background = Avalonia.Media.Brush.Parse("#333333");
                BtnTabPastExams.Background = Avalonia.Media.Brush.Parse("#0e639c");

                ExamListPanel.IsVisible = false;
                PastExamsPanel.IsVisible = true;
                TakeExamPanel.IsVisible = false;

                string studentName = _currentUser?.FullName ?? "";
                var pastResults = _examService.GetResultsByStudent(studentName);
                PastExamsListBox.ItemsSource = pastResults;

                if (pastResults == null || pastResults.Count == 0)
                {
                    TxtPastExamsStatus.Text = "Henüz tamamladığınız bir sınav bulunmuyor.";
                }
                else
                {
                    TxtPastExamsStatus.Text = $"Toplam {pastResults.Count} sınav tamamlandı.";
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($">>> HATA (OnPastExamsTabClick): {ex.Message}");
            }
        }
        private void OnLogoutClick(object? sender, RoutedEventArgs e)
        {
            StopTimer();
            if (TopLevel.GetTopLevel(this) is MainWindow mainWindow)
            {
                mainWindow.ShowLogin();
            }
        }
    }
}