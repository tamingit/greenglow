// The enhanced interface (Enhanced.cs): windows, selection fields, scroll bars, continued
// entry fields, cursor progression and highlighted entry fields. Two of the structured
// fields are the IBM i's own, as captured in tn5250j's notes (a window titled "PBARDEMO:
// Progress bar demo" and a three-choice selection field); the rest are synthetic, with
// placeholder text.

using GreenGlow.Engine;
using static GreenGlow.Engine.Tests.H;
using static GreenGlow.Engine.Tests.KeyboardTestData;

namespace GreenGlow.Engine.Tests;

public class EnhancedTests
{
    private const int ReadInputFields = 0x42;
    private const int ReadMdtFields = 0x52;
    private const int Enter = 0xf1;

    /// <summary>A WRITE TO DISPLAY STRUCTURED FIELD order: X'15', length, class D9, type, data.</summary>
    private static byte[] Wdsf(int type, params object[] data)
    {
        var body = B(data);
        var length = body.Length + 4;
        return B(0x15, length >> 8, length & 0xff, 0xd9, type, body);
    }

    private static byte[] Minor(int type, params object[] data)
    {
        var body = B(data);
        return B(body.Length + 2, type, body);
    }

    /// <summary>An SF order with FCWs: format word, FCWs, attribute, length.</summary>
    private static byte[] SfWith(int ffw, int[] fcws, int attribute, int length) =>
        B(0x1d, ffw >> 8, ffw & 0xff, fcws.Select(w => new[] { w >> 8, w & 0xff }), attribute, length >> 8, length & 0xff);

    private static Screen Show(params object[] orders) => Apply(new Screen(), CLEAR, Wtd(0x00, 0x08, orders), READ_MDT);

    private static byte Cell(Screen screen, int row, int column) => screen.Buffer[Index(row, column)];

    private static string Shown(ScreenSnapshot snapshot, int row) => Display.ScreenText(snapshot)[row - 1];

    private static byte[] Read(Screen screen, int command, int aid = Enter) => Reply.EncodeReadReply(screen, command, aid);

    // ---- QUERY ----

    [Fact(DisplayName = "5250 QUERY: declares the enhanced interface and WRITE ERROR CODE TO WINDOW only when asked")]
    public void QueryDeclaresEnhancedWhenAsked()
    {
        byte[] Capabilities(bool enhanced)
        {
            var reply = Query.EncodeQueryReply(Query.Terminals["IBM-3477-FC"], enhanced);
            var record = Records.Parse(reply[..^2]) as ParsedRecord.Data;
            return record!.Record.Data[49..];
        }
        Assert.Equal(0x03, Capabilities(true)[4]);
        Assert.Equal(0x00, Capabilities(true)[5]);
        Assert.Equal(0x00, Capabilities(false)[4]);
        var connection = new Connection(new ConnectionConfig { TerminalType = "IBM-3477-FC", Enhanced = true });
        connection.Receive(NEGOTIATION);
        var query = connection.Receive(HostRecord(0, B(ESC, 0xf3, 0x00, 0x05, 0xd9, 0x70, 0x00)));
        var sent = Assert.Single(query.Send);
        Assert.Equal(OutboundKind.QueryReply, sent.Kind);
        Assert.Equal(0x03, (Records.Parse(sent.Bytes[..^2]) as ParsedRecord.Data)!.Record.Data[49 + 4]);
    }

    // ---- Windows ----

    [Fact(DisplayName = "windows: draws the IBM i's CREATE WINDOW with its border, title and cleared inside")]
    public void DrawsTheIbmIsWindow()
    {
        // As the IBM i sent it: restrict cursor, 10 rows by 36 columns, a reverse-image border
        // of blanks, and a centred title without attributes.
        var title = Text("PBARDEMO: Progress bar demo");
        var screen = Show(
            Sba(6, 19),
            Wdsf(
                0x51,
                0x80, 0x00, 0x00, 0x0a, 0x24,
                B(0x0d, 0x01, 0x80, 0x23, 0x23, Enumerable.Repeat(0x40, 8)),
                Minor(0x10, 0x00, 0x00, 0x00, 0x00, title)),
            Sba(8, 21),
            0x20,
            Text("Number of entries"));
        // Top row: border attribute, then blanks; the title centred between the corners.
        Assert.Equal(0x23, Cell(screen, 6, 19));
        Assert.Contains("PBARDEMO: Progress bar demo", Shown(screen.Snapshot(), 6));
        // Inside rows: border attribute, border character, normal attribute, cleared inside,
        // border attribute, border character, then what was in effect there before.
        Assert.Equal(0x23, Cell(screen, 7, 19));
        Assert.Equal(0x40, Cell(screen, 7, 20));
        Assert.Equal(0x20, Cell(screen, 7, 21));
        Assert.Equal(0x00, Cell(screen, 7, 22));
        Assert.Equal(0x00, Cell(screen, 7, 57));
        Assert.Equal(0x23, Cell(screen, 7, 58));
        Assert.Equal(0x40, Cell(screen, 7, 59));
        Assert.Equal(0x20, Cell(screen, 7, 60));
        // The host writes its text two columns in, over the normal attribute.
        Assert.Equal("Number of entries", Text(screen, 8, 22, 17));
        // The bottom border is row 6 + 10 + 1.
        Assert.Equal(0x23, Cell(screen, 17, 19));
        var window = Assert.Single(screen.Snapshot().Windows);
        Assert.Equal(new SnapshotWindow(6, 20, 12, 40, "PBARDEMO: Progress bar demo"), window);
        Assert.Same(screen.Windows[0], screen.RestrictedWindow);
    }

    [Fact(DisplayName = "windows: a field that fills the window to its edge leaves the right border's attribute")]
    public void KeepsTheRightBorderAttribute()
    {
        // Inside columns 13 to 32; the right border attribute is column 33.
        var screen = Show(Sba(5, 10), Wdsf(0x51, 0x00, 0x00, 0x00, 3, 20), Sba(6, 12), Sf(ALPHA, 0x24, 20), Sba(7, 12), Sf(ALPHA, 0x24, 19));
        Assert.Equal(0x3a, Cell(screen, 6, 33));
        Assert.Equal(0x20, Cell(screen, 7, 32));
        Assert.Equal(0x3a, Cell(screen, 7, 33));
    }

    [Fact(DisplayName = "windows: the default border is dots and colons, where the host's own drawing would put them")]
    public void DrawsTheDefaultBorder()
    {
        var screen = Show(Sba(3, 5), Wdsf(0x51, 0x00, 0x00, 0x00, 2, 10));
        var snapshot = screen.Snapshot();
        Assert.Equal(0x3a, Cell(screen, 3, 5)); // blue
        Assert.Equal(new string('.', 14), Shown(snapshot, 3)[5..19]);
        Assert.Equal(":" + new string(' ', 12) + ":", Shown(snapshot, 4)[5..19]);
        Assert.Equal(":" + new string(' ', 12) + ":", Shown(snapshot, 5)[5..19]);
        Assert.Equal(":" + new string('.', 12) + ":", Shown(snapshot, 6)[5..19]);
        Assert.Equal(new SnapshotWindow(3, 6, 4, 14, null), Assert.Single(snapshot.Windows));
        Assert.Null(screen.RestrictedWindow);
    }

    [Fact(DisplayName = "windows: a footer goes in the bottom border, right justified, between its attributes")]
    public void DrawsAFooter()
    {
        var screen = Show(
            Sba(3, 5),
            Wdsf(0x51, 0x00, 0x00, 0x00, 2, 10, Minor(0x10, 0x60, 0x00, 0x22, 0x00, Text("End"))));
        // Footer flag (bit 2) and right justified (bits 0-1 = 01): attribute, text, border attribute.
        // It ends just before the lower right corner (column 19).
        Assert.Equal("End", Text(screen, 6, 15, 3));
        Assert.Equal(0x22, Cell(screen, 6, 14));
        Assert.Equal(0x3a, Cell(screen, 6, 18));
        Assert.Null(Assert.Single(screen.Snapshot().Windows).Title);
    }

    [Fact(DisplayName = "windows: REMOVE GUI WINDOW at the window's address forgets it and leaves the screen")]
    public void RemovesAWindow()
    {
        var screen = Show(Sba(3, 5), Wdsf(0x51, 0x80, 0x00, 0x00, 2, 10));
        var before = (byte[])screen.Buffer.Clone();
        Apply(screen, Wtd(0x00, 0x00, Sba(3, 5), Wdsf(0x59, 0x00, 0x00, 0x00)));
        Assert.Empty(screen.Windows);
        Assert.Null(screen.RestrictedWindow);
        Assert.Equal(before, screen.Buffer);
    }

    [Fact(DisplayName = "windows: REMOVE ALL GUI CONSTRUCTS and CLEAR UNIT forget every window")]
    public void RemovesAllWindows()
    {
        var screen = Show(Sba(3, 5), Wdsf(0x51, 0x00, 0x00, 0x00, 2, 10), Sba(10, 5), Wdsf(0x51, 0x00, 0x00, 0x00, 2, 10));
        Assert.Equal(2, screen.Windows.Count);
        Apply(screen, Wtd(0x00, 0x00, Wdsf(0x5f, 0x00, 0x00, 0x00)));
        Assert.Empty(screen.Windows);
        Apply(screen, Wtd(0x00, 0x00, Sba(3, 5), Wdsf(0x51, 0x00, 0x00, 0x00, 2, 10)));
        Apply(screen, CLEAR);
        Assert.Empty(screen.Snapshot().Windows);
    }

    [Fact(DisplayName = "windows: a restricted window keeps the cursor keys inside it, wrapping at its edges")]
    public void KeepsTheCursorInside()
    {
        var screen = Show(Sba(5, 10), Wdsf(0x51, 0x80, 0x00, 0x00, 3, 20), Sba(6, 12), Sf(ALPHA, 0x24, 5));
        Assert.Equal(new Position(6, 13), Cursor(screen));
        Press(screen, new FunctionKey("Left"));
        Assert.Equal(new Position(8, 32), Cursor(screen));
        Press(screen, new FunctionKey("Down"));
        Assert.Equal(new Position(6, 32), Cursor(screen));
        Press(screen, new FunctionKey("Right"));
        Assert.Equal(new Position(7, 13), Cursor(screen));
        // A click outside the window goes nowhere.
        Press(screen, new CursorKey(1, 1));
        Assert.Equal(new Position(7, 13), Cursor(screen));
        Apply(screen, Wtd(0x00, 0x00, Wdsf(0x52, 0x00, 0x00)));
        Press(screen, new CursorKey(1, 1));
        Assert.Equal(new Position(1, 1), Cursor(screen));
    }

    [Fact(DisplayName = "windows: a saved screen brings its windows back, and the restore frees the cursor")]
    public void SavesAndRestoresWindows()
    {
        var plain = Show(Sba(2, 2), Text("Base"));
        Assert.Equal(1, SavedScreens.Encode(plain)[2]);
        var screen = Show(Sba(5, 10), Wdsf(0x51, 0x80, 0x00, 0x00, 3, 20, Minor(0x10, 0x00, 0x00, 0x00, 0x00, Text("Title"))));
        var saved = SavedScreens.Encode(screen);
        Assert.Equal(2, saved[2]);
        Apply(screen, CLEAR);
        Apply(screen, B(ESC, 0x12, saved));
        Assert.Equal(new SnapshotWindow(5, 11, 5, 24, "Title"), Assert.Single(screen.Snapshot().Windows));
        Assert.Null(screen.RestrictedWindow);
    }

    [Fact(DisplayName = "windows: more than 128 is refused with 1005 013E")]
    public void RefusesTooManyWindows()
    {
        var screen = new Screen();
        Apply(screen, CLEAR);
        for (var i = 0; i < Enhanced.WindowLimit; i++)
        {
            Apply(screen, Wtd(0x00, 0x00, Sba(1 + i % 20, 1 + i / 20), Wdsf(0x51, 0x00, 0x00, 0x00, 1, 1)));
        }
        var result = DataStream.ApplyRecord(screen, new HostRecord(0, Opcode.PutGet, Wtd(0x00, 0x00, Sba(22, 70), Wdsf(0x51, 0x00, 0x00, 0x00, 1, 1))), true);
        Assert.Equal(new HostRequest.NegativeResponse(0x1005013e), result.Requests[^1]);
    }

    // ---- Selection fields ----

    /// <summary>The IBM i's selection field: single choice, three rows, single-digit numbers for this display.</summary>
    private static byte[] IbmSelectionField() =>
        Wdsf(
            0x50,
            0x00, 0x60, 0x00, 0x11, 0x01, 0x84, 0x84, 0x00, 0x00, 0x05, 0x03, 0x01, 0x01, 0x00, 0x00, 0x00,
            B(0x13, 0x01, 0xe0, 0x00, 0x21, 0x00, 0x21, 0x00, 0x3b, 0x22, 0x20, 0x20, 0x20, 0x20, 0x3a, 0x24, 0x20, 0x20, 0x3a),
            B(0x0b, 0x10, 0x08, 0x00, 0xe0, 0x00, Text("One  ")),
            B(0x0b, 0x10, 0x08, 0x00, 0xe0, 0x00, Text("Two  ")),
            B(0x0b, 0x10, 0x08, 0x00, 0xe0, 0x00, Text("Three")));

    [Fact(DisplayName = "selection fields: draws the IBM i's numeric selection field and selects by number")]
    public void DrawsAndSelectsTheIbmIsField()
    {
        var screen = Show(Sba(20, 25), IbmSelectionField());
        // The cursor starts on the first choice's text; the indicator shows its number.
        Assert.Equal(new Position(20, 26), Cursor(screen));
        // The indicator's attribute is the one the host gave for a colour display (byte 17).
        Assert.Equal(0x20, Cell(screen, 20, 23));
        Assert.Equal("1", Text(screen, 20, 24, 1));
        Assert.Equal(0x21, Cell(screen, 20, 25)); // the selection cursor
        Assert.Equal("1. On", Text(screen, 20, 26, 5));
        Assert.Equal(0x20, Cell(screen, 20, 31));
        Assert.Equal("2. Tw", Text(screen, 21, 26, 5));
        Assert.Equal("3. Th", Text(screen, 22, 26, 5));
        // Nothing is selected yet: READ MDT sends nothing, READ INPUT sends X'0000'.
        Assert.Equal(B(20, 26, Enter), Read(screen, ReadMdtFields));
        Press(screen, "2");
        Assert.Equal(new Position(21, 26), Cursor(screen));
        Assert.Equal("2", Text(screen, 20, 24, 1));
        Assert.Equal(0x21, Cell(screen, 21, 25));
        Assert.Equal(0x20, Cell(screen, 20, 25));
        // X'1F' plus the choice's number, after the SBA of the field (one past its address).
        Assert.Equal(B(21, 26, Enter, Sba(20, 26), 0x00, 0x21), Read(screen, ReadMdtFields));
        Assert.Equal(B(21, 26, Enter, 0x00, 0x21), Read(screen, ReadInputFields));
        // Leaving the field, the indicator shows the selected choice.
        Press(screen, new CursorKey(1, 1));
        Assert.Equal("2", Text(screen, 20, 24, 1));
        Assert.Equal(0x20, Cell(screen, 21, 25));
    }

    [Fact(DisplayName = "selection fields: the space bar and Delete deselect, and a number that isn't there is an error")]
    public void DeselectsAndRefusesUnknownNumbers()
    {
        var screen = Show(Sba(20, 25), IbmSelectionField());
        Press(screen, "3");
        Assert.Equal(B(22, 26, Enter, 0x00, 0x22), Read(screen, ReadInputFields));
        Press(screen, " ");
        Assert.Equal(B(22, 26, Enter, 0x00, 0x00), Read(screen, ReadInputFields));
        Assert.Equal(" ", Text(screen, 20, 24, 1)); // cleared until the cursor moves
        Press(screen, new FunctionKey("Up"));
        Assert.Equal("2", Text(screen, 20, 24, 1));
        Press(screen, "7");
        Assert.Equal(KeyboardState.Error, screen.KeyboardState);
    }

    [Fact(DisplayName = "selection fields: Enter selects the choice under the cursor in a numeric field before it goes")]
    public void EnterAutoSelects()
    {
        var screen = Show(Sba(20, 25), IbmSelectionField());
        Press(screen, new FunctionKey("Down"));
        var result = Press(screen, new FunctionKey("Enter"));
        Assert.Equal([new KeyAction.Aid(Enter)], result.Actions);
        Assert.Equal(B(21, 26, Enter, Sba(20, 26), 0x00, 0x21), Read(screen, ReadMdtFields));
    }

    /// <summary>A 2 x 2 multiple choice field with indicators to the left of each choice.</summary>
    private static byte[] MultipleChoiceField() =>
        Wdsf(
            0x50,
            0x00, 0x00, 0x00, 0x12, 0x00, 0x07, 0x07, 0x00, 0x00, 6, 2, 2, 1, 0x00, 0x00, 0x00,
            Minor(0x10, 0x00, 0x00, 0xe0, Text("Alpha")),
            Minor(0x10, 0x00, 0x00, 0xe0, Text("Beta")),
            Minor(0x10, 0x00, 0x00, 0xe0, Text("Gamma")),
            Minor(0x10, 0x00, 0x00, 0xe0, Text("Delta")));

    [Fact(DisplayName = "selection fields: a multiple choice field marks choices with a slash and sends a byte per choice")]
    public void SelectsSeveralChoices()
    {
        var screen = Show(Sba(10, 20), MultipleChoiceField());
        Assert.Equal(new Position(10, 21), Cursor(screen));
        // Columns: attribute, indicator, leading attribute, 6 cells of text, ending attribute,
        // 1 of padding, then the next column's indicator.
        Assert.Equal("Alpha ", Text(screen, 10, 21, 6));
        Assert.Equal("Beta  ", Text(screen, 10, 32, 6));
        Assert.Equal(0x24, Cell(screen, 10, 18));
        Press(screen, "/", new FunctionKey("Down"), " ");
        Assert.Equal(new Position(11, 21), Cursor(screen));
        Assert.Equal("/", Text(screen, 10, 19, 1));
        Assert.Equal("/", Text(screen, 11, 19, 1));
        Assert.Equal(0x40, Cell(screen, 10, 30));
        Assert.Equal(B(11, 21, Enter, Sba(10, 21), 0xf1, 0x00, 0xf1, 0x00), Read(screen, ReadMdtFields));
        Press(screen, new FunctionKey("Right"), "/");
        Assert.Equal(new Position(11, 32), Cursor(screen));
        Assert.Equal(B(11, 32, Enter, 0xf1, 0x00, 0xf1, 0xf1), Read(screen, ReadInputFields));
    }

    [Fact(DisplayName = "selection fields: Tab leaves from the field to the next one, and a saved screen keeps the choices")]
    public void TabsOutAndSaves()
    {
        var screen = Show(Sba(10, 20), MultipleChoiceField(), Sba(15, 9), Sf(ALPHA, 0x24, 5));
        Press(screen, new FunctionKey("Down"), "/");
        Press(screen, new FunctionKey("Tab"));
        Assert.Equal(new Position(15, 10), Cursor(screen));
        Press(screen, new FunctionKey("Tab"));
        Assert.Equal(new Position(10, 21), Cursor(screen));
        var saved = SavedScreens.Encode(screen);
        Apply(screen, CLEAR);
        Apply(screen, B(ESC, 0x12, saved));
        Assert.Equal(B(10, 21, Enter, Sba(10, 21), 0x00, 0x00, 0xf1, 0x00), Read(screen, ReadMdtFields));
        Press(screen, new FunctionKey("Down"));
        Assert.Equal(new Position(11, 21), Cursor(screen));
        Assert.Equal(0x21, Cell(screen, 11, 20));
    }

    [Fact(DisplayName = "selection fields: a menu bar selects by mnemonic and auto-enter sends Enter")]
    public void MenuBarMnemonicsAutoEnter()
    {
        var screen = Show(
            Sba(1, 2),
            Wdsf(
                0x50,
                0x06, 0x00, 0x00, 0x01, 0x00, 0xf2, 0xf2, 0x00, 0x00, 10, 1, 3, 1, 0x00, 0x00, 0x00,
                Minor(0x10, 0x08, 0x00, 0xe0, 0x00, Text("File")),
                Minor(0x10, 0x08, 0x00, 0xe0, 0x00, Text("Edit")),
                Minor(0x10, 0x08, 0x00, 0xe0, 0x01, Text("Exit"))));
        // A menu bar's choices aren't padded: leading attribute, text, ending attribute, padding.
        Assert.Equal("File", Text(screen, 1, 3, 4));
        Assert.Equal("Edit", Text(screen, 1, 10, 4));
        Assert.Equal("Exit", Text(screen, 1, 17, 4));
        var result = Press(screen, "x");
        Assert.Equal([new KeyAction.Aid(Enter)], result.Actions);
        Assert.Equal(new Position(1, 17), Cursor(screen));
        Assert.Equal(B(1, 17, Enter, Sba(1, 3), 0x00, 0x22), Read(screen, ReadMdtFields));
    }

    [Fact(DisplayName = "selection fields: cursor-sensitive scrolling sends Roll Up from a bottom choice")]
    public void RollsFromABottomChoice()
    {
        var screen = Show(
            Sba(5, 5),
            Wdsf(
                0x50,
                0x00, 0x00, 0x00, 0x21, 0x00, 0xf7, 0xf7, 0x00, 0x00, 8, 2, 1, 0, 0x00, 0x00, 0x00,
                Minor(0x10, 0x00, 0x00, 0xe0, Text("First")),
                Minor(0x10, 0x00, 0x20, 0xe0, Text("Last"))));
        var result = Press(screen, new FunctionKey("Down"), new FunctionKey("Down"));
        Assert.Equal([new KeyAction.Aid(0xf5)], result.Actions);
        Assert.Equal(new Position(6, 6), Cursor(screen));
    }

    [Fact(DisplayName = "selection fields: a field meant only for a display with a mouse is skipped")]
    public void SkipsMouseOnlyFields()
    {
        var screen = Show(
            Sba(5, 5),
            Wdsf(0x50, 0x80, 0x00, 0x00, 0x11, 0x00, 0xf7, 0xf7, 0x00, 0x00, 8, 1, 1, 0, 0x00, 0x00, 0x00, Minor(0x10, 0x00, 0x00, 0xe0, Text("Mouse"))));
        Assert.Empty(screen.Fields);
    }

    // ---- Scroll bar fields ----

    [Fact(DisplayName = "scroll bars: draws a vertical scroll bar and sends 4 zero bytes for it")]
    public void DrawsAScrollBar()
    {
        var screen = Show(
            Sba(2, 9),
            Sf(ALPHA, 0x24, 5),
            Sba(5, 70),
            Wdsf(0x53, 0x00, 0x00, 0, 0, 0, 100, 0, 0, 0, 0, 6));
        var snapshot = screen.Snapshot();
        Assert.Equal("^*:::V", string.Concat(Enumerable.Range(5, 6).Select(r => Shown(snapshot, r)[70])));
        Assert.Equal(0x23, Cell(screen, 5, 70));
        Assert.Equal(0x20, Cell(screen, 5, 72));
        Assert.Single(snapshot.Fields); // a scroll bar isn't an input field for a renderer
        Press(screen, "abc");
        Assert.Equal(B(2, 13, Enter, Text("abc  "), 0, 0, 0, 0), Read(screen, ReadInputFields));
        Assert.Equal(B(2, 13, Enter, Sba(2, 10), Text("abc")), Read(screen, ReadMdtFields));
    }

    // ---- Continued entry fields ----

    private static Screen ContinuedField() =>
        Show(Sba(5, 9), SfWith(ALPHA, [0x8601], 0x24, 5), Sba(6, 9), SfWith(ALPHA, [0x8602], 0x24, 5), Sba(8, 9), Sf(ALPHA, 0x24, 3));

    [Fact(DisplayName = "continued fields: typing runs on to the next segment, and they go as one field")]
    public void ContinuedFieldsTypeAcrossSegments()
    {
        var screen = ContinuedField();
        Press(screen, "abcdefg");
        Assert.Equal("abcde", Text(screen, 5, 10, 5));
        Assert.Equal("fg", Text(screen, 6, 10, 2));
        Assert.Equal(new Position(6, 12), Cursor(screen));
        Assert.Equal(B(6, 12, Enter, Sba(5, 10), Text("abcdefg")), Read(screen, ReadMdtFields));
    }

    [Fact(DisplayName = "continued fields: insert and delete shift through every segment; Field Exit clears the rest")]
    public void ContinuedFieldsShiftAcrossSegments()
    {
        var screen = ContinuedField();
        Press(screen, "abcdefg", new FunctionKey("Home"), new FunctionKey("Insert"), "x");
        Assert.Equal("xabcd", Text(screen, 5, 10, 5));
        Assert.Equal("efg", Text(screen, 6, 10, 3));
        Press(screen, new FunctionKey("Delete"));
        Assert.Equal("xbcde", Text(screen, 5, 10, 5));
        Assert.Equal("fg", Text(screen, 6, 10, 2));
        Press(screen, new FunctionKey("Reset"), new FunctionKey("FieldExit"));
        Assert.Equal(B(Text("x"), 0, 0, 0, 0), Raw(screen, 5, 10, 5));
        Assert.Equal(new byte[5], Raw(screen, 6, 10, 5));
        // Field Exit goes to the next field after the whole set, not to its next segment.
        Assert.Equal(new Position(8, 10), Cursor(screen));
    }

    [Fact(DisplayName = "continued fields: Tab skips the later segments; WRITE DATA fills them in order")]
    public void ContinuedFieldsTabAndWriteData()
    {
        var screen = ContinuedField();
        Press(screen, new FunctionKey("Tab"));
        Assert.Equal(new Position(8, 10), Cursor(screen));
        Press(screen, new FunctionKey("Tab"));
        Assert.Equal(new Position(5, 10), Cursor(screen));
        Apply(screen, Wtd(0x00, 0x00, Sba(5, 10), Wdsf(0x54, 0x80, 0x00, Text("1234567"))));
        Assert.Equal("12345", Text(screen, 5, 10, 5));
        Assert.Equal(B(Text("67"), 0, 0, 0), Raw(screen, 6, 10, 5));
    }

    // ---- Cursor progression and highlighted entry fields ----

    [Fact(DisplayName = "cursor progression: a field exit goes to the field the FCW names, and back")]
    public void CursorProgression()
    {
        var screen = Show(
            Sba(2, 9), SfWith(ALPHA, [0x8803], 0x24, 3),
            Sba(3, 9), Sf(ALPHA, 0x24, 3),
            Sba(4, 9), Sf(ALPHA, 0x24, 3));
        Press(screen, new FunctionKey("Tab"));
        Assert.Equal(new Position(4, 10), Cursor(screen));
        Press(screen, new FunctionKey("Backtab"));
        Assert.Equal(new Position(2, 10), Cursor(screen));
        Press(screen, "abc");
        Assert.Equal(new Position(4, 10), Cursor(screen));
        // A field without the FCW goes on as usual.
        Press(screen, new FunctionKey("Tab"));
        Assert.Equal(new Position(2, 10), Cursor(screen));
    }

    [Fact(DisplayName = "highlighted fields: the snapshot shows the FCW's attribute while the cursor is in the field")]
    public void HighlightedEntryField()
    {
        var screen = Show(
            Sba(2, 9), SfWith(ALPHA, [0x8905], 0x24, 5),
            Sba(3, 9), Sf(ALPHA, 0x24, 5),
            Sba(4, 9), SfWith(ALPHA, [0x8905], 0x27, 5));
        Assert.Equal(0x25, screen.Snapshot().Buffer[Index(2, 9)]);
        Assert.Equal(0x24, Cell(screen, 2, 9)); // the buffer, READ SCREEN and saves keep the field's own
        Press(screen, new FunctionKey("Tab"));
        Assert.Equal(0x24, screen.Snapshot().Buffer[Index(2, 9)]);
        // A nondisplay field stays hidden.
        Press(screen, new FunctionKey("Tab"));
        Assert.Equal(new Position(4, 10), Cursor(screen));
        Assert.Equal(0x27, screen.Snapshot().Buffer[Index(4, 9)]);
    }

    // ---- READ SCREEN TO PRINT ----

    [Fact(DisplayName = "READ SCREEN TO PRINT: answered as READ SCREEN, the screen's bytes")]
    public void ReadScreenToPrint()
    {
        var connection = SignOnConnection();
        var result = connection.Receive(HostRecord(3, B(ESC, 0x66)));
        var sent = Assert.Single(result.Send);
        Assert.Equal(OutboundKind.HostRead, sent.Kind);
    }
}
