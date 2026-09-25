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
    private bool _newWordTimerEnabled;

    [ObservableProperty]
    private int _newWordTimerSeconds = 60;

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
            Duration = NewWordDuration,
            Intensity = NewWordIntensity,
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
        NewWordDuration = 1000;
        NewWordIntensity = 50;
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
