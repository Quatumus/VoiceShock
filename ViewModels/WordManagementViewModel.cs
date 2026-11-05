using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using VoiceShock.Data;
using VoiceShock.Models;

namespace VoiceShock.ViewModels;

public partial class WordManagementViewModel : ViewModelBase
{
    [ObservableProperty]
    private ObservableCollection<Word> _words = new();

    [ObservableProperty]
    private string _newWordText = string.Empty;

    [ObservableProperty]
    private int _newWordDuration = 1000;

    [ObservableProperty]
    private int _newWordIntensity = 50;

    [ObservableProperty]
    private ActionType _newWordAction = ActionType.Shock;

    [ObservableProperty]
    private WarningActionType _newWordWarningAction = WarningActionType.None;

    [ObservableProperty]
    private int _newWordWarningDuration = 1000;

    [ObservableProperty]
    private int _newWordWarningIntensity = 50;

    [ObservableProperty]
    private int _newWordWarningCooldownSeconds = 10;

    [ObservableProperty]
    private bool _newWordTimerEnabled;

    [ObservableProperty]
    private int _newWordTimerSeconds = 60;

    /// <summary>
    /// The main action options offered in the add-word form. A word always
    /// has a main action, so None is not offered.
    /// </summary>
    public IReadOnlyList<ActionType> ActionOptions { get; } =
        new[] { ActionType.Shock, ActionType.Vibrate, ActionType.Beep };

    /// <summary>
    /// The warning action options offered in the add-word form; None disables
    /// the warning so the main action fires on the first trigger.
    /// </summary>
    public IReadOnlyList<WarningActionType> WarningActionOptions { get; } =
        new[] { WarningActionType.None, WarningActionType.Shock, WarningActionType.Vibrate, WarningActionType.Beep };

    /// <summary>
    /// True when the add-word form has a warning action selected; gates the
    /// warning duration/intensity/cooldown inputs.
    /// </summary>
    public bool NewWordWarningActive => NewWordWarningAction != WarningActionType.None;

    partial void OnNewWordWarningActionChanged(WarningActionType value)
    {
        OnPropertyChanged(nameof(NewWordWarningActive));
    }

    [ObservableProperty]
    private int _wordCount;

    [ObservableProperty]
    private bool _isWordsEmpty;

    public WordManagementViewModel()
    {
        LoadWords();
    }

    private void LoadWords()
    {
        using var db = new AppDbContext();
        var words = db.Words.ToList();
        Words = new ObservableCollection<Word>(words);
        WordCount = Words.Count;
        IsWordsEmpty = Words.Count == 0;
    }

    [RelayCommand]
    private void AddWord()
    {
        if (string.IsNullOrWhiteSpace(NewWordText)) return;

        var word = new Word
        {
            Text = NewWordText,
            Enabled = true,
            Action = NewWordAction,
            Duration = NewWordDuration,
            Intensity = NewWordIntensity,
            WarningAction = NewWordWarningAction,
            WarningDuration = NewWordWarningDuration,
            WarningIntensity = NewWordWarningIntensity,
            WarningCooldownSeconds = NewWordWarningCooldownSeconds,
            TimerEnabled = NewWordTimerEnabled,
            TimerSeconds = NewWordTimerSeconds
        };

        using var db = new AppDbContext();
        db.Words.Add(word);
        db.SaveChanges();

        Words.Add(word);
        WordCount = Words.Count;
        IsWordsEmpty = false;

        // Reset inputs
        NewWordText = string.Empty;
        NewWordAction = ActionType.Shock;
        NewWordDuration = 1000;
        NewWordIntensity = 50;
        NewWordWarningAction = WarningActionType.None;
        NewWordWarningDuration = 1000;
        NewWordWarningIntensity = 50;
        NewWordWarningCooldownSeconds = 10;
        NewWordTimerEnabled = false;
        NewWordTimerSeconds = 60;
    }

    [RelayCommand]
    private void RemoveWord(Word? word)
    {
        if (word == null) return;

        using var db = new AppDbContext();
        db.Words.Remove(word);
        db.SaveChanges();

        Words.Remove(word);
        WordCount = Words.Count;
        IsWordsEmpty = Words.Count == 0;
    }
}
