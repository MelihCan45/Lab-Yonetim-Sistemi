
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
            Results
        }

        private readonly QuestionService _questionService;
        private readonly ExamService _examService;

        private Screen _current = Screen.Welcome;
        private int? _pendingDeleteId = null;
        private int? _editingExamId = null;

        private static readonly IBrush ActiveBrush = Brush.Parse("#007acc");
        private static readonly IBrush PassiveBrush = Brush.Parse("#333333");

        public TeacherView()
        {
            InitializeComponent();

            _questionService = new QuestionService();
            _examService = new ExamService();

            ShowScreen(Screen.Welcome);
        }

        private void ShowScreen(Screen screen)
        {
            _current = screen;

            ResultsPanel.IsVisible = screen == Screen.Results;
            WelcomePanel.IsVisible = screen == Screen.Welcome;
            DashboardPanel.IsVisible = screen == Screen.List;
            AddQuestionPanel.IsVisible = screen == Screen.Add;
            CreateExamPanel.IsVisible = screen == Screen.Exam;
            ExamsPanel.IsVisible = screen == Screen.Exams;

            MenuResultsButton.Background = 
                screen == Screen.Results ? ActiveBrush : PassiveBrush;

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
            if (screen == Screen.List)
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
        
private void OnBackClicked(object? sender, RoutedEventArgs e)
{
    _editingExamId = null;
    ExamQuestionListBox.SelectedItems?.Clear();

    ClearForm();
    TxtExamTitle.Text = string.Empty;
    TxtExamDescription.Text = string.Empty;

    ShowScreen(Screen.Welcome);
}
        private void OnMenuExamsClicked(
             object? sender,
             RoutedEventArgs e)
        {
             ShowScreen(_current == Screen.Exams
                 ? Screen.Welcome
                 : Screen.Exams);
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
    

        private void OnAddQuestionClicked(object? sender, RoutedEventArgs e)
        {
            var newQuestion = new Question
            {
                QuestionText = TxtQuestionText.Text ?? string.Empty,
                Category = TxtCategory.Text ?? string.Empty,
                QuestionType = "MultipleChoice",
                OptionA = TxtOptA.Text ?? string.Empty,
                OptionB = TxtOptB.Text ?? string.Empty,
                OptionC = TxtOptC.Text ?? string.Empty,
                OptionD = TxtOptD.Text ?? string.Empty,
                CorrectAnswer = TxtCorrectAnswer.Text ?? string.Empty
            };

            if (string.IsNullOrWhiteSpace(newQuestion.QuestionText))
            {
                TxtStatus.Text = "Soru metni boş olamaz.";
                return;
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

        private void OnSaveExamDraftClicked(
            object? sender,
            RoutedEventArgs e)
        {
            SaveExam(publish: false);
        }

        private void OnPublishExamClicked(
            object? sender,
            RoutedEventArgs e)
        {
            SaveExam(publish: true);
        }

        private void SaveExam(bool publish)
        {
            string title = TxtExamTitle.Text?.Trim() ?? string.Empty;
            string description =
               TxtExamDescription.Text?.Trim() ?? string.Empty;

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
                TxtExamStatus.Text =
                   "Yayınlamak için en az bir soru seçmelisiniz.";
                return;
            }

            try
            {
                if (_editingExamId.HasValue)
                {
                   int examId = _editingExamId.Value;

                    _examService.SetExamQuestions(
                    examId, selectedQuestions);

                   if (publish)
                    {
                       _examService.PublishExam(examId);
                    }

                    TxtExamStatus.Foreground = Brush.Parse("#4ec9b0");
                    TxtExamStatus.Text =
                        "Sınavın soruları güncellendi.";

                     _editingExamId = null;
                }
                else
                {
                  var exam = new Exam
                  {
                    Title = title,
                    Description = description,
                    Status = publish ? "Published" : "Draft",
                    CreatedAt = DateTime.Now
                  };

                  int newExamId = _examService.CreateExamAndGetId(exam);

                  _examService.SetExamQuestions(
                    newExamId, selectedQuestions);

                  TxtExamStatus.Foreground = Brush.Parse("#4ec9b0");
                  TxtExamStatus.Text = publish
                    ? "Sınav oluşturuldu ve yayınlandı!"
                    : "Sınav taslak olarak kaydedildi.";

                  TxtExamTitle.Text = string.Empty;
                  TxtExamDescription.Text = string.Empty;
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
    

        private void OnEditExamQuestionsClicked(
            object? sender,
            RoutedEventArgs e)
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
              if (item is Question question &&
                selectedIds.Contains(question.Id))
              {
                ExamQuestionListBox.SelectedItems?.Add(question);
              }
            }

            TxtExamStatus.Text =
               "Seçili sınavı düzenliyorsunuz. Soruları işaretleyip kaydedin.";
        }
    }
}