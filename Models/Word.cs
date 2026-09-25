using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Runtime.CompilerServices;
using VoiceShock.Data;

namespace VoiceShock.Models;

public class Word : INotifyPropertyChanged
{
    private string _text = string.Empty;
    private bool _enabled;
    private int _duration;
    private int _intensity;
    private bool _timerEnabled;
    private int _timerSeconds = 60;

    [Key]
    public int Id { get; set; }

    public string Text
    {
        get => _text;
        set => SetProperty(ref _text, value);
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (SetProperty(ref _enabled, value))
            {
                SaveToDatabase();
            }
        }
    }

    public int Duration
    {
        get => _duration;
        set
        {
            if (SetProperty(ref _duration, value))
            {
                SaveToDatabase();
            }
        }
    }

    public int Intensity
    {
        get => _intensity;
        set
        {
            if (SetProperty(ref _intensity, value))
            {
                SaveToDatabase();
            }
        }
    }

    /// <summary>
    /// When true, the word is tracked on a timer: if it has not been spoken for
    /// <see cref="TimerSeconds"/> seconds while transcribing, the shockers are triggered.
    /// </summary>
    public bool TimerEnabled
    {
        get => _timerEnabled;
        set
        {
            if (SetProperty(ref _timerEnabled, value))
            {
                SaveToDatabase();
            }
        }
    }

    /// <summary>
    /// How long (in seconds) the word may go unspoken before the timer triggers the shockers.
    /// </summary>
    public int TimerSeconds
    {
        get => _timerSeconds;
        set
        {
            if (SetProperty(ref _timerSeconds, value))
            {
                SaveToDatabase();
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    /// <summary>
    /// Reentrancy guard: EF Core materializes entities through the CLR property
    /// setters, so the query and assignments inside a save can re-enter this
    /// method. Only the outermost call performs the save; nested calls return
    /// immediately. Without this guard a toggle recurses infinitely (each level
    /// opens a new context, causing excessive DB traffic and a freeze).
    /// </summary>
    private static readonly object _saveGate = new object();
    private static bool _saveInProgress;

    /// <summary>
    /// Auto-saves changed properties to the database, mirroring the Shocker model.
    /// Skips persistence until the word has been added to the database (Id == 0).
    /// </summary>
    private void SaveToDatabase()
    {
        if (Id == 0) return; // Not persisted yet (still being created)

        lock (_saveGate)
        {
            if (_saveInProgress) return; // Nested save triggered from within a save
            _saveInProgress = true;
        }

        try
        {
            using var db = new AppDbContext();
            var saved = db.Words.FirstOrDefault(w => w.Id == Id);
            if (saved == null) return;

            // Write through the EF change tracker instead of the CLR property
            // setters, so the assignments themselves cannot re-enter this method.
            db.Entry(saved).Property(nameof(Enabled)).CurrentValue = Enabled;
            db.Entry(saved).Property(nameof(Duration)).CurrentValue = Duration;
            db.Entry(saved).Property(nameof(Intensity)).CurrentValue = Intensity;
            db.Entry(saved).Property(nameof(TimerEnabled)).CurrentValue = TimerEnabled;
            db.Entry(saved).Property(nameof(TimerSeconds)).CurrentValue = TimerSeconds;
            db.SaveChanges();
        }
        catch (Exception ex)
        {
            System.Console.WriteLine($"[DEBUG_LOG] Error auto-saving word {Id}: {ex.Message}");
        }
        finally
        {
            lock (_saveGate)
            {
                _saveInProgress = false;
            }
        }
    }
}