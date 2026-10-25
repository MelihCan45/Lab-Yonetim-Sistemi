using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using App.Models;
using App.Services;

namespace App.Views
{
    public partial class TeacherView : UserControl
    {
        private enum Screen { Welcome, List, Add }

        private readonly QuestionService _questionService;
        private Screen _current = Screen.Welcome;

        private static readonly IBrush ActiveBrush = Brush.Parse("#007acc");
        private static readonly IBrush PassiveBrush = Brush.Parse("#333333");

        public TeacherView()
        {
            InitializeComponent();
            _questionService = new QuestionService();
            ShowScreen(Screen.Welcome);
        }

        private void ShowScreen(Screen screen)
        {
            _current = screen;

            WelcomePanel.IsVisible = screen == Screen.Welcome;
            DashboardPanel.IsVisible = screen == Screen.List;
            AddQuestionPanel.IsVisible = screen == Screen.Add;

            MenuListButton.Background = screen == Screen.List ? ActiveBrush : PassiveBrush;
            MenuAddButton.Background = screen == Screen.Add ? ActiveBrush : PassiveBrush;

            if (screen == Screen.List)
                LoadQuestions();
            else if (screen == Screen.Add)
                TxtStatus.Text = string.Empty;
        }

        private void OnMenuListClicked(object? sender, RoutedEventArgs e)
        {
            ShowScreen(_current == Screen.List ? Screen.Welcome : Screen.List);
        }

        private void OnMenuAddClicked(object? sender, RoutedEventArgs e)
        {
            ShowScreen(_current == Screen.Add ? Screen.Welcome : Screen.Add);
        }

        private void OnBackClicked(object? sender, RoutedEventArgs e)
        {
            ClearForm();
            ShowScreen(Screen.Welcome);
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
            TxtStatus.Text = string.Empty;
        }
    }
}