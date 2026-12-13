namespace Ufuq.Core.Meetings;

public enum AutoDndTransitionKind
{
    None,
    Enable,
    Disable,
}

public sealed record AutoDndTransition(AutoDndTransitionKind Kind, MeetingEvent? Meeting = null);

/// <summary>
/// Pure meeting-driven Do Not Disturb state machine matching macOS AutoDNDTracker 1:1.
/// Only turns DND off when a meeting ends if this tracker turned it on.
/// </summary>
public sealed class AutoDndTracker
{
    private string? _activeMeetingId;

    public bool IsManagedActive => _activeMeetingId is not null;

    public AutoDndTransition Update(bool enabled, MeetingEvent? ongoingMeeting, bool requireVideoLink = true)
    {
        var qualifies = enabled
            && ongoingMeeting is not null
            && (!requireVideoLink || !string.IsNullOrWhiteSpace(ongoingMeeting.JoinUrl));

        if (qualifies && ongoingMeeting is not null)
        {
            if (_activeMeetingId is null)
            {
                _activeMeetingId = ongoingMeeting.Id;
                return new AutoDndTransition(AutoDndTransitionKind.Enable, ongoingMeeting);
            }
            _activeMeetingId = ongoingMeeting.Id;
            return new AutoDndTransition(AutoDndTransitionKind.None);
        }

        if (_activeMeetingId is not null)
        {
            _activeMeetingId = null;
            return new AutoDndTransition(AutoDndTransitionKind.Disable);
        }

        return new AutoDndTransition(AutoDndTransitionKind.None);
    }

    public void Reset() => _activeMeetingId = null;
}
