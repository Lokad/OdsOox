namespace Lokad.OdsOox;

/// <summary>How conversion handles a readable input stream that cannot seek.</summary>
public enum NonSeekableInputHandling
{
    /// <summary>Reject the stream before reading or reserving conversion storage.</summary>
    Reject,
    /// <summary>
    /// Buffer the input in conversion-owned memory admitted by the borrowed budget.
    /// The buffer remains charged through conversion and cleanup. Seekable input is not buffered.
    /// </summary>
    Buffer
}
