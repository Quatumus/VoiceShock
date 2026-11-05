namespace VoiceShock.Models;

/// <summary>
/// The type of action a trigger word can initiate: an electric shock, a
/// vibration, or a sound (beep) on the enabled shockers.
/// </summary>
public enum ActionType
{
    Shock,
    Vibrate,
    Beep
}

/// <summary>
/// The warning action played when a word fires for the first time in a
/// listening session. <see cref="None"/> disables the warning, in which case
/// the main action fires immediately. The remaining values mirror
/// <see cref="ActionType"/> one-to-one: a warning is a full action with its
/// own duration and intensity, not a copy of the main action's.
/// </summary>
public enum WarningActionType
{
    None,
    Shock,
    Vibrate,
    Beep
}

/// <summary>
/// Maps a <see cref="WarningActionType"/> to the equivalent
/// <see cref="ActionType"/>; <see cref="WarningActionType.None"/> returns null
/// because it has no action to play.
/// </summary>
public static class WarningActionTypeExtensions
{
    public static ActionType? ToActionType(this WarningActionType warning)
    {
        return warning == WarningActionType.None ? null : (ActionType)(warning - 1);
    }
}