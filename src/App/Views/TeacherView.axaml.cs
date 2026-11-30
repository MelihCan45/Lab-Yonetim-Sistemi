using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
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
            Logs,
            ActiveStudents
        }

        private readonly QuestionService _questionService;
        private readonly ExamService _examService;
        private readonly LogService _logService;

        private Screen _current = Screen.Welcome;
        private int? _pendingDeleteId = null;
        private int? _editingExamId = null;

        private static readonly IBrush ActiveBrush = Brush.Parse("#007acc");
        private static readonly IBrush PassiveBrush = Brush.Parse("#333333");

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

            // --- AĞ SUNUCUSUNU BAŞLAT (2. İSTER İÇİN) ---
            NetworkService.StartServer(5000);
            string localIp = NetworkService.GetLocalIPAddress();
            TxtServerIp.Text = $"Sunucu Aktif (LAN IP: {localIp}:5000)";

            ShowScreen(Screen.Welcome);
        }
        private void ShowScreen(Screen screen)
        {
            _current = screen;

            ResultsPanel.IsVisible = screen == Screen.Results;
            LogsPanel.IsVisible = screen == Screen.Logs;
            WelcomePanel.IsVisible = screen == Screen.Welcome;
            DashboardPanel.IsVisible = screen == Screen.List;
            AddQuestionPanel.IsVisible = screen == Screen.Add;
            CreateExamPanel.IsVisible = screen == Screen.Exam;
            ExamsPanel.IsVisible = screen == Screen.Exams;
            ActiveStudentsPanel.IsVisible = screen == Screen.ActiveStudents;
            MenuActiveStudentsButton.Background = screen == Screen.ActiveStudents ? ActiveBrush : Brush.Parse("#174b43");
            
            MenuResultsButton.Background =
                screen == Screen.Results ? ActiveBrush : PassiveBrush;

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

            if (screen == Screen.Results)
            {
                LoadExamResults();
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
        }

        private void OnMenuResultsClicked(object? sender, RoutedEventArgs e)
        {
            ShowScreen(_current == Screen.Results ? Screen.Welcome : Screen.Results);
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
            ExamQuestionListBox.SelectedItems?.Clear();

            ClearForm();
            TxtExamTitle.Text = string.Empty;
            TxtExamDescription.Text = string.Empty;
            TxtExamDuration.Text = "15";
            ShowScreen(Screen.Welcome);
        }

        private void LoadExamQuestions()
        {
            ExamQuestionListBox.ItemsSource =
                _questionService.GetAllQuestions();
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
            try
            {
                var optionsPanel = this.FindControl<StackPanel>("OptionsPanel");
                var lblCorrectAnswer = this.FindControl<TextBlock>("LblCorrectAnswer");
                var cmbType = sender as ComboBox;

                if (optionsPanel == null || lblCorrectAnswer == null || cmbType == null) return;

                if (cmbType.SelectedIndex == 1) // Klasik Soru
                {
                    optionsPanel.IsVisible = false;
                    lblCorrectAnswer.Text = "Beklenen Doğru Cevap (Anahtar Kelime):";
                }
                else // Çoktan Seçmeli
                {
                    optionsPanel.IsVisible = true;
                    lblCorrectAnswer.Text = "Doğru Cevap (A, B, C, D):";
                }
            }
            catch
            {
                // UI geçişlerinde hata fırlatmasını önle
            }
        }

        private void OnAddQuestionClicked(object? sender, RoutedEventArgs e)
        {
            var cmbType = this.FindControl<ComboBox>("CmbQuestionType");
            string qType = cmbType?.SelectedIndex == 1 ? "Classic" : "MultipleChoice";

            var newQuestion = new Question
            {
                QuestionText = TxtQuestionText.Text ?? string.Empty,
                Category = TxtCategory.Text ?? string.Empty,
                QuestionType = qType,
                OptionA = qType == "Classic" ? string.Empty : (TxtOptA.Text ?? string.Empty),
                OptionB = qType == "Classic" ? string.Empty : (TxtOptB.Text ?? string.Empty),
                OptionC = qType == "Classic" ? string.Empty : (TxtOptC.Text ?? string.Empty),
                OptionD = qType == "Classic" ? string.Empty : (TxtOptD.Text ?? string.Empty),
                CorrectAnswer = TxtCorrectAnswer.Text?.Trim() ?? string.Empty
            };

            if (string.IsNullOrWhiteSpace(newQuestion.QuestionText))
            {
                TxtStatus.Text = "Soru metni boş olamaz.";
                return;
            }

            if (string.IsNullOrWhiteSpace(newQuestion.CorrectAnswer))
            {
                TxtStatus.Text = "Doğru cevap alanı boş olamaz.";
                return;
            }

            if (qType == "MultipleChoice")
            {
                if (string.IsNullOrWhiteSpace(newQuestion.OptionA) ||
                    string.IsNullOrWhiteSpace(newQuestion.OptionB) ||
                    string.IsNullOrWhiteSpace(newQuestion.OptionC) ||
                    string.IsNullOrWhiteSpace(newQuestion.OptionD))
                {
                    TxtStatus.Text = "Çoktan seçmeli sorular için tüm şıklar doldurulmalıdır.";
                    return;
                }
            }

            _questionService.AddQuestion(newQuestion);

            ClearForm();
            ShowScreen(Screen.List);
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
            if (_pendingDeleteId is int id)
            {
                try
                {
                    TxtListStatus.Text = _questionService.DeleteQuestion(id)
                        ? "Soru silindi."
                        : "Soru bulunamadı.";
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
            TxtConfirmQuestion.Text = string.Empty;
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
            TxtCategory.Text = string.Empty;
            TxtOptA.Text = string.Empty;
            TxtOptB.Text = string.Empty;
            TxtOptC.Text = string.Empty;
            TxtOptD.Text = string.Empty;
            TxtCorrectAnswer.Text = string.Empty;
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

            if (string.IsNullOrWhiteSpace(title))
            {
                TxtExamStatus.Foreground = Brush.Parse("#ff6b6b");
                TxtExamStatus.Text = "Lütfen sınav adı girin.";
                return;
            }

            var selectedQuestions = ExamQuestionListBox.SelectedItems?
                .Cast<Question>()
                .Select(q => q.Id)
                .ToList() ?? new List<int>();

            if (publish && selectedQuestions.Count == 0)
            {
                TxtExamStatus.Foreground = Brush.Parse("#ff6b6b");
                TxtExamStatus.Text = "Yayınlamak için en az bir soru seçmelisiniz.";
                return;
            }

            try
            {
                if (_editingExamId.HasValue)
                {
                    int examId = _editingExamId.Value;

                    _examService.SetExamQuestions(examId, selectedQuestions);

                    if (publish)
                    {
                        _examService.PublishExam(examId);
                    }

                    TxtExamStatus.Foreground = Brush.Parse("#4ec9b0");
                    TxtExamStatus.Text = "Sınavın soruları güncellendi.";

                    _editingExamId = null;
                }
                else
                {
                    var durationBox = this.FindControl<TextBox>("TxtExamDuration");
                    int duration = 15;
                    if (durationBox != null && int.TryParse(durationBox.Text, out int parsedDuration) && parsedDuration > 0)
                    {
                        duration = parsedDuration;
                    }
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

                    TxtExamStatus.Foreground = Brush.Parse("#4ec9b0");
                    TxtExamStatus.Text = publish
                        ? "Sınav oluşturuldu ve yayınlandı!"
                        : "Sınav taslak olarak kaydedildi.";

                    TxtExamTitle.Text = string.Empty;
                    TxtExamDescription.Text = string.Empty;
                    TxtExamDescription.Text = "15";
                    ExamQuestionListBox.SelectedItems?.Clear();
                }

                LoadExams();
            }
            catch (Exception ex)
            {
                TxtExamStatus.Foreground = Brush.Parse("#ff6b6b");
                TxtExamStatus.Text = "İşlem hatası: " + ex.Message;
            }
        }

        private void OnLogoutClick(object? sender, RoutedEventArgs e)
        {
            if (TopLevel.GetTopLevel(this) is MainWindow mainWindow)
            {
                mainWindow.ShowLogin();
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

            ShowScreen(Screen.Exam);

            var selectedIds = _examService.GetQuestionIdsForExam(exam.Id);

            foreach (var item in ExamQuestionListBox.Items)
            {
                if (item is Question question && selectedIds.Contains(question.Id))
                {
                    ExamQuestionListBox.SelectedItems?.Add(question);
                }
            }

            TxtExamStatus.Text = "Seçili sınavı düzenliyorsunuz. Soruları işaretleyip kaydedin.";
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