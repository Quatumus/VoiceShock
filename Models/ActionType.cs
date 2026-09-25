namespace VoiceShock.Models;

/// <summary>
/// The type of action a trigger word can initiate. Only
/// <see cref="Shock"/> is implemented so far; the remaining values are
/// reserved for future shocker actions.
/// </summary>
public enum ActionType
{
    Shock,
    Vibrate,
    Beep
}