namespace ScreenShotX.Core;

/// <summary>
/// Commands that were accepted and wait for their turn (spec 04 §4.7): what a command line or a
/// delay asks for while a capture is open is done when that has closed. After <c>quit</c> nothing
/// more is accepted, so whoever asks next knows that it has to start the app anew.
/// </summary>
public sealed class PendingCommands
{
    private readonly Queue<Command> _waiting = new();

    /// <summary>True once the app is leaving.</summary>
    public bool Closed { get; private set; }

    public bool Any => _waiting.Count > 0;

    /// <summary>Takes a command. False when the app is leaving: the command will not be performed.</summary>
    public bool Add(Command command)
    {
        if (Closed) return false;
        Closed = command is QuitCommand;
        _waiting.Enqueue(command);
        return true;
    }

    /// <summary>The app is leaving, whoever told it to.</summary>
    public void Close() => Closed = true;

    /// <summary>The command whose turn it is, or null. Only an app that is leaving does not wait for the capture.</summary>
    public Command? Next(bool captureOpen) => Any && (Closed || !captureOpen) ? _waiting.Dequeue() : null;
}
