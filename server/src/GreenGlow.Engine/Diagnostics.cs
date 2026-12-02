// What DEBUG_CONNECTION shows in the session owner's browser log: what the engine skipped or
// couldn't handle in a host record, with the bytes, so a screen that misbehaves can be worked
// out without a capture. Only host data is shown, never what the client sends, and never a
// Restore Screen record, which can carry what was typed into nondisplay fields.

namespace GreenGlow.Engine;

public static class Diagnostics
{
    /// <summary>EBCDIC "PCO", which STRPCCMD's screen carries (PcCommand.cs).</summary>
    private static readonly byte[] PcoMarker = [0xd7, 0xc3, 0xd6];

    /// <summary>The most bytes shown of one record.</summary>
    public const int MaxBytes = 160;

    /// <summary>Debug events for one host record and what applying it did.</summary>
    public static IEnumerable<ConnectionEvent.Debug> Explain(HostRecord record, ApplyResult applied, bool pcCommandFound)
    {
        foreach (var note in applied.Ignored) yield return new ConnectionEvent.Debug(note);
        var restore = record.Opcode == Opcode.RestoreScreen;
        var trouble = applied.Events.Any(e => e is ScreenEvent.Unsupported or ScreenEvent.DataStreamError);
        if (trouble)
            yield return new ConnectionEvent.Debug(restore
                ? $"{Describe(record)}: not shown, as it carries a saved screen"
                : $"{Describe(record)}: {Dump(record.Data, 0, MaxBytes)}");
        if (pcCommandFound || restore) yield break;
        var at = record.Data.AsSpan().IndexOf(PcoMarker);
        if (at >= 0)
        {
            var from = Math.Max(0, at - 16);
            yield return new ConnectionEvent.Debug(
                $"A screen like STRPCCMD's that wasn't recognised: \"PCO\" at byte {at} of {Describe(record)}, from byte {from}: " +
                Dump(record.Data, from, MaxBytes));
        }
    }

    private static string Describe(HostRecord record) =>
        $"{OpcodeName(record.Opcode)} record (opcode 0x{record.Opcode:x2}, flags 0x{record.Flags:x2}, {record.Data.Length} bytes)";

    private static string OpcodeName(int opcode) => opcode switch
    {
        Opcode.NoOperation => "No-operation",
        Opcode.Invite => "Invite",
        Opcode.OutputOnly => "Output-only",
        Opcode.PutGet => "Put/Get",
        Opcode.SaveScreen => "Save Screen",
        Opcode.RestoreScreen => "Restore Screen",
        Opcode.ReadImmediate => "Read Immediate",
        Opcode.ReadScreen => "Read Screen",
        Opcode.CancelInvite => "Cancel Invite",
        Opcode.MessageLightOn => "Message light on",
        Opcode.MessageLightOff => "Message light off",
        _ => "Unknown",
    };

    /// <summary>Up to `max` bytes from `from`, as hex in groups of four, then as EBCDIC text ('.' for the rest).</summary>
    public static string Dump(byte[] data, int from, int max)
    {
        var end = Math.Min(data.Length, from + max);
        var hex = new System.Text.StringBuilder();
        var text = new System.Text.StringBuilder();
        for (var i = from; i < end; i++)
        {
            if (i > from && (i - from) % 4 == 0) hex.Append(' ');
            hex.Append(data[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
            var c = data[i] < 0x40 ? '.' : Ebcdic.ToChar(data[i]);
            text.Append(char.IsControl(c) ? '.' : c);
        }
        var more = end < data.Length ? $" … ({data.Length - end} more bytes)" : "";
        return $"{hex}{more} | {text}";
    }
}
