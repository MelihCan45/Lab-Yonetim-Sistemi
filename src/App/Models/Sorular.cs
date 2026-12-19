using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace App.Models
{
    public class Question : INotifyPropertyChanged
    {
        private string _codeStatus = "Kod henüz değerlendirilmedi.";
        private string _studentCode = string.Empty;
        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        public int Id { get; set; }
        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                OnPropertyChanged();
            }
        }
        public double Points { get; set; } = 10;
        public string QuestionText { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string QuestionType { get; set; } = "MultipleChoice";
        public string OptionA { get; set; } = string.Empty;
        public string OptionB { get; set; } = string.Empty;
        public string OptionC { get; set; } = string.Empty;
        public string OptionD { get; set; } = string.Empty;
        public string CorrectAnswer { get; set; } = string.Empty;
        public string StudentAnswer { get; set; } = string.Empty;
        public string StudentCode
        {
            get => _studentCode;
            set
            {
                if (_studentCode == value) return;
                _studentCode = value;
                CodeWasRun = false;
                OnPropertyChanged();
                CodeStatus = string.IsNullOrWhiteSpace(value) ? "Kod henüz değerlendirilmedi." : "Kod değişti; puanlanması için yeniden test edin.";
            }
        }
        public string LastRunSourceCode { get; set; } = string.Empty;
        public double CodePointsEarned { get; set; }
        public int CodePassedCount { get; set; }
        public int CodeTotalCount { get; set; }
        public string CodeStatus
        {
            get => _codeStatus;
            set { if (_codeStatus == value) return; _codeStatus = value; OnPropertyChanged(); }
        }
        public bool CodeWasRun { get; set; }
        public string ExpectedTimeComplexity { get; set; } = string.Empty;
        public string ExpectedSpaceComplexity { get; set; } = string.Empty;
        public int TimeLimitSeconds { get; set; } = 5;
        public int MemoryLimitMb { get; set; } = 128;
        public bool IsCoding => QuestionType == "Coding";
        public bool IsClassic => QuestionType == "Classic";
        public bool IsMultipleChoice => QuestionType == "MultipleChoice";
    }
}