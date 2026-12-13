using System.Windows.Controls;
using System.Windows.Input;

namespace PlanDeck;

/// <summary>
/// Checklists in a note's text: a line starting with ☐ is an item, ☑ a ticked one (the same marks as the phone app). In a text box
/// (the note editor and stickies): clicking a box ticks it, Ctrl+L makes the selected lines items (or plain lines again), and
/// Enter on an item starts the next one (Enter on an empty item ends the list).
/// </summary>
internal static class Checklist
{
    public const char Open = '☐';
    public const char Ticked = '☑';

    public static bool IsBox(char c) => c is Open or Ticked;

    /// <summary>
    /// The font for note text: Segoe UI, with the ☐/☑ boxes drawn a third bigger from Segoe UI Symbol (as plain text they come out
    /// smaller than the letters next to them).
    /// </summary>
    public static readonly System.Windows.Media.FontFamily Font = MakeFont();

    private static System.Windows.Media.FontFamily MakeFont()
    {
        // Segoe UI's own line height and baseline, so a line with a box is as tall as one without (the caret stays the same size)
        var f = new System.Windows.Media.FontFamily { LineSpacing = 1.33, Baseline = 1.08 };
        f.FamilyNames[System.Windows.Markup.XmlLanguage.GetLanguage("en-us")] = "PlanDeck notes";
        f.FamilyMaps.Add(new System.Windows.Media.FontFamilyMap { Unicode = "2610-2612", Target = "Segoe UI Symbol", Scale = 1.3 });
        f.FamilyMaps.Add(new System.Windows.Media.FontFamilyMap { Unicode = "0000-10FFFF", Target = "Segoe UI, Segoe UI Symbol, Segoe UI Emoji" });
        return f;
    }

    public static void Attach(TextBox box)
    {
        box.FontFamily = Font;
        // a hand over a box (a click ticks it), the text cursor everywhere else
        box.MouseMove += (_, e) =>
        {
            var i = box.GetCharacterIndexFromPoint(e.GetPosition(box), snapToText: false);
            box.Cursor = i >= 0 && i < box.Text.Length && IsBox(box.Text[i]) ? Cursors.Hand : null;
        };
        box.PreviewMouseLeftButtonDown += (_, e) =>
        {
            var i = box.GetCharacterIndexFromPoint(e.GetPosition(box), snapToText: false);
            if (i < 0 || i >= box.Text.Length || !IsBox(box.Text[i])) return;
            Toggle(box, i);
            box.Focus();
            e.Handled = true;
        };
        box.PreviewKeyDown += (_, e) =>
        {
            var mods = Keyboard.Modifiers;
            if (e.Key == Key.L && mods == ModifierKeys.Control)
            {
                MakeItems(box);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && mods == ModifierKeys.None && box.SelectionLength == 0 && ContinueList(box))
                e.Handled = true;
        };
    }

    /// <summary>Ticks or unticks the box at <paramref name="index"/> (one undo step; the caret stays).</summary>
    public static void Toggle(TextBox box, int index)
    {
        var caret = box.CaretIndex;
        box.Select(index, 1);
        box.SelectedText = box.Text[index] == Open ? Ticked.ToString() : Open.ToString();
        box.Select(caret, 0);
    }

    /// <summary>The selected lines become items, or plain lines when they all are items already.</summary>
    public static void MakeItems(TextBox box)
    {
        var text = box.Text;
        var start = text.LastIndexOf('\n', Math.Max(0, box.SelectionStart - 1)) + 1;
        if (box.SelectionStart == 0) start = 0;
        var endAt = box.SelectionStart + box.SelectionLength;
        var end = text.IndexOf('\n', endAt);
        if (end < 0) end = text.Length;
        var lines = text[start..end].Split('\n');
        var all = lines.All(l => l.TrimStart().Length > 0 && IsBox(l.TrimStart()[0]));
        var changed = string.Join('\n', lines.Select(l => all ? Strip(l) : l.TrimStart().Length > 0 && IsBox(l.TrimStart()[0]) ? l : Open + " " + l));
        box.Select(start, end - start);
        box.SelectedText = changed;
        box.Select(start + changed.Length, 0);

        static string Strip(string l)
        {
            var t = l.TrimStart();
            return t.Length > 1 && t[1] == ' ' ? t[2..] : t[1..];
        }
    }

    /// <summary>Enter on an item: the next line starts as an item; on an empty item the list ends (the box goes).</summary>
    private static bool ContinueList(TextBox box)
    {
        var text = box.Text;
        var caret = box.CaretIndex;
        var lineStart = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        var line = text[lineStart..caret];
        if (line.Length == 0 || !IsBox(line[0])) return false;
        if (line.Trim().Length <= 1)
        {
            box.Select(lineStart, caret - lineStart);
            box.SelectedText = "";
            return true;
        }
        var insert = "\n" + Open + " ";
        box.SelectedText = insert;
        box.Select(caret + insert.Length, 0);
        return true;
    }

    /// <summary>"2 of 5 done" for a note with items (null when it has none).</summary>
    public static string? Count(string text)
    {
        int open = 0, ticked = 0;
        foreach (var line in text.Split('\n'))
        {
            var t = line.TrimStart();
            if (t.Length == 0) continue;
            if (t[0] == Open) open++;
            else if (t[0] == Ticked) ticked++;
        }
        return open + ticked == 0 ? null : $"{ticked} of {open + ticked} done";
    }
}
