// What DEBUG_CONNECTION shows in the session owner's browser log: what the engine skipped or
// couldn't handle in a host record, with the bytes, and the hidden (nondisplay) text a screen
// carries outside its input fields, so a screen that misbehaves can be worked out without a
// capture. Only host data is shown, never what the client sends, never a Restore Screen record,
// which can carry what was typed into nondisplay fields, and never the contents of an input
// field, where a password is typed.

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

    /// <summary>
    /// The hidden text on a screen, outside its input fields: each run of nondisplay characters
    /// that isn't blank, by row and column, then where the nondisplay input fields are (never
    /// their contents). Null when the screen has neither. Read it as the host wrote the screen,
    /// before typed-ahead keys go into it.
    /// </summary>
    public static string? HiddenText(ScreenSnapshot screen)
    {
        var size = screen.Buffer.Length;
        var inField = new bool[size];
        foreach (var field in screen.Fields)
        {
            var start = (field.Row - 1) * screen.Columns + field.Column - 1;
            for (var i = Math.Max(0, start); i < Math.Min(size, start + field.Length); i++) inField[i] = true;
        }
        var parts = new List<string>();
        var run = new System.Text.StringBuilder();
        var runStart = -1;
        void Flush()
        {
            var text = run.ToString();
            var lead = text.Length - text.TrimStart().Length;
            if (text.Trim().Length > 0)
            {
                var at = runStart + lead;
                parts.Add($"{at / screen.Columns + 1},{at % screen.Columns + 1} \"{text.Trim()}\"");
            }
            run.Clear();
            runStart = -1;
        }
        for (var i = 0; i < size; i++)
        {
            var b = screen.Buffer[i];
            var hidden = !inField[i] && !Display.IsAttribute(b) && Display.IsNondisplay(screen.Attributes[i]);
            // A run ends at a row's end, so each is placed by its own row and column.
            if (!hidden || i % screen.Columns == 0) Flush();
            if (!hidden) continue;
            if (runStart < 0) runStart = i;
            run.Append(b < 0x40 ? ' ' : Ebcdic.ToChar(b));
        }
        Flush();
        foreach (var field in screen.Fields.Where(f => Display.IsNondisplay(f.Attribute)))
            parts.Add($"{field.Row},{field.Column} a hidden input field, {field.Length} long (not shown)");
        return parts.Count == 0 ? null : string.Join(" · ", parts);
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
