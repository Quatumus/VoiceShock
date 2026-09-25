using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VoiceShock.Data;

namespace VoiceShock.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    [ObservableProperty]
    private ViewModelBase _currentPage;

    [ObservableProperty]
    private bool _isLoggedIn;

    [ObservableProperty]
    private string _currentPageName = "Login";

    [ObservableProperty]
    private bool _isNavPaneOpen = true;

    private ControlPanelViewModel? _controlPanelViewModel;

    private void ShowPage(ViewModelBase page, string name)
    {
        CurrentPage = page;
        CurrentPageName = name;
    }

    public MainWindowViewModel()
    {
        _currentPage = new LoginViewModel();
        // Fire and forget, but it's okay for startup logic that updates the UI
        _ = CheckLoginStatusAsync();
    }

    private async Task CheckLoginStatusAsync()
    {
        using var db = new AppDbContext();
        var tokenSetting = db.Settings.FirstOrDefault(s => s.Key == "OpenShockToken");
        var apiSetting = db.Settings.FirstOrDefault(s => s.Key == OpenShockClient.ApiBaseUrlSettingKey);

        if (tokenSetting != null && !string.IsNullOrWhiteSpace(tokenSetting.Value))
        {
            OpenShockClient.Initialize(tokenSetting.Value, apiSetting?.Value);
            var response = await OpenShockClient.ApiClient.GetSelf();
            if (response.IsT0)
            {
                IsLoggedIn = true;
                ShowPage(new AccountViewModel(), "Account");
            }
            else
            {
                // Invalid token, remove it
                db.Settings.Remove(tokenSetting);
                await db.SaveChangesAsync();
                IsLoggedIn = false;
                ShowPage(new LoginViewModel(), "Login");
            }
        }
        else
        {
            IsLoggedIn = false;
            ShowPage(new LoginViewModel(), "Login");
        }
    }

    [RelayCommand]
    public void NavigateToControlPanel()
    {
        if (_controlPanelViewModel == null)
        {
            _controlPanelViewModel = new ControlPanelViewModel();
        }
        ShowPage(_controlPanelViewModel, "Control Panel");
    }

    [RelayCommand]
    public void NavigateToWords()
    {
        ShowPage(new WordManagementViewModel(), "Words");
    }

    [RelayCommand]
    public void NavigateToLogin()
    {
        if (IsLoggedIn)
        {
            ShowPage(new AccountViewModel(), "Account");
        }
        else
        {
            ShowPage(new LoginViewModel(), "Login");
        }
    }

    [RelayCommand]
    public void NavigateToAccount()
    {
        ShowPage(new AccountViewModel(), "Account");
    }

    [RelayCommand]
    public void NavigateToShockers()
    {
        ShowPage(new ShockersViewModel(), "Shockers");
    }

    protected override void OnDispose()
    {
        _controlPanelViewModel?.Dispose();
        base.OnDispose();
    }
}