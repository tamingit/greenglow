// STRPCCMD (Start PC Command). The IBM i has no 5250 command for it: it writes a screen that
// begins with a fixed signature, X'80' X'FC' "PCO " X'83' X'80' X'A1' X'80' in EBCDIC, then a
// flag ('a' when the program doesn't wait for the PC command to end), then the command (123
// characters to V7R1, 1023 from V7R2). It then waits for the display to answer with Enter,
// which ACS and tn5250j send once they have started the command.
//
// Not yet checked against a capture from a real IBM i. The layout here follows tn5250j's
// behaviour; the browser looks for a web address anywhere in the command, so an extra byte
// before the flag would not stop it from working.

namespace GreenGlow.Engine;

/// <summary>A PC command the IBM i asked the display to run.</summary>
/// <param name="Command">The command as the program gave it, trimmed.</param>
/// <param name="Wait">Whether the program waits for the command to end (PAUSE does not affect it).</param>
public sealed record PcCommandRequest(string Command, bool Wait);

public static class PcCommands
{
    /// <summary>The bytes STRPCCMD writes before the flag and the command.</summary>
    public static readonly byte[] Signature = [0x80, 0xfc, 0xd7, 0xc3, 0xd6, 0x40, 0x83, 0x80, 0xa1, 0x80];

    /// <summary>The longest PCCMD parameter (V7R2 and later).</summary>
    public const int MaxLength = 1023;

    /// <summary>The flag for a program that doesn't wait: EBCDIC 'a'.</summary>
    public const byte NoWait = 0x81;

    /// <summary>
    /// The PC command on the screen, when this host record wrote one. `record` is the record's
    /// data and `buffer` the screen after it was applied: the signature must be in both, so a
    /// later record that leaves the screen as it was doesn't run the command again.
    /// </summary>
    public static PcCommandRequest? Find(ReadOnlySpan<byte> record, ReadOnlySpan<byte> buffer)
    {
        if (record.IndexOf(Signature) < 0) return null;
        var at = buffer.IndexOf(Signature);
        if (at < 0) return null;
        var flag = at + Signature.Length;
        // A null or an attribute before the flag is skipped, in case the layout differs.
        while (flag < buffer.Length && buffer[flag] < 0x40) flag++;
        if (flag >= buffer.Length) return null;
        var start = flag + 1;
        var end = Math.Min(buffer.Length, start + MaxLength);
        var text = new char[end - start];
        for (var i = start; i < end; i++) text[i - start] = buffer[i] < 0x40 ? ' ' : Ebcdic.ToChar(buffer[i]);
        return new PcCommandRequest(new string(text).Trim(), buffer[flag] != NoWait);
    }
}
