using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;
using Avalonia.Threading;
using VoiceShock.Models;
using VoiceShock.Views;

namespace VoiceShock.Services;

/// <summary>
/// Shows a single top-center toast for every trigger event. One
/// notification carries the whole story: which word(s) matched, which
/// action the match triggered (shock / vibrate / beep), the configured
/// duration and intensity, and the OpenShock activation result.
/// Different action types use different accent colors: shock is pink,
/// vibrate is yellow, beep is green; a failed activation keeps the
/// action's color but swaps the header icon to a warning mark and
/// explains itself in the footer.
///
/// Safe to call from any thread (the transcription pipeline and the word
/// timer run off the UI thread); all window work is marshaled to the UI
/// thread. A new show while the toast is visible (or fading out) refreshes
/// the text, fades the card back in and restarts the hide timer.
/// </summary>
public static class ToastService
{
    private static readonly TimeSpan VisibleDuration = TimeSpan.FromSeconds(3.5);
    private const double TopOffset = 48d;

    // Accent color per action type. These are plain Colors, not brushes:
    // ShowActivation is first called from a background thread (the
    // transcription pipeline), and constructing an Avalonia SolidColorBrush
    // off the UI thread throws in the type initializer. The brushes are
    // created on the UI thread inside ShowInSlot instead.
    private static readonly Color ShockAccentColor = Color.Parse("#E14A6D");
    private static readonly Color VibrateAccentColor = Color.Parse("#F59E0B");
    private static readonly Color BeepAccentColor = Color.Parse("#22C55E");

    private static Slot? _slot;

    /// <summary>
    /// When false, <see cref="ShowActivation"/> returns immediately and no
    /// toast is shown. Bound to the "Notifications" toggle in the control
    /// panel; defaults to enabled.
    /// </summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>
    /// Shows (or refreshes) the top-center toast for a trigger event.
    /// </summary>
    /// <param name="action">The action the match triggered; picks the accent color.</param>
    /// <param name="triggerWords">The word(s) that matched; all of them are shown.</param>
    /// <param name="durationMs">The trigger word's configured duration in milliseconds.</param>
    /// <param name="intensity">The trigger word's configured intensity (0-100).</param>
    /// <param name="activatedCount">How many shockers the OpenShock API confirmed as activated.</param>
    /// <param name="totalCount">How many enabled shockers the activation was attempted on.</param>
    /// <param name="errorDetail">The first error from the API, when any shocker failed.</param>
    /// <param name="context">Optional extra footer context, e.g. "Unspoken for 60s" for timer triggers.</param>
    /// <param name="isWarning">True when the event is a word's configured warning
    /// action rather than its main action; the header reads WARNING (the accent
    /// color still belongs to the warning action itself).</param>
    public static void ShowActivation(
        ActionType action,
        IEnumerable<string> triggerWords,
        int durationMs,
        int intensity,
        int activatedCount,
        int totalCount,
        string? errorDetail = null,
        string? context = null,
        bool isWarning = false)
    {
        if (!Enabled || triggerWords is null)
        {
            return;
        }

        var text = string.Join("  •  ", triggerWords.Distinct(StringComparer.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        (string title, string icon, Color accentColor) = action switch
        {
            ActionType.Vibrate => ("VIBRATE", "∿", VibrateAccentColor),
            ActionType.Beep => ("BEEP", "♪", BeepAccentColor),
            _ => ("SHOCK", "⚡", ShockAccentColor),
        };

        // A warning event announces itself with the WARNING title and a
        // warning mark, but keeps the warning action's own accent color.
        if (isWarning)
        {
            title = "WARNING";
            icon = "⚠";
        }

        // A failed activation keeps the action's color but signals the failure
        // with the exclamation icon and an explanatory footer.
        if (activatedCount <= 0 && totalCount > 0)
        {
            icon = "!";
        }

        string result;
        if (totalCount <= 0)
        {
            result = "No shockers enabled";
        }
        else if (activatedCount <= 0)
        {
            result = errorDetail is null ? "Activation failed" : $"Activation failed — {errorDetail}";
        }
        else if (activatedCount < totalCount)
        {
            result = errorDetail is null
                ? $"{activatedCount} of {totalCount} shockers activated"
                : $"{activatedCount} of {totalCount} shockers activated — {errorDetail}";
        }
        else
        {
            result = totalCount == 1 ? "1 shocker activated" : $"{totalCount} shockers activated";
        }

        var footer = $"{durationMs}ms • {intensity}% • {result}";
        if (!string.IsNullOrWhiteSpace(context))
        {
            footer += $"  ·  {context}";
        }

        Dispatcher.UIThread.Post(() => ShowInSlot(title, icon, accentColor, text, footer));
    }

    private static void ShowInSlot(string title, string icon, Color accentColor, string mainText, string footerText)
    {
        var slot = GetSlot();
        var window = slot.Window;
        var accent = new SolidColorBrush(accentColor);

        // Ensure the toast never steals keyboard focus from the window the
        // user is working in. Best-effort on X11/XWayland (no-op elsewhere):
        // the XID is valid as soon as the window has been constructed, and
        // re-setting the properties on each show is harmless.
        if (OperatingSystem.IsLinux())
        {
            X11Interop.MarkNonActivating(window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero);
        }

        window.UpdateHeader(title, icon, accent);
        window.UpdateText(mainText, footerText);

        slot.IsActive = true;

        // A new show while the toast is visible (or fading out) cancels the
        // pending hide and fades the card back in.
        slot.HideTimer?.Stop();

        // Re-assert topmost and skip-taskbar on every show. On X11 both
        // states live in the _NET_WM_STATE window property, and the window
        // manager clears it when the window is hidden and mapped again, so
        // from the second show on the toast would appear behind other
        // windows and reappear in the task bar. Toggling makes Avalonia
        // re-write the atoms (setting the same value alone is a no-op
        // because the managed property value does not change). While the
        // window is visible the topmost toggle also re-raises the toast if
        // something has come in front of it.
        window.Topmost = false;
        window.Topmost = true;
        window.ShowInTaskbar = true;
        window.ShowInTaskbar = false;

        if (!window.IsVisible)
        {
            window.Show();
        }

        window.FadeTo(1.0, TimeSpan.FromMilliseconds(180));

        var hideTimer = new DispatcherTimer
        {
            Interval = VisibleDuration
        };
        slot.HideTimer = hideTimer;
        hideTimer.Tick += (_, _) =>
        {
            // Always stop this timer: timers orphaned by a newer show must
            // not keep ticking (or fade the toast out) forever.
            hideTimer.Stop();

            // Only the most recent show's timer may fade the toast out;
            // superseded timers just retire quietly.
            if (slot.HideTimer != hideTimer)
            {
                return;
            }

            slot.HideTimer = null;
            FadeOutAndHide(slot);
        };
        hideTimer.Start();
    }

    private static void FadeOutAndHide(Slot slot)
    {
        if (!slot.Window.IsVisible)
        {
            slot.IsActive = false;
            return;
        }

        slot.Window.FadeTo(0.0, TimeSpan.FromMilliseconds(260), onCompleted: () =>
        {
            if (slot.Window.IsVisible)
            {
                slot.Window.Hide();
            }

            slot.IsActive = false;
        });
    }

    private static Slot GetSlot()
    {
        if (_slot is null)
        {
            var window = new ToastWindow
            {
                TopOffset = TopOffset
            };
            _slot = new Slot { Window = window };
        }

        return _slot;
    }

    private sealed class Slot
    {
        public required ToastWindow Window { get; init; }
        public DispatcherTimer? HideTimer { get; set; }
        public bool IsActive { get; set; }
    }
}