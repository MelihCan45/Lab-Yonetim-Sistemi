using Avalonia.Controls;
using Avalonia.Interactivity;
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
        private Exam? _currentExam;
        private readonly User? _currentUser;
        private List<Question> _currentQuestions = new();

        public StudentView(User? currentUser)
        {
            InitializeComponent();
            _examService = new ExamService();
            _currentUser = currentUser;

            LoadPublishedExams();
        }

        public StudentView()
        {
            InitializeComponent();
            _examService = new ExamService();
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
                }
            }
        }

        private void OnSubmitExamClick(object? sender, RoutedEventArgs e)
        {
            if (_currentQuestions.Count == 0 || _currentExam == null) return;

            int correctCount = 0;
            int totalQuestions = _currentQuestions.Count;

            // Düzeltildi: GetVisualDescendants().OfType<RadioButton>() kullanımı
            var radioButtons = ExamQuestionsTakeListBox.GetVisualDescendants().OfType<RadioButton>();

            foreach (var question in _currentQuestions)
            {
                var selectedRadio = radioButtons
                    .FirstOrDefault(r => r.GroupName == question.Id.ToString() && r.IsChecked == true);

                if (selectedRadio != null && selectedRadio.Tag is string answerTag)
                {
                    if (answerTag.Trim().Equals(question.CorrectAnswer.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        correctCount++;
                    }
                }
            }

            double score = ((double)correctCount / totalQuestions) * 100;

            var result = new ExamResult
            {
                ExamId = _currentExam.Id,
                ExamTitle = _currentExam.Title,
                StudentName = _currentUser?.FullName ?? "Bilinmeyen Öğrenci",
                Score = score,
                CorrectCount = correctCount,
                TotalQuestions = totalQuestions,
                SubmittedAt = DateTime.Now
            };

            _examService.SaveExamResult(result);
            TakeExamPanel.IsVisible = false;
            ExamListPanel.IsVisible = true;

            TxtStudentStatus.Foreground = Avalonia.Media.Brushes.Green;
            TxtStudentStatus.Text = $"Sınav başarıyla tamamlandı! Doğru: {correctCount}/{totalQuestions} - Puanınız: {score:F0}";

            LoadPublishedExams();
        }

        private void OnLogoutClick(object? sender, RoutedEventArgs e)
        {
            if (TopLevel.GetTopLevel(this) is MainWindow mainWindow)
            {
                mainWindow.ShowLogin();
            }
        }
    }
}