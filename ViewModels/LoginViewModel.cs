using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiceShock.Data;
using VoiceShock.Models;

namespace VoiceShock.ViewModels;

public partial class LoginViewModel : ViewModelBase
{
    [ObservableProperty]
    private string? _token;

    [ObservableProperty]
    private bool _useCustomApi;

    [ObservableProperty]
    private string? _customApiAddress;

    [ObservableProperty]
    private string? _statusMessage;

    public LoginViewModel()
    {
        LoadApiSettings();
    }

    private void LoadApiSettings()
    {
        try
        {
            using var db = new AppDbContext();
            var apiSetting = db.Settings.FirstOrDefault(s => s.Key == OpenShockClient.ApiBaseUrlSettingKey);
            if (apiSetting != null && !string.IsNullOrWhiteSpace(apiSetting.Value))
            {
                UseCustomApi = true;
                CustomApiAddress = apiSetting.Value;
            }
        }
        catch
        {
            // Settings unavailable; fall back to the default API address.
        }
    }

    [RelayCommand]
    private async Task LoginAsync()
    {
        if (string.IsNullOrWhiteSpace(Token))
        {
            StatusMessage = "Please enter a token.";
            return;
        }

        string? apiBaseUrl = null;
        if (UseCustomApi)
        {
            if (!OpenShockClient.TryNormalizeApiBaseUrl(CustomApiAddress, out var normalized))
            {
                StatusMessage = "Please enter a valid API address (e.g. https://my-server.example.com).";
                return;
            }

            apiBaseUrl = normalized;
        }

        StatusMessage = "Verifying token...";

        try
        {
            OpenShockClient.Initialize(Token, apiBaseUrl);

            var response = await OpenShockClient.ApiClient.GetSelf();

            if (response.IsT0)
            {
                StatusMessage = "Token verified. Login successful.";

                // Save token to database
                using (var db = new AppDbContext())
                {
                    var tokenSetting = db.Settings.FirstOrDefault(s => s.Key == "OpenShockToken");
                    if (tokenSetting == null)
                    {
                        db.Settings.Add(new Setting { Key = "OpenShockToken", Value = Token });
                    }
                    else
                    {
                        tokenSetting.Value = Token;
                    }

                    var apiSetting = db.Settings.FirstOrDefault(s => s.Key == OpenShockClient.ApiBaseUrlSettingKey);
                    if (apiBaseUrl != null)
                    {
                        if (apiSetting == null)
                        {
                            db.Settings.Add(new Setting { Key = OpenShockClient.ApiBaseUrlSettingKey, Value = apiBaseUrl });
                        }
                        else
                        {
                            apiSetting.Value = apiBaseUrl;
                        }
                    }
                    else if (apiSetting != null)
                    {
                        // Switched back to the default address; drop the stored custom one.
                        db.Settings.Remove(apiSetting);
                    }

                    await db.SaveChangesAsync();
                }

                // Notify UI to update navigation and switch view
                if (App.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop &&
                    desktop.MainWindow?.DataContext is MainWindowViewModel mwvm)
                {
                    mwvm.IsLoggedIn = true;
                    mwvm.NavigateToAccount();
                }
            }
            else
            {
                StatusMessage = "Token verification failed (403/401). Please check your token.";
            }
        }
        catch (System.Exception ex)
        {
            StatusMessage = $"Error: {ex.Message}";
        }
    }
}