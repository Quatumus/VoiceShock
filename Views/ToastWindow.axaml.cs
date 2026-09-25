using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace VoiceShock.Views;

/// <summary>
/// Borderless, topmost, non-activating toast window that fades in at the top
/// center of the primary screen. Owned by <see cref="Services.ToastService"/>
/// (one reusable instance per toast slot).
/// </summary>
public partial class ToastWindow : Window
{
    /// <summary>
    /// Distance from the top edge of the primary screen, in logical pixels.
    /// Set by <see cref="Services.ToastService"/> to stack the two toasts.
    /// </summary>
    public double TopOffset { get; set; } = 48d;

    private DispatcherTimer? _fadeTimer;
    private double _fadeFrom;
    private double _fadeTo;
    private int _fadeStep;
    private int _fadeTotalSteps;
    private Action? _fadeCompleted;

    public ToastWindow()
    {
        InitializeComponent();

        // Make the window background fully transparent so only the rounded card
        // (and its drop shadow) is visible. Set in code because the XAML
        // attribute cannot construct the IReadOnlyList<WindowTransparencyLevel>
        // value. When the desktop compositor does not support transparency the
        // dark fallback color is painted instead, so the square window frame is
        // never visible as a white or black box.
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        TransparencyBackgroundFallback = new SolidColorBrush(Color.Parse("#1B1D1E"));

        Opened += (_, _) => RepositionTopCenter();
    }

    /// <summary>
    /// Sets the header (icon glyph, title text and accent color used for the
    /// icon, title and card border) without touching the body text.
    /// </summary>
    public void UpdateHeader(string title, string icon, IBrush accent)
    {
        HeaderIcon.Text = icon;
        HeaderIcon.Foreground = accent;
        HeaderTitle.Text = title;
        HeaderTitle.Foreground = accent;
        CardRoot.BorderBrush = accent;
    }

    /// <summary>
    /// Updates the toast body text and re-centers the card (the card height
    /// can change when long words wrap). The footer is expected to arrive
    /// fully formatted.
    /// </summary>
    public void UpdateText(string mainText, string footerText)
    {
        MatchedWordText.Text = mainText;
        FooterText.Text = footerText;
        RepositionTopCenter();
    }

    /// <summary>
    /// Centers the card horizontally and pins it near the top of the primary
    /// screen. All calculations are done in physical pixels, matching the
    /// units of <see cref="Window.Position"/> and
    /// <see cref="Avalonia.Controls.Screen.Bounds"/>.
    /// </summary>
    public void RepositionTopCenter()
    {
        if (DesktopScaling <= 0)
        {
            return;
        }

        var screen = Screens.Primary;
        if (screen is null)
        {
            return;
        }

        // Make sure Bounds reflect the current content before measuring.
        UpdateLayout();

        var x = screen.Bounds.X + (screen.Bounds.Width - Bounds.Width * DesktopScaling) / 2d;
        var y = screen.Bounds.Y + TopOffset * DesktopScaling;
        Position = new PixelPoint((int)x, (int)y);
    }

    /// <summary>
    /// Smoothly ramps the card opacity from its current value to
    /// <paramref name="target"/> over <paramref name="duration"/>.
    /// Starting a new fade cancels any fade that is still running.
    /// </summary>
    public void FadeTo(double target, TimeSpan duration, Action? onCompleted = null)
    {
        _fadeTimer?.Stop();

        _fadeFrom = CardRoot.Opacity;
        _fadeTo = target;
        _fadeStep = 0;
        _fadeTotalSteps = Math.Max(1, (int)(duration.TotalMilliseconds / 30d));
        _fadeCompleted = onCompleted;

        _fadeTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(30)
        };
        _fadeTimer.Tick += OnFadeTick;
        _fadeTimer.Start();

        // Run the first step immediately so the fade starts on this frame.
        OnFadeTick(null, EventArgs.Empty);
    }

    private void OnFadeTick(object? sender, EventArgs e)
    {
        _fadeStep++;
        var t = (double)_fadeStep / _fadeTotalSteps;

        if (t >= 1.0)
        {
            CardRoot.Opacity = _fadeTo;
            _fadeTimer?.Stop();
            _fadeTimer = null;

            var completed = _fadeCompleted;
            _fadeCompleted = null;
            completed?.Invoke();
            return;
        }

        // Smoothstep easing: slow start and end, fast middle.
        var eased = t * t * (3d - 2d * t);
        CardRoot.Opacity = _fadeFrom + (_fadeTo - _fadeFrom) * eased;
    }
}