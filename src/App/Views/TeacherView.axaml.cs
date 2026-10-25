using Avalonia.Controls;
using Avalonia.Interactivity;
using App.Models;
using App.Services;

namespace App.Views
{
    public partial class TeacherView : UserControl
    {
        private readonly QuestionService _questionService;

        public TeacherView()
        {
            InitializeComponent();
            _questionService = new QuestionService();
            LoadQuestions();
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

            if (!string.IsNullOrWhiteSpace(newQuestion.QuestionText))
            {
                _questionService.AddQuestion(newQuestion);
                LoadQuestions();
                ClearForm();
            }
        }

        private void OnRefreshClicked(object? sender, RoutedEventArgs e)
        {
            LoadQuestions();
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
        }
    }
}