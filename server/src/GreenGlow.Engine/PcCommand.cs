// STRPCCMD (Start PC Command). The IBM i has no 5250 command for it: it writes a screen whose
// row 1 holds a nondisplay field, already modified (MDT on), that begins with a fixed signature,
// X'80' X'FC' "PCO " X'83' X'80' X'A1' X'80' in EBCDIC, then a flag ('a' when the program
// doesn't wait for the PC command to end), then the command (123 characters to V7R1, 1023 from
// V7R2, so the field is 1034 long). The same screen carries "PC program not active" text lower
// down, which only an emulator that doesn't recognise the field shows. The IBM i then reads the
// modified fields; ACS answers with Enter, sending the field back as it was written.
//
// Other PC Organizer requests carry the same header with another function code after X'83' X'80'
// (X'82' at the end of a program that used the PC, probably ENDPCO) and no command. They are
// answered the same way, with Enter and the field as written, and nothing runs (decided
// 2 December 2026, without a capture of ACS answering one).
//
// Checked against a capture of ACS on V7R2 or later. The search below doesn't depend on the
// field: it also finds the signature when only an attribute comes before it, as tn5250j reads it.

namespace GreenGlow.Engine;

/// <summary>A PC command the IBM i asked the display to run.</summary>
/// <param name="Command">The command as the program gave it, trimmed.</param>
/// <param name="Wait">Whether the program waits for the command to end (PAUSE does not affect it).</param>
public sealed record PcCommandRequest(string Command, bool Wait);

/// <summary>Another PC Organizer request, by its function code; nothing runs for it.</summary>
public sealed record PcOrganizerRequest(int Function);

public static class PcCommands
{
    /// <summary>The bytes STRPCCMD writes before the flag and the command.</summary>
    public static readonly byte[] Signature = [0x80, 0xfc, 0xd7, 0xc3, 0xd6, 0x40, 0x83, 0x80, 0xa1, 0x80];

    /// <summary>The header every PC Organizer request's field carries: X'FC' "PCO " X'83' X'80', then its function code.</summary>
    public static readonly byte[] Header = [0xfc, 0xd7, 0xc3, 0xd6, 0x40, 0x83, 0x80];

    /// <summary>STRPCCMD's function code.</summary>
    public const byte StartCommand = 0xa1;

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

    /// <summary>
    /// A PC Organizer request other than STRPCCMD on the screen, when this host record wrote one;
    /// in both the record and the screen, as for Find.
    /// </summary>
    public static PcOrganizerRequest? FindOther(ReadOnlySpan<byte> record, ReadOnlySpan<byte> buffer)
    {
        var inRecord = record.IndexOf(Header);
        if (inRecord < 0 || inRecord + Header.Length >= record.Length) return null;
        var at = buffer.IndexOf(Header);
        if (at < 0 || at + Header.Length >= buffer.Length) return null;
        var function = buffer[at + Header.Length];
        return function == StartCommand ? null : new PcOrganizerRequest(function);
    }
}
