using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.Input;
using VoiceShock.ViewModels;

namespace VoiceShock.Views;

public partial class MainWindow : Window
{
    private bool _allowClose;
    private TrayIcon? _trayIcon;

    public MainWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
    }

    /// <summary>
    /// Closing the window always hides it to the system tray instead of
    /// exiting, so transcription (and the rest of the app) keeps running in
    /// the background. The tray icon offers "Show VoiceShock" to restore the
    /// window, start/stop transcription, and "Exit" to quit for real.
    /// </summary>
    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        Hide();
        EnsureTrayIcon();
    }

    private void EnsureTrayIcon()
    {
        if (_trayIcon != null)
        {
            return;
        }

        var icon = new WindowIcon(new Bitmap(
            AssetLoader.Open(new Uri("avares://VoiceShock/Assets/logo.ico"))));

        var menu = new NativeMenu();
        menu.Items.Add(new NativeMenuItem
        {
            Header = "Show VoiceShock",
            Command = new RelayCommand(ShowFromTray)
        });
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(new NativeMenuItem
        {
            Header = "Start Transcription",
            Command = new RelayCommand(StartTranscriptionFromTray)
        });
        menu.Items.Add(new NativeMenuItem
        {
            Header = "Stop Transcription",
            Command = new RelayCommand(StopTranscriptionFromTray)
        });
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(new NativeMenuItem
        {
            Header = "Exit",
            Command = new RelayCommand(ExitFromTray)
        });

        _trayIcon = new TrayIcon
        {
            Icon = icon,
            ToolTipText = "VoiceShock",
            Menu = menu
        };

        TrayIcon.SetIcons(Application.Current!, new TrayIcons { _trayIcon });
    }

    private void RemoveTrayIcon()
    {
        if (_trayIcon == null)
        {
            return;
        }

        TrayIcon.SetIcons(Application.Current!, new TrayIcons());
        _trayIcon = null;
    }

    private void ShowFromTray()
    {
        Show();
        Activate();
        WindowState = WindowState.Normal;
        RemoveTrayIcon();
    }

    private void StartTranscriptionFromTray()
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.StartTranscription();
        }
    }

    private void StopTranscriptionFromTray()
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.StopTranscription();
        }
    }

    private void ExitFromTray()
    {
        _allowClose = true;

        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.StopTranscription();
        }

        Close();
    }
}