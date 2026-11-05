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
    private ActionType _action = ActionType.Shock;
    private WarningActionType _warningAction = WarningActionType.None;
    private int _warningDuration = 1000;
    private int _warningIntensity = 50;
    private int _warningCooldownSeconds = 10;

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

    /// <summary>
    /// The main action the word triggers when it fires: a shock, a vibration,
    /// or a sound (beep) on the enabled shockers.
    /// </summary>
    public ActionType Action
    {
        get => _action;
        set
        {
            if (SetProperty(ref _action, value))
            {
                SaveToDatabase();
            }
        }
    }

    /// <summary>
    /// The warning action played when the word fires for the first time in a
    /// listening session; <see cref="WarningActionType.None"/> disables the
    /// warning so the main action fires immediately. The warning has its own
    /// <see cref="WarningDuration"/>, <see cref="WarningIntensity"/> and
    /// <see cref="WarningCooldownSeconds"/> and does not reuse the main
    /// action's duration and intensity.
    /// </summary>
    public WarningActionType WarningAction
    {
        get => _warningAction;
        set
        {
            if (SetProperty(ref _warningAction, value))
            {
                OnPropertyChanged(nameof(WarningActive));
                SaveToDatabase();
            }
        }
    }

    /// <summary>
    /// The duration (in milliseconds) of the warning action.
    /// </summary>
    public int WarningDuration
    {
        get => _warningDuration;
        set
        {
            if (SetProperty(ref _warningDuration, value))
            {
                SaveToDatabase();
            }
        }
    }

    /// <summary>
    /// The intensity (0-100) of the warning action.
    /// </summary>
    public int WarningIntensity
    {
        get => _warningIntensity;
        set
        {
            if (SetProperty(ref _warningIntensity, value))
            {
                SaveToDatabase();
            }
        }
    }

    /// <summary>
    /// How long (in seconds) the warning countdown runs after a warning fires.
    /// Each trigger while it is running fires the main action and restarts the
    /// countdown; once it has elapsed, the next trigger fires the warning again.
    /// </summary>
    public int WarningCooldownSeconds
    {
        get => _warningCooldownSeconds;
        set
        {
            if (SetProperty(ref _warningCooldownSeconds, value))
            {
                SaveToDatabase();
            }
        }
    }

    /// <summary>
    /// True when a warning action is configured (anything other than
    /// <see cref="WarningActionType.None"/>).
    /// </summary>
    public bool WarningActive => _warningAction != WarningActionType.None;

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
            db.Entry(saved).Property(nameof(Action)).CurrentValue = Action;
            db.Entry(saved).Property(nameof(WarningAction)).CurrentValue = WarningAction;
            db.Entry(saved).Property(nameof(WarningDuration)).CurrentValue = WarningDuration;
            db.Entry(saved).Property(nameof(WarningIntensity)).CurrentValue = WarningIntensity;
            db.Entry(saved).Property(nameof(WarningCooldownSeconds)).CurrentValue = WarningCooldownSeconds;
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