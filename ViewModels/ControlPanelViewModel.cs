using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenShock.SDK.CSharp;
using OpenShock.SDK.CSharp.Models;
using Silk.NET.SDL;
using Whisper.net;
using Whisper.net.Ggml;
using VoiceShock.Data;
using VoiceShock.Models;
using VoiceShock.Services;

namespace VoiceShock.ViewModels;

public partial class ControlPanelViewModel : ViewModelBase
{
    [ObservableProperty]
    private string _placeholderText = "Control Panel";

    [ObservableProperty]
    private string _transcriptionText = string.Empty;

    [ObservableProperty]
    private bool _isTranscribing;

    [ObservableProperty]
    private ObservableCollection<MicrophoneDevice> _devices = new();

    [ObservableProperty]
    private MicrophoneDevice? _selectedDevice;

    [ObservableProperty]
    private ObservableCollection<string> _languages = new();

    [ObservableProperty]
    private string? _selectedLanguage;

    [ObservableProperty]
    private bool _showLanguageSelection;

    [ObservableProperty]
    private ObservableCollection<string> _gpuOptions = new();

    [ObservableProperty]
    private string? _selectedGpuOption;

    [ObservableProperty]
    private ObservableCollection<GpuDevice> _gpuDevices = new();

    [ObservableProperty]
    private GpuDevice? _selectedGpuDevice;

    [ObservableProperty]
    private bool _showGpuDeviceSelection;

    [ObservableProperty]
    private bool _notificationsEnabled = true;

    partial void OnNotificationsEnabledChanged(bool value)
    {
        ToastService.Enabled = value;

        using var db = new Data.AppDbContext();
        var setting = db.Settings.FirstOrDefault(s => s.Key == "NotificationsEnabled");
        if (setting == null)
        {
            db.Settings.Add(new Setting { Key = "NotificationsEnabled", Value = value.ToString() });
        }
        else
        {
            setting.Value = value.ToString();
        }
        db.SaveChanges();
    }

    private void LoadNotificationsSetting()
    {
        using var db = new Data.AppDbContext();
        var setting = db.Settings.FirstOrDefault(s => s.Key == "NotificationsEnabled");
        if (setting != null && bool.TryParse(setting.Value, out var enabled))
        {
            NotificationsEnabled = enabled;
        }
        ToastService.Enabled = NotificationsEnabled;
    }

    partial void OnSelectedDeviceChanged(MicrophoneDevice? value)
    {
        if (value == null) return;
        
        using var db = new Data.AppDbContext();
        var setting = db.Settings.FirstOrDefault(s => s.Key == "SelectedMicrophone");
        if (setting == null)
        {
            db.Settings.Add(new Setting { Key = "SelectedMicrophone", Value = value.Name });
        }
        else
        {
            setting.Value = value.Name;
        }
        db.SaveChanges();
    }

    partial void OnSelectedLanguageChanged(string? value)
    {
        if (value == null) return;
        
        using var db = new Data.AppDbContext();
        var setting = db.Settings.FirstOrDefault(s => s.Key == "SelectedLanguage");
        if (setting == null)
        {
            db.Settings.Add(new Setting { Key = "SelectedLanguage", Value = value });
        }
        else
        {
            setting.Value = value;
        }
        db.SaveChanges();
    }

    partial void OnSelectedModelChanged(WhisperModelOption? value)
    {
        if (value == null) return;
        
        // Show language selection only for multilingual models
        ShowLanguageSelection = !value.Type.ToString().Contains("En");
        
        // Save selected model to database
        using var db = new Data.AppDbContext();
        var setting = db.Settings.FirstOrDefault(s => s.Key == "SelectedModel");
        if (setting == null)
        {
            db.Settings.Add(new Setting { Key = "SelectedModel", Value = value.Name });
        }
        else
        {
            setting.Value = value.Name;
        }
        db.SaveChanges();
    }

    partial void OnSelectedGpuOptionChanged(string? value)
    {
        if (value == null) return;
        
        // Show GPU device selection only when GPU acceleration is chosen
        ShowGpuDeviceSelection = value == "Vulkan (GPU)";
        
        using var db = new Data.AppDbContext();
        var setting = db.Settings.FirstOrDefault(s => s.Key == "SelectedGpuOption");
        if (setting == null)
        {
            db.Settings.Add(new Setting { Key = "SelectedGpuOption", Value = value });
        }
        else
        {
            setting.Value = value;
        }
        db.SaveChanges();
    }

    partial void OnSelectedGpuDeviceChanged(GpuDevice? value)
    {
        if (value == null) return;
        
        using var db = new Data.AppDbContext();
        var setting = db.Settings.FirstOrDefault(s => s.Key == "SelectedGpuDevice");
        if (setting == null)
        {
            db.Settings.Add(new Setting { Key = "SelectedGpuDevice", Value = value.Name });
        }
        else
        {
            setting.Value = value.Name;
        }
        db.SaveChanges();
    }

    private Sdl? _sdl;
    private uint _audioDevice;
    private AudioCallback _audioCallbackDelegate;
    
    private WhisperProcessor? _processor;
    private WhisperFactory? _factory;
    private MemoryStream? _waveStream;

    // --- Word timer: triggers the shockers when a word has gone unspoken for its set duration ---
    private System.Threading.Timer? _wordTimer;
    private readonly object _wordTimerLock = new object();
    private readonly Dictionary<int, WordTimerState> _wordTimerStates = new Dictionary<int, WordTimerState>();
    private DateTime _listeningStartedAtUtc;

    private class WordTimerState
    {
        public DateTime? LastSpokenAtUtc;
        public DateTime? LastTriggeredAtUtc;

        /// <summary>
        /// When the warning countdown last (re)started for this word. Null
        /// until the first warning fires; every trigger while the countdown
        /// is running restarts it, and once it elapses the next trigger
        /// fires the warning again.
        /// </summary>
        public DateTime? WarningAtUtc;
    }

    /// <summary>
    /// The action a single word fires on one trigger: either its configured
    /// warning action (first trigger, or the previous warning countdown has
    /// elapsed) or its main action (warning countdown still running, or no
    /// warning configured). Each carries the duration and
    /// intensity that action is configured with, so a warning uses its own
    /// values rather than the main action's.
    /// </summary>
    private readonly struct WordTriggerDecision
    {
        public WordTriggerDecision(ActionType action, int durationMs, int intensity, bool isWarning)
        {
            Action = action;
            DurationMs = durationMs;
            Intensity = intensity;
            IsWarning = isWarning;
        }

        public ActionType Action { get; }
        public int DurationMs { get; }
        public int Intensity { get; }
        public bool IsWarning { get; }
    }

    [ObservableProperty]
    private ObservableCollection<WhisperModelOption> _models = new();

    [ObservableProperty]
    private WhisperModelOption? _selectedModel;

    public unsafe ControlPanelViewModel()
    {
        _sdl = Sdl.GetApi();
        _sdl.Init(Sdl.InitAudio);
        _audioCallbackDelegate = AudioCallbackInternal;
        LoadDevices();
        
        // Load saved microphone selection after devices are loaded
        LoadSavedMicrophoneSelection();
        
        // Initialize language options
        InitializeLanguages();
        LoadSavedLanguageSelection();
        
        // Initialize GPU options
        InitializeGpuOptions();
        LoadSavedGpuSelection();
        
        // Initialize GPU devices
        InitializeGpuDevices();
        LoadSavedGpuDeviceSelection();

        // Load notification preference
        LoadNotificationsSetting();

        BuildModels();
        RefreshInstalledModels();
        
        // Load saved model selection
        LoadSavedModelSelection();
        
        SelectedModel = Models.FirstOrDefault(m => m.IsInstalled) ?? Models.FirstOrDefault();
    }

    private void InitializeLanguages()
    {
        Languages = new ObservableCollection<string>(new[]
        {
            "auto", "en", "es", "fr", "de", "it", "pt", "ru", "ja", "ko", "zh", "ar", "hi", "th", "vi", "nl", "sv", "da", "no", "fi"
        });
    }

    private void InitializeGpuOptions()
    {
        GpuOptions = new ObservableCollection<string>(new[]
        {
            "CPU", "Vulkan (GPU)"
        });
    }

    private void LoadSavedGpuSelection()
    {
        using (var db = new Data.AppDbContext())
        {
            var savedGpu = db.Settings.FirstOrDefault(s => s.Key == "SelectedGpuOption");
            if (savedGpu != null)
            {
                var gpuOption = GpuOptions.FirstOrDefault(g => g == savedGpu.Value);
                if (gpuOption != null)
                {
                    SelectedGpuOption = gpuOption;
                    System.Console.WriteLine($"[DEBUG_LOG] Loaded saved GPU option: {gpuOption}");
                    return;
                }
                else
                {
                    System.Console.WriteLine($"[DEBUG_LOG] Saved GPU option '{savedGpu.Value}' not found in available options");
                }
            }
            else
            {
                System.Console.WriteLine("[DEBUG_LOG] No saved GPU option found in database");
            }
        }
        
        // Fallback: select CPU
        SelectedGpuOption = GpuOptions.FirstOrDefault();
        System.Console.WriteLine($"[DEBUG_LOG] Using default GPU option: {SelectedGpuOption}");
    }

    private void InitializeGpuDevices()
    {
        GpuDevices.Clear();

        // Add CPU option
        GpuDevices.Add(new GpuDevice
        {
            Name = "CPU",
            Type = "CPU",
            Vendor = "Generic",
            MemoryMB = 0,
            IsAvailable = true
        });

        // Enumerate real Vulkan devices
        var vulkanDevices = Services.VulkanDeviceEnumerator.EnumerateDevices();
        if (vulkanDevices.Count == 0)
        {
            System.Console.WriteLine("[DEBUG_LOG] No Vulkan devices detected - only CPU processing is available");
            GpuDevices.Add(new GpuDevice
            {
                Name = "Vulkan GPU (none found)",
                Type = "Vulkan",
                Vendor = "Unknown",
                MemoryMB = 0,
                IsAvailable = false
            });
            return;
        }

        foreach (var device in vulkanDevices)
        {
            System.Console.WriteLine($"[DEBUG_LOG] Vulkan device {device.Index}: {device.Name} ({device.Type}, {device.Vendor}, {device.MemoryMB}MB)");
            GpuDevices.Add(new GpuDevice
            {
                Name = device.Name,
                Type = device.Type,
                Vendor = device.Vendor,
                MemoryMB = device.MemoryMB,
                Index = device.Index,
                IsAvailable = true
            });
        }
    }

    private void LoadSavedGpuDeviceSelection()
    {
        using (var db = new Data.AppDbContext())
        {
            var savedGpuDevice = db.Settings.FirstOrDefault(s => s.Key == "SelectedGpuDevice");
            if (savedGpuDevice != null)
            {
                var device = GpuDevices.FirstOrDefault(g => g.Name == savedGpuDevice.Value);
                if (device != null)
                {
                    SelectedGpuDevice = device;
                    System.Console.WriteLine($"[DEBUG_LOG] Loaded saved GPU device: {device.Name}");
                    return;
                }
                else
                {
                    System.Console.WriteLine($"[DEBUG_LOG] Saved GPU device '{savedGpuDevice.Value}' not found in available devices");
                }
            }
            else
            {
                System.Console.WriteLine("[DEBUG_LOG] No saved GPU device found in database");
            }
        }
        
        // Fallback: select CPU
        SelectedGpuDevice = GpuDevices.FirstOrDefault();
        System.Console.WriteLine($"[DEBUG_LOG] Using default GPU device: {SelectedGpuDevice?.Name}");
    }

    private void LoadSavedLanguageSelection()
    {
        using (var db = new Data.AppDbContext())
        {
            var savedLang = db.Settings.FirstOrDefault(s => s.Key == "SelectedLanguage");
            if (savedLang != null)
            {
                var language = Languages.FirstOrDefault(l => l == savedLang.Value);
                if (language != null)
                {
                    SelectedLanguage = language;
                    System.Console.WriteLine($"[DEBUG_LOG] Loaded saved language: {language}");
                    return;
                }
                else
                {
                    System.Console.WriteLine($"[DEBUG_LOG] Saved language '{savedLang.Value}' not found in available languages");
                }
            }
            else
            {
                System.Console.WriteLine("[DEBUG_LOG] No saved language found in database");
            }
        }
        
        // Fallback: select auto-detection
        SelectedLanguage = Languages.FirstOrDefault();
        System.Console.WriteLine($"[DEBUG_LOG] Using default language: {SelectedLanguage}");
    }

    private void LoadSavedModelSelection()
    {
        using (var db = new Data.AppDbContext())
        {
            var savedModel = db.Settings.FirstOrDefault(s => s.Key == "SelectedModel");
            if (savedModel != null)
            {
                var model = Models.FirstOrDefault(m => m.Name == savedModel.Value);
                if (model != null)
                {
                    SelectedModel = model;
                    System.Console.WriteLine($"[DEBUG_LOG] Loaded saved model: {model.Name}");
                    return;
                }
                else
                {
                    System.Console.WriteLine($"[DEBUG_LOG] Saved model '{savedModel.Value}' not found in available models");
                }
            }
            else
            {
                System.Console.WriteLine("[DEBUG_LOG] No saved model found in database");
            }
        }
    }

    private void LoadSavedMicrophoneSelection()
    {
        using (var db = new Data.AppDbContext())
        {
            var savedMic = db.Settings.FirstOrDefault(s => s.Key == "SelectedMicrophone");
            if (savedMic != null)
            {
                var device = Devices.FirstOrDefault(d => d.Name == savedMic.Value);
                if (device != null)
                {
                    SelectedDevice = device;
                    System.Console.WriteLine($"[DEBUG_LOG] Loaded saved microphone: {device.Name}");
                    return;
                }
                else
                {
                    System.Console.WriteLine($"[DEBUG_LOG] Saved microphone '{savedMic.Value}' not found in available devices");
                }
            }
            else
            {
                System.Console.WriteLine("[DEBUG_LOG] No saved microphone found in database");
            }
        }
        
        // Fallback: select first available device if no saved selection or saved device not found
        if (Devices.Any())
        {
            SelectedDevice = Devices.FirstOrDefault();
            System.Console.WriteLine($"[DEBUG_LOG] Using default microphone: {SelectedDevice?.Name}");
        }
    }

    private void BuildModels()
    {
        Models = new ObservableCollection<WhisperModelOption>(new[]
        {
            new WhisperModelOption(GgmlType.Base, "Base (Multilingual)", "ggml-base.bin"),
            new WhisperModelOption(GgmlType.BaseEn, "Base (English Only)", "ggml-base-en.bin"),
            new WhisperModelOption(GgmlType.Small, "Small (Multilingual)", "ggml-small.bin"),
            new WhisperModelOption(GgmlType.SmallEn, "Small (English Only)", "ggml-small-en.bin"),
        });
    }

    private void RefreshInstalledModels()
    {
        foreach (var m in Models)
        {
            m.IsInstalled = File.Exists(m.FileName);
        }
        // reassign to trigger UI updates if needed
        Models = new ObservableCollection<WhisperModelOption>(Models);
    }

    [RelayCommand]
    private void RefreshModels()
    {
        RefreshInstalledModels();
    }

    [RelayCommand]
    private void DeleteSelectedModel()
    {
        if (SelectedModel == null) return;
        try
        {
            if (File.Exists(SelectedModel.FileName))
            {
                File.Delete(SelectedModel.FileName);
            }
        }
        catch (Exception ex)
        {
            System.Console.WriteLine($"[DEBUG_LOG] Failed to delete model {SelectedModel.FileName}: {ex.Message}");
        }
        finally
        {
            RefreshInstalledModels();
        }
    }

    private unsafe void LoadDevices()
    {
        Devices.Clear();
        if (_sdl == null) return;

        int count = _sdl.GetNumAudioDevices(1); // 1 for capture
        for (int i = 0; i < count; i++)
        {
            byte* namePtr = _sdl.GetAudioDeviceName(i, 1);
            string name = Marshal.PtrToStringAnsi((IntPtr)namePtr) ?? $"Device {i}";
            Devices.Add(new MicrophoneDevice { Name = name, DeviceNumber = i });
        }
        // Don't set SelectedDevice here - let LoadSavedMicrophoneSelection handle it
    }

    [RelayCommand]
    private async Task ToggleTranscriptionAsync()
    {
        if (IsTranscribing)
        {
            await StopTranscriptionAsync();
        }
        else
        {
            await StartTranscriptionAsync();
        }
    }

    /// <summary>
    /// Starts a transcription session. Used by the tray menu, which may
    /// trigger it while the control panel page was never opened.
    /// </summary>
    public Task StartTranscription()
    {
        return StartTranscriptionAsync();
    }

    private async Task StartTranscriptionAsync()
    {
        if (SelectedDevice == null || _sdl == null) return;
        if (SelectedModel == null)
        {
            BuildModels();
            RefreshInstalledModels();
            SelectedModel = Models.FirstOrDefault();
        }

        try
        {
            string modelPath = SelectedModel!.FileName;
            if (!File.Exists(modelPath))
            {
                TranscriptionText = $"Downloading model: {SelectedModel.Name}...";
                using var httpClient = new HttpClient();
                var downloader = new WhisperGgmlDownloader(httpClient);
                using var modelStream = await downloader.GetGgmlModelAsync(SelectedModel.Type);
                using var fileWriter = File.OpenWrite(modelPath);
                await modelStream.CopyToAsync(fileWriter);
                RefreshInstalledModels();
            }

            _factory?.Dispose();

            var factoryOptions = new WhisperFactoryOptions();
            if (SelectedGpuOption == "Vulkan (GPU)")
            {
                factoryOptions.UseGpu = true;
                factoryOptions.GpuDevice = SelectedGpuDevice?.Index >= 0 ? SelectedGpuDevice!.Index : 0;
                System.Console.WriteLine($"[DEBUG_LOG] Using Vulkan GPU '{SelectedGpuDevice?.Name}' (device index {factoryOptions.GpuDevice})");
            }
            else
            {
                factoryOptions.UseGpu = false;
                System.Console.WriteLine("[DEBUG_LOG] Using CPU processing");
            }
            _factory = WhisperFactory.FromPath(modelPath, factoryOptions);

            try
            {
                System.Console.WriteLine("[DEBUG_LOG] Loaded runtime info: " + WhisperFactory.GetRuntimeInfo());
            }
            catch (Exception ex)
            {
                System.Console.WriteLine($"[DEBUG_LOG] Failed to get runtime info: {ex.Message}");
            }

            _processor?.Dispose();
            
            // Determine language based on model type and selection
            string language = SelectedModel.Type.ToString().Contains("En") ? "en" : (SelectedLanguage ?? "auto");
            
            _processor = _factory.CreateBuilder()
                .WithLanguage(language)
                .Build();

            _waveStream = new MemoryStream();

            OpenAudioDeviceInternal();

            if (_audioDevice == 0)
            {
                unsafe
                {
                    string error = Marshal.PtrToStringAnsi((IntPtr)_sdl.GetError()) ?? "Unknown SDL error";
                    TranscriptionText = $"Error opening audio device: {error}";
                }
                return;
            }

            _sdl.PauseAudioDevice(_audioDevice, 0); // 0 means unpause
            System.Console.WriteLine("[DEBUG_LOG] Audio device unpaused.");
            IsTranscribing = true;
            TranscriptionText = "Listening...\n";

            // Start tracking words on timers for this listening session
            ResetWordTimers();
            _wordTimer?.Dispose();
            _wordTimer = new System.Threading.Timer(WordTimerTick, null, 1000, 1000);
            System.Console.WriteLine("[DEBUG_LOG] Word timer started (checks every 1s)");
        }
        catch (Exception ex)
        {
            TranscriptionText = $"Error: {ex.Message}";
        }
    }

    private unsafe void OpenAudioDeviceInternal()
    {
        if (_sdl == null || SelectedDevice == null) return;

        AudioSpec desired = new AudioSpec
        {
            Freq = 16000,
            Format = Sdl.AudioS16Sys,
            Channels = 1,
            Samples = 4096,
            Callback = PfnAudioCallback.From(_audioCallbackDelegate)
        };

        AudioSpec obtained;
        // Use NULL for device name to open the default device, 
        // as some systems might have issues with the exact name string returned by SDL.
        _audioDevice = _sdl.OpenAudioDevice(SelectedDevice.Name, 1, &desired, &obtained, 0);
        
        if (_audioDevice == 0)
        {
            System.Console.WriteLine($"[DEBUG_LOG] Failed to open {SelectedDevice.Name}, trying default device...");
            _audioDevice = _sdl.OpenAudioDevice((string?)null, 1, &desired, &obtained, 0);
        }

        System.Console.WriteLine($"[DEBUG_LOG] OpenAudioDevice returned ID: {_audioDevice}. Desired Freq: {desired.Freq}, Obtained Freq: {obtained.Freq}, Obtained Format: {obtained.Format}");
    }

    private unsafe void AudioCallbackInternal(void* userdata, byte* stream, int len)
    {
        if (_waveStream == null || !IsTranscribing) return;

        // [DEBUG_LOG] AudioCallbackInternal called with len: {len}
        System.Console.WriteLine($"[DEBUG_LOG] AudioCallbackInternal called with len: {len}");
        byte[] buffer = new byte[len];
        Marshal.Copy((IntPtr)stream, buffer, 0, len);
        
        lock (_waveStream)
        {
            _waveStream.Write(buffer, 0, len);

            if (_waveStream.Length > 64000)
            {
                var audioData = _waveStream.ToArray();
                _waveStream.SetLength(0);

                _ = ProcessAudioAsync(audioData);
            }
        }
    }

    private async Task ProcessAudioAsync(byte[] audioData)
    {
        // [DEBUG_LOG] ProcessAudioAsync started with {audioData.Length} bytes
        System.Console.WriteLine($"[DEBUG_LOG] ProcessAudioAsync started with {audioData.Length} bytes");
        
        // Convert S16 PCM to Float PCM (Whisper.net expects 16kHz Mono Float)
        float[] samples = new float[audioData.Length / 2];
        for (int i = 0; i < samples.Length; i++)
        {
            short sample = BitConverter.ToInt16(audioData, i * 2);
            samples[i] = sample / 32768.0f;
        }

        var text = "";
        try 
        {
            if (_processor != null)
            {
                // Whisper.net can process raw float samples directly
                await foreach (var result in _processor.ProcessAsync(samples))
                {
                    var resultText = result.Text;
                    if (resultText.Contains("[BLANK_AUDIO]"))
                    {
                        resultText = resultText.Replace("[BLANK_AUDIO]", "").Trim();
                    }

                    if (!string.IsNullOrWhiteSpace(resultText))
                    {
                        text += resultText + " ";
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                TranscriptionText += $"\n[Process Error: {ex.Message}]\n";
            });
            return;
        }

        if (!string.IsNullOrWhiteSpace(text))
        {
            // Check for word matches and activate shockers
            await CheckWordsAndActivateShockers(text);
            
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                TranscriptionText += text;
            });
        }
        else
        {
            // [DEBUG_LOG] ProcessAudioAsync: No text transcribed
            System.Console.WriteLine("[DEBUG_LOG] ProcessAudioAsync: No text transcribed");
        }
    }

    private async Task StopTranscriptionAsync()
    {
        if (_sdl != null && _audioDevice != 0)
        {
            _sdl.CloseAudioDevice(_audioDevice);
            _audioDevice = 0;
        }

        if (_processor != null)
        {
            await _processor.DisposeAsync();
            _processor = null;
        }

        lock (_waveStream ?? new object())
        {
            _waveStream?.Dispose();
            _waveStream = null;
        }

        IsTranscribing = false;
        StopWordTimer();
    }

    /// <summary>
    /// Decides what the given word fires on this trigger and advances its
    /// warning state:
    ///   - no warning action configured → the main action;
    ///   - warning configured, none pending → the warning action (with the
    ///     warning's own duration and intensity), and the countdown starts now;
    ///   - warning configured and still counting → the main action fires and
    ///     the countdown restarts from the beginning;
    ///   - warning configured and the countdown has elapsed → the warning
    ///     fires again and the countdown starts over.
    /// </summary>
    private WordTriggerDecision DecideWordAction(Word word, DateTime nowUtc)
    {
        if (word.WarningAction == WarningActionType.None)
        {
            return new WordTriggerDecision(word.Action, word.Duration, word.Intensity, false);
        }

        var state = GetOrCreateWordTimerState(word.Id);
        var cooldown = TimeSpan.FromSeconds(Math.Max(0, word.WarningCooldownSeconds));
        var warningAction = word.WarningAction.ToActionType() ?? word.Action;

        if (state.WarningAtUtc is { } warningAt)
        {
            if (nowUtc - warningAt <= cooldown)
            {
                // The word fired again while the warning countdown was still
                // running: the main action fires, and the countdown restarts
                // from the beginning so the warning only re-arms once the
                // word has stayed quiet for the whole cooldown.
                state.WarningAtUtc = nowUtc;
                return new WordTriggerDecision(word.Action, word.Duration, word.Intensity, false);
            }

            // The countdown elapsed without the word firing again: fire the
            // warning again and start a fresh countdown.
            state.WarningAtUtc = nowUtc;
            return new WordTriggerDecision(warningAction, word.WarningDuration, word.WarningIntensity, true);
        }

        // First trigger in this listening session: fire the warning with its
        // own settings and start the countdown.
        state.WarningAtUtc = nowUtc;
        return new WordTriggerDecision(warningAction, word.WarningDuration, word.WarningIntensity, true);
    }

    private async Task CheckWordsAndActivateShockers(string transcribedText)
    {
        try
        {
            // Load words from database
            using var db = new AppDbContext();
            var words = db.Words.ToList();
            
            if (!words.Any())
            {
                System.Console.WriteLine("[DEBUG_LOG] No words found in database for word detection");
                return;
            }

            // Check if any enabled word matches the transcribed text (case-insensitive)
            var transcribedTextLower = transcribedText.ToLower();
            var matchedWords = words.Where(w => w.Enabled && transcribedTextLower.Contains(w.Text.ToLower())).ToList();

            if (!matchedWords.Any())
            {
                System.Console.WriteLine($"[DEBUG_LOG] No word matches found in: '{transcribedText}'");
                return;
            }

            System.Console.WriteLine($"[DEBUG_LOG] Word matches found: {string.Join(", ", matchedWords.Select(w => w.Text))}");

            // One consistent timestamp for all state transitions in this transcription
            var now = DateTime.UtcNow;

            // Reset the timer for every matched word that has a timer enabled;
            // speaking a word also re-arms its warning for the next trigger
            foreach (var timedWord in matchedWords.Where(w => w.TimerEnabled))
            {
                ResetWordTimer(timedWord.Id, now);
                System.Console.WriteLine($"[DEBUG_LOG] Word '{timedWord.Text}' was spoken - its timer was reset");
            }

            // Load enabled shockers from database
            var enabledShockerIds = db.Settings
                .Where(s => s.Key.StartsWith("ShockerState_") && s.Value == "True")
                .Select(s => s.Key.Replace("ShockerState_", ""))
                .ToList();

            // Every matched word fires independently with its own action, duration,
            // intensity and warning state.
            foreach (var word in matchedWords)
            {
                var decision = DecideWordAction(word, now);
                var context = decision.IsWarning ? "Warning" : null;

                if (!enabledShockerIds.Any())
                {
                    System.Console.WriteLine(
                        $"[DEBUG_LOG] No enabled shockers found - {decision.Action} for '{word.Text}' shown in toast only");

                    // Still report the match in a toast (nothing to activate)
                    ToastService.ShowActivation(decision.Action, new[] { word.Text }, decision.DurationMs, decision.Intensity, 0, 0, null, context, decision.IsWarning);
                    continue;
                }

                System.Console.WriteLine(
                    $"[DEBUG_LOG] Word '{word.Text}' matched in text - firing {decision.Action} " +
                    $"({(decision.IsWarning ? "warning" : "main action")} on {enabledShockerIds.Count} shocker(s)) " +
                    $"- Duration: {decision.DurationMs}ms, Intensity: {decision.Intensity}");

                // Activate all enabled shockers with this word's action settings;
                // the single toast (word + action + duration + intensity + result)
                // is shown inside TriggerShockersAsync once the API outcome is known
                await TriggerShockersAsync(new[] { word.Text }, decision.Action, decision.DurationMs, decision.Intensity, enabledShockerIds, context, decision.IsWarning);
            }
        }
        catch (Exception ex)
        {
            System.Console.WriteLine($"[DEBUG_LOG] Error in CheckWordsAndActivateShockers: {ex.Message}");
        }
    }

    /// <summary>
    /// Result of a single OpenShock activation attempt.
    /// </summary>
    private readonly record struct ShockerActivation(bool Success, string? Error);

    /// <summary>
    /// Activates a single shocker via the OpenShock API and reports the actual
    /// API outcome (success or the specific error that was returned) instead
    /// of logging it to the console only.
    /// </summary>
    private async Task<ShockerActivation> ActivateShockerAsync(string shockerId, ActionType action, int duration, int intensity, string triggerWord)
    {
        try
        {
            // Map the word's action to the OpenShock control type (the SDK
            // names the sound type "Sound", which plays as a beep)
            var controlType = action switch
            {
                ActionType.Vibrate => ControlType.Vibrate,
                ActionType.Beep => ControlType.Sound,
                _ => ControlType.Shock
            };

            // Create control request to activate the shocker
            var controlRequest = new ControlRequest
            {
                CustomName = $"VoiceShock Activation - {action} - Triggered by: {triggerWord}",
                Shocks = new []
                {
                    new Control
                    {
                        Id = Guid.Parse(shockerId),
                        Type = controlType,
                        Duration = (ushort)duration, // Cast int to ushort
                        Intensity = (byte)intensity // Cast int to byte
                    }
                }
            };

            var response = await OpenShockClient.ApiClient.ControlShocker(controlRequest);

            return response.Match(
                _ => new ShockerActivation(true, null),
                _ => new ShockerActivation(false, "Shocker not found or no access"),
                _ => new ShockerActivation(false, "Shocker is paused"),
                _ => new ShockerActivation(false, "No permission for this shocker"),
                _ => new ShockerActivation(false, "OpenShock token invalid or expired"));
        }
        catch (Exception ex)
        {
            System.Console.WriteLine($"[DEBUG_LOG] Exception activating shocker {shockerId}: {ex.Message}");
            return new ShockerActivation(false, ex.Message);
        }
    }

    /// <summary>
    /// Activates every given shocker with the trigger word's settings and shows a
    /// single toast reporting the whole event: the matched word(s), the action
    /// type, the configured duration and intensity, and the overall OpenShock
    /// API outcome (how many shockers activated, plus the first error when
    /// anything failed). Safe to call from any thread: ToastService marshals
    /// the window work to the UI thread.
    /// </summary>
    private async Task TriggerShockersAsync(IEnumerable<string> triggerWords, ActionType action, int duration, int intensity,
        IReadOnlyCollection<string> shockerIds, string? context = null, bool isWarning = false)
    {
        var triggerWord = triggerWords.First();

        var activatedCount = 0;
        string? firstError = null;

        foreach (var shockerId in shockerIds)
        {
            var result = await ActivateShockerAsync(shockerId, action, duration, intensity, triggerWord);

            if (result.Success)
            {
                activatedCount++;
                System.Console.WriteLine($"[DEBUG_LOG] Successfully activated shocker {shockerId} - {action} - Triggered by: {triggerWord} - Duration: {duration}ms, Intensity: {intensity}");
            }
            else
            {
                System.Console.WriteLine($"[DEBUG_LOG] Error activating shocker {shockerId} - Triggered by: {triggerWord}: {result.Error}");
                firstError ??= result.Error;
            }
        }

        System.Console.WriteLine(
            $"[DEBUG_LOG] Activation summary for '{triggerWord}': {activatedCount} of {shockerIds.Count} shockers activated ({action})"
            + (firstError is null ? string.Empty : $", first error: {firstError}"));

        ToastService.ShowActivation(action, triggerWords, duration, intensity, activatedCount, shockerIds.Count, firstError, context, isWarning);
    }

    /// <summary>
    /// Resets all word-timer state and (re)starts the baseline for the listening session.
    /// </summary>
    private void ResetWordTimers()
    {
        lock (_wordTimerLock)
        {
            _wordTimerStates.Clear();
            _listeningStartedAtUtc = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Returns the timer state for the given word, creating it if it doesn't exist yet.
    /// </summary>
    private WordTimerState GetOrCreateWordTimerState(int wordId)
    {
        lock (_wordTimerLock)
        {
            if (!_wordTimerStates.ContainsKey(wordId))
            {
                _wordTimerStates[wordId] = new WordTimerState();
            }
            return _wordTimerStates[wordId];
        }
    }

    /// <summary>
    /// Records that the given word was just spoken, clearing its "triggered" flag so the
    /// timer can re-arm for the next period of silence, and re-arming its warning so the
    /// next trigger warns again instead of escalating straight to the main action.
    /// </summary>
    private void ResetWordTimer(int wordId, DateTime spokenAtUtc)
    {
        var state = GetOrCreateWordTimerState(wordId);
        state.LastSpokenAtUtc = spokenAtUtc;
        state.LastTriggeredAtUtc = null;
        state.WarningAtUtc = null;
    }

    /// <summary>
    /// Runs on a background timer thread once per second while transcribing.
    /// For each enabled word that has a timer enabled, triggers the shockers when the
    /// word has gone unspoken for longer than its configured duration. The trigger re-arms
    /// after each firing so a word that stays unspoken keeps triggering on every period.
    /// </summary>
    private void WordTimerTick(object? state)
    {
        if (!IsTranscribing) return;

        try
        {
            using var db = new AppDbContext();
            var timedWords = db.Words.Where(w => w.Enabled && w.TimerEnabled).ToList();
            if (!timedWords.Any()) return;

            var enabledShockerIds = db.Settings
                .Where(s => s.Key.StartsWith("ShockerState_") && s.Value == "True")
                .Select(s => s.Key.Replace("ShockerState_", ""))
                .ToList();

            if (!enabledShockerIds.Any()) return;

            var now = DateTime.UtcNow;

            foreach (var word in timedWords)
            {
                var timerState = GetOrCreateWordTimerState(word.Id);

                // The reference point is the most recent of: when the word was last spoken
                // (session start if never), or when the timer last triggered.
                var reference = timerState.LastSpokenAtUtc ?? _listeningStartedAtUtc;
                if (timerState.LastTriggeredAtUtc.HasValue && timerState.LastTriggeredAtUtc.Value > reference)
                {
                    reference = timerState.LastTriggeredAtUtc.Value;
                }

                var secondsSince = (now - reference).TotalSeconds;
                if (secondsSince >= word.TimerSeconds)
                {
                    // Timed words run through the same warning state machine as
                    // spoken ones: first firing warns (if a warning is set), a
                    // firing before the warning cooldown ends escalates to the
                    // main action, and the warning re-arms afterward.
                    var decision = DecideWordAction(word, now);
                    var context = $"Unspoken for {secondsSince:F0}s";

                    System.Console.WriteLine(
                        $"[DEBUG_LOG] Word '{word.Text}' not spoken for {secondsSince:F0}s (limit {word.TimerSeconds}s) "
                        + $"- firing {decision.Action} ({(decision.IsWarning ? "warning" : "main action")})");

                    _ = TriggerShockersAsync(new[] { word.Text }, decision.Action, decision.DurationMs, decision.Intensity, enabledShockerIds,
                        decision.IsWarning ? $"Warning - {context}" : context, decision.IsWarning);

                    // Re-arm: the word keeps triggering on every period while it stays unspoken.
                    // Speaking it again (ResetWordTimer) clears this and restarts the countdown.
                    timerState.LastTriggeredAtUtc = now;
                }
            }
        }
        catch (Exception ex)
        {
            System.Console.WriteLine($"[DEBUG_LOG] Error in WordTimerTick: {ex.Message}");
        }
    }

    /// <summary>
    /// Stops transcription synchronously. Used when the app is exiting while
    /// the main window is hidden in the tray.
    /// </summary>
    public void StopTranscription()
    {
        StopTranscriptionSync();
    }

    private void StopTranscriptionSync()
    {
        if (_sdl != null && _audioDevice != 0)
        {
            _sdl.CloseAudioDevice(_audioDevice);
            _audioDevice = 0;
        }

        // Try to dispose asynchronously but wait for it to complete
        if (_processor != null)
        {
            try
            {
                _processor.DisposeAsync().AsTask().Wait();
            }
            catch (Exception ex)
            {
                System.Console.WriteLine($"[DEBUG_LOG] Error disposing processor: {ex.Message}");
            }
            _processor = null;
        }

        lock (_waveStream ?? new object())
        {
            _waveStream?.Dispose();
            _waveStream = null;
        }

        IsTranscribing = false;
        StopWordTimer();
    }

    private void StopWordTimer()
    {
        _wordTimer?.Dispose();
        _wordTimer = null;
    }

    protected override void OnDispose()
    {
        StopTranscriptionSync();
        _sdl?.Quit();
        base.OnDispose();
    }
}
