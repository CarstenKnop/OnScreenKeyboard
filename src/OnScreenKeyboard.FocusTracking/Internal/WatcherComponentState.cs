namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>The life cycle of one background part of the watcher (touch input or UI Automation).</summary>
internal enum WatcherComponentState
{
    /// <summary>Not started yet, or ended.</summary>
    Stopped,

    /// <summary>The thread runs but has not finished setting up.</summary>
    Starting,

    /// <summary>Set up and delivering input.</summary>
    Running,

    /// <summary>Setting up failed; the thread idles until it is stopped.</summary>
    Failed,
}
