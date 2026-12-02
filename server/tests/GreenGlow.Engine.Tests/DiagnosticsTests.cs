using GreenGlow.Engine;
using static GreenGlow.Engine.Tests.H;

namespace GreenGlow.Engine.Tests;

/// <summary>DEBUG_CONNECTION: what the engine skips, with the host's bytes.</summary>
public class DiagnosticsTests
{
    private static Connection DebugConnection(bool debug = true)
    {
        var connection = new Connection(new ConnectionConfig { TerminalType = "IBM-3477-FC", DeviceName = "GGTEST001", Debug = debug });
        connection.Receive(NEGOTIATION);
        connection.Receive(StartupResponse("I902", "GGTEST001"));
        connection.Receive(HostRecord(0x03, SIGN_ON));
        return connection;
    }

    private static List<string> Notes(ReceiveResult result) =>
        result.Events.OfType<ConnectionEvent.Debug>().Select(d => d.Message).ToList();

    /// <summary>A screen with an extended attribute and a WDSF order the engine skips.</summary>
    private static byte[] SkippedOrders() =>
        B(CLEAR, Wtd(0, 0x08, Sba(1, 1), 0x12, 0x01, 0x22, Text("Hello"), 0x15, 0x00, 0x06, 0xd9, 0x51, 0x00, 0x00), READ_MDT);

    [Fact(DisplayName = "debug: off, nothing extra is reported")]
    public void OffByDefault()
    {
        var connection = DebugConnection(debug: false);
        Assert.Empty(Notes(connection.Receive(HostRecord(3, SkippedOrders()))));
        Assert.Empty(Notes(connection.Receive([IAC, DO, 1])));
    }

    [Fact(DisplayName = "debug: names skipped orders, and shows the bytes of a record with something unhandled")]
    public void ShowsSkippedOrders()
    {
        var notes = Notes(DebugConnection().Receive(HostRecord(3, SkippedOrders())));
        Assert.Contains("Skipped a WEA order (extended attribute): type 0x01 value 0x22", notes);
        var dump = Assert.Single(notes, n => n.StartsWith("Put/Get record"));
        Assert.Contains("opcode 0x03", dump);
        Assert.StartsWith("04400411", dump[(dump.IndexOf("): ") + 3)..]);
        Assert.Contains("| ", dump);
        Assert.Contains("Hello", dump);
    }

    [Fact(DisplayName = "debug: shows the bytes of a screen like STRPCCMD's that wasn't recognised, not of one that was")]
    public void ShowsAnUnrecognisedPcoScreen()
    {
        var connection = DebugConnection();
        // "PCO" with other bytes after it than STRPCCMD's signature.
        var odd = B(CLEAR, Wtd(0, 0x08, Sba(1, 1), 0x27, 0x80, 0xfc, Text("PCO"), 0x40, 0x99, 0x81, Text("start https://example.com/")), READ_MDT);
        var note = Assert.Single(Notes(connection.Receive(HostRecord(3, odd))), n => n.StartsWith("A screen like STRPCCMD's"));
        Assert.StartsWith("A screen like STRPCCMD's that wasn't recognised: \"PCO\" at byte", note);
        Assert.Contains("d7c3d6", note.Replace(" ", ""));
        Assert.Contains("https://example.com/", note);

        var real = B(CLEAR, Wtd(0, 0x08, Sba(1, 1), 0x27, PcCommands.Signature, PcCommands.NoWait, Text("start https://example.com/")), READ_MDT);
        Assert.DoesNotContain(Notes(DebugConnection().Receive(HostRecord(3, real))), n => n.StartsWith("A screen like STRPCCMD's"));
    }

    /// <summary>A screen with hidden text outside any field, a hidden input field and a visible one.</summary>
    private static byte[] HiddenScreen(string request) =>
        B(CLEAR, Wtd(0, 0x08,
            Sba(2, 2), 0x20, Text("Image Processing In Progress"),
            Sba(15, 9), 0x27, Text(request), 0x20,
            Sba(6, 10), Sf(0x4000, 0x20, 10),
            Sba(7, 10), Sf(0x4000, 0x27, 10)),
          READ_MDT);

    [Fact(DisplayName = "debug: shows hidden text outside input fields, where it is, only when it changes")]
    public void ShowsHiddenText()
    {
        var connection = DebugConnection();
        var note = Assert.Single(Notes(connection.Receive(HostRecord(3, HiddenScreen("IMAGE/PLACEHLD.FL")))));
        Assert.Equal("Hidden text on this screen: 15,10 \"IMAGE/PLACEHLD.FL\" · 7,11 a hidden input field, 10 long (not shown)", note);

        // The same again says nothing; a new request does.
        Assert.Empty(Notes(connection.Receive(HostRecord(3, HiddenScreen("IMAGE/PLACEHLD.FL")))));
        Assert.Contains("IMAGE/OTHER.FL", Assert.Single(Notes(connection.Receive(HostRecord(3, HiddenScreen("IMAGE/OTHER.FL"))))));
    }

    [Fact(DisplayName = "debug: never shows what was typed into a hidden input field, typed ahead or not")]
    public void NeverShowsTypedHiddenInput()
    {
        var connection = DebugConnection();
        connection.Receive(HostRecord(3, HiddenScreen("IMAGE/PLACEHLD.FL")));
        // Into the hidden field at 7,11, then a screen that keeps the fields and is read again.
        PressAll(connection, At(7, 11), Typed("SECRET99"));
        Assert.Contains("SECRET99", Ebcdic.Decode(connection.Screen.Buffer));
        var notes = Notes(connection.Receive(HostRecord(3, B(Wtd(0, 0x08, Sba(15, 9), 0x27, Text("IMAGE/NEXT.FL")), READ_MDT))));
        Assert.All(notes, n => Assert.DoesNotContain("SECRET99", n));

        // Typed ahead while the keyboard is locked: in the field only after the report.
        PressAll(connection, Fn("Enter"));
        PressAll(connection, At(7, 11), Typed("AHEAD777"));
        notes = Notes(connection.Receive(HostRecord(3, HiddenScreen("IMAGE/AFTER.FL"))));
        Assert.Contains("AHEAD777", Ebcdic.Decode(connection.Screen.Buffer));
        Assert.All(notes, n => Assert.DoesNotContain("AHEAD777", n));
    }

    [Fact(DisplayName = "debug: never shows a Restore Screen record's bytes")]
    public void NeverShowsARestore()
    {
        var notes = Notes(DebugConnection().Receive(HostRecord(Opcode.RestoreScreen, B(ESC, 0x12, 1, 2, 3))));
        var note = Assert.Single(notes);
        Assert.Equal("Restore Screen record (opcode 0x05, flags 0x00, 5 bytes): not shown, as it carries a saved screen", note);
    }

    [Fact(DisplayName = "debug: names Telnet options refused")]
    public void NamesRefusedOptions()
    {
        var notes = Notes(DebugConnection().Receive([IAC, DO, 1, IAC, WILL, 34]));
        Assert.Equal(["Refused the host's DO option 1 with WONT", "Refused the host's WILL option 34 with DONT"], notes);
    }

    [Fact(DisplayName = "debug: a dump stops at its limit and says how much is left")]
    public void DumpsUpToItsLimit()
    {
        var data = Enumerable.Range(0, 200).Select(i => (byte)i).ToArray();
        var dump = Diagnostics.Dump(data, 0, 8);
        Assert.StartsWith("00010203 04050607 … (192 more bytes) | ", dump);
    }
}
