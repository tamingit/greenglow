using GreenGlow.Engine;
using static GreenGlow.Engine.Tests.H;

namespace GreenGlow.Engine.Tests;

public class PcCommandTests
{
    private const int EnterAid = 0xf1;

    /// <summary>The screen STRPCCMD writes: nondisplay attribute, signature, flag, command.</summary>
    private static byte[] PcScreen(string command, byte flag = PcCommands.NoWait) =>
        B(CLEAR, Wtd(0, 0x08, Sba(1, 1), 0x27, PcCommands.Signature, flag, Text(command)));

    private static byte[] FieldScreen() => B(CLEAR, Wtd(0, 0x08, Sba(2, 1), Sf(0x4000, 0x20, 5)), READ_MDT);

    [Fact(DisplayName = "STRPCCMD: reports the command, answers Enter as a protocol reply and shows no screen")]
    public void AnswersEnter()
    {
        var connection = SignOnConnection();
        PressAll(connection, Fn("Enter"));
        var result = connection.Receive(HostRecord(3, B(PcScreen("start https://example.com/page?a=1"), READ_MDT)));

        Assert.Contains(new ConnectionEvent.PcCommand("start https://example.com/page?a=1", false), result.Events);
        Assert.DoesNotContain("screen", Types(result));
        var send = Assert.Single(result.Send);
        Assert.Equal(OutboundKind.Protocol, send.Kind);
        var reply = SentRecord(send.Bytes);
        Assert.Equal(Opcode.PutGet, reply.Opcode);
        Assert.Equal(EnterAid, reply.Data[2]);
        Assert.Equal(3, reply.Data.Length);
        Assert.Null(connection.Screen.PendingRead);
    }

    /// <summary>
    /// STRPCCMD's screen as a real IBM i writes it: a nondisplay field at row 1 column 2,
    /// already modified, 1034 long, holding the signature, flag and command (the rest nulls,
    /// laid with RA), and the text an emulator that doesn't recognise it shows on rows 16 to 18.
    /// </summary>
    private static byte[] RealPcScreen(string command) =>
        B(CLEAR, Wtd(0, 0x28,
            Sba(1, 1), Sf(0x4820, 0x27, 1034),
            Sba(16, 18), 0x20, Text("PC program not active (placeholder)"),
            Sba(1, 1), 0x27, PcCommands.Signature, PcCommands.NoWait, Text(command),
            0x02, 13, 75, 0x00),
          READ_MDT);

    [Fact(DisplayName = "STRPCCMD: answers a real IBM i's screen as ACS does, sending the hidden field back")]
    public void AnswersTheRealLayout()
    {
        var connection = SignOnConnection();
        PressAll(connection, Fn("Enter"));
        const string command = "start chrome.exe \"https://example.com/report?a=1\"";
        var result = connection.Receive(HostRecord(3, RealPcScreen(command)));

        Assert.Contains(new ConnectionEvent.PcCommand(command, false), result.Events);
        Assert.DoesNotContain("screen", Types(result));
        var send = Assert.Single(result.Send);
        Assert.Equal(OutboundKind.Protocol, send.Kind);
        // The cursor, Enter, then the field from row 1 column 2 as written, trailing nulls dropped.
        Assert.Equal(
            B(1, 2, EnterAid, Sba(1, 2), PcCommands.Signature, PcCommands.NoWait, Text(command)),
            SentRecord(send.Bytes).Data);
    }

    [Fact(DisplayName = "PC Organizer: another request (X'82', at a program's end) is answered with Enter too, and runs nothing")]
    public void AnswersAnotherOrganizerRequest()
    {
        var connection = SignOnConnection();
        PressAll(connection, Fn("Enter"));
        // As a real IBM i wrote it: the same field, a null where STRPCCMD has X'80', function X'82', no command.
        var screen = B(CLEAR, Wtd(0, 0x28,
                Sba(1, 1), Sf(0x4820, 0x27, 1034),
                Sba(16, 18), 0x20, Text("PC program not active (placeholder)"),
                Sba(1, 1), 0x27, 0x00, PcCommands.Header, 0x82, 0x02, 13, 75, 0x00),
            READ_MDT);
        var result = connection.Receive(HostRecord(3, screen));

        Assert.Contains(new ConnectionEvent.PcRequest(0x82), result.Events);
        Assert.DoesNotContain(result.Events, e => e is ConnectionEvent.PcCommand);
        Assert.DoesNotContain("screen", Types(result));
        var send = Assert.Single(result.Send);
        Assert.Equal(OutboundKind.Protocol, send.Kind);
        var reply = SentRecord(send.Bytes).Data;
        Assert.Equal(EnterAid, reply[2]);
        Assert.True(reply.AsSpan().IndexOf(PcCommands.Header) > 0, "the field goes back as written");
    }

    [Fact(DisplayName = "STRPCCMD: answers once the host reads, when the READ comes in a later record")]
    public void WaitsForTheRead()
    {
        var connection = SignOnConnection();
        PressAll(connection, Fn("Enter"));
        var write = connection.Receive(HostRecord(3, PcScreen("start https://example.com/")));
        Assert.Equal(["record", "pc-command"], Types(write));
        Assert.Empty(write.Send);

        var read = connection.Receive(HostRecord(3, READ_MDT));
        var send = Assert.Single(read.Send);
        Assert.Equal(OutboundKind.Protocol, send.Kind);
        Assert.Equal(EnterAid, SentRecord(send.Bytes).Data[2]);
        Assert.DoesNotContain("pc-command", Types(read));
    }

    [Fact(DisplayName = "STRPCCMD: keys typed meanwhile go to the program's next screen")]
    public void KeepsTypeAheadForTheNextScreen()
    {
        var connection = SignOnConnection();
        PressAll(connection, Fn("Enter"));
        connection.Receive(HostRecord(3, PcScreen("start https://example.com/")));
        Assert.Empty(PressAll(connection, Typed("ab")).Send);

        var read = connection.Receive(HostRecord(3, READ_MDT));
        var enter = Assert.Single(read.Send);
        Assert.Equal(3, SentRecord(enter.Bytes).Data.Length);
        Assert.Equal(2, connection.Screen.TypeAhead);

        var next = connection.Receive(HostRecord(3, FieldScreen()));
        Assert.Empty(next.Send);
        Assert.Equal(0, connection.Screen.TypeAhead);
        Assert.Equal(KeyboardState.Unlocked, connection.Screen.Keyboard);
    }

    [Fact(DisplayName = "STRPCCMD: an AID held from before doesn't answer the STRPCCMD screen")]
    public void KeepsAHeldAid()
    {
        var connection = SignOnConnection();
        PressAll(connection, Fn("Enter"));
        connection.Receive(HostRecord(3, Wtd(0, 0x08)));
        PressAll(connection, Fn("F3"));
        // No CLEAR UNIT and no unlock, either of which would discard the held AID.
        var screen = B(Wtd(0, 0, Sba(1, 1), 0x27, PcCommands.Signature, PcCommands.NoWait, Text("start https://example.com/")));
        var result = connection.Receive(HostRecord(3, B(screen, READ_MDT)));
        Assert.Equal(EnterAid, SentRecord(Assert.Single(result.Send).Bytes).Data[2]);
    }

    [Fact(DisplayName = "STRPCCMD: a later record that leaves the screen as it was doesn't run the command again")]
    public void RunsOnce()
    {
        var connection = SignOnConnection();
        PressAll(connection, Fn("Enter"));
        connection.Receive(HostRecord(3, B(PcScreen("start https://example.com/"), READ_MDT)));
        var later = connection.Receive(HostRecord(3, B(Wtd(0, 0x08, Sba(10, 1), Text("Other")), READ_MDT)));
        Assert.DoesNotContain("pc-command", Types(later));
        Assert.Empty(later.Send);
        Assert.Contains("screen", Types(later));
    }

    [Fact(DisplayName = "STRPCCMD: the flag says whether the program waits")]
    public void ReadsTheWaitFlag()
    {
        var connection = SignOnConnection();
        PressAll(connection, Fn("Enter"));
        var result = connection.Receive(HostRecord(3, B(PcScreen("notepad", Text("b")[0]), READ_MDT)));
        Assert.Contains(new ConnectionEvent.PcCommand("notepad", true), result.Events);
    }

    [Fact(DisplayName = "STRPCCMD: finds the command when an attribute sits before the flag, and up to 1023 characters")]
    public void FindsTheCommand()
    {
        var buffer = new byte[27 * 132];
        var data = B(0x20, PcCommands.Signature, 0x22, PcCommands.NoWait, Text("explorer \"https://example.com/\""));
        data.CopyTo(buffer, 1);
        Assert.Equal(
            new PcCommandRequest("explorer \"https://example.com/\"", false),
            PcCommands.Find(data, buffer));

        var longCommand = new string('x', 1100);
        var full = B(PcCommands.Signature, PcCommands.NoWait, Text(longCommand));
        Array.Clear(buffer);
        full.CopyTo(buffer, 0);
        Assert.Equal(PcCommands.MaxLength, PcCommands.Find(full, buffer)!.Command.Length);

        Assert.Null(PcCommands.Find(Text("ordinary screen"), buffer));
    }
}
