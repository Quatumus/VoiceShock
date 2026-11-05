using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Data.Core;
using Avalonia.Data.Core.Plugins;
using System.Linq;
using Avalonia.Markup.Xaml;
using Microsoft.EntityFrameworkCore;
using VoiceShock.Data;
using VoiceShock.ViewModels;
using VoiceShock.Views;

namespace VoiceShock;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        InitializeDatabase();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Avoid duplicate validations from both Avalonia and the CommunityToolkit. 
            // More info: https://docs.avaloniaui.net/docs/guides/development-guides/data-validation#manage-validationplugins
            DisableAvaloniaDataAnnotationValidation();
            desktop.MainWindow = new MainWindow
            {
                DataContext = new MainWindowViewModel(),
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void InitializeDatabase()
    {
        using (var db = new AppDbContext())
        {
            try
            {
                // Check if Settings table exists by trying to access it
                db.Settings.Any();
            }
            catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 1)
            {
                // Table doesn't exist, recreate database
                db.Database.EnsureDeleted();
                db.Database.EnsureCreated();
            }
            catch
            {
                // General ensuring it's created
                db.Database.EnsureCreated();
            }
        }

        // Additive migration: databases created before the word-timer and
        // word-action features are missing the new Words columns. Add them
        // without dropping existing data.
        using (var db = new AppDbContext())
        {
            var columns = db.Database
                .SqlQueryRaw<string>("SELECT name FROM pragma_table_info('Words')")
                .AsEnumerable()
                .Select(c => c?.ToLowerInvariant())
                .ToHashSet();

            if (columns.Count > 0)
            {
                if (!columns.Contains("timerenabled"))
                {
                    db.Database.ExecuteSqlRaw("ALTER TABLE Words ADD COLUMN TimerEnabled INTEGER NOT NULL DEFAULT 0");
                }

                if (!columns.Contains("timerseconds"))
                {
                    db.Database.ExecuteSqlRaw("ALTER TABLE Words ADD COLUMN TimerSeconds INTEGER NOT NULL DEFAULT 60");
                }

                if (!columns.Contains("action"))
                {
                    // 0 = Shock, matching the default of every pre-existing word.
                    db.Database.ExecuteSqlRaw("ALTER TABLE Words ADD COLUMN Action INTEGER NOT NULL DEFAULT 0");
                }

                if (!columns.Contains("warningaction"))
                {
                    // 0 = None (warning disabled), matching the old always-shock behavior.
                    db.Database.ExecuteSqlRaw("ALTER TABLE Words ADD COLUMN WarningAction INTEGER NOT NULL DEFAULT 0");
                }

                if (!columns.Contains("warningduration"))
                {
                    db.Database.ExecuteSqlRaw("ALTER TABLE Words ADD COLUMN WarningDuration INTEGER NOT NULL DEFAULT 1000");
                }

                if (!columns.Contains("warningintensity"))
                {
                    db.Database.ExecuteSqlRaw("ALTER TABLE Words ADD COLUMN WarningIntensity INTEGER NOT NULL DEFAULT 50");
                }

                if (!columns.Contains("warningcooldownseconds"))
                {
                    db.Database.ExecuteSqlRaw("ALTER TABLE Words ADD COLUMN WarningCooldownSeconds INTEGER NOT NULL DEFAULT 10");
                }
            }
        }
    }

    private void DisableAvaloniaDataAnnotationValidation()
    {
        // Get an array of plugins to remove
        var dataValidationPluginsToRemove =
            BindingPlugins.DataValidators.OfType<DataAnnotationsValidationPlugin>().ToArray();

        // remove each entry found
        foreach (var plugin in dataValidationPluginsToRemove)
        {
            BindingPlugins.DataValidators.Remove(plugin);
        }
    }
}