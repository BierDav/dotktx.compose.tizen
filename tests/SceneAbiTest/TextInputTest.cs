using System;
using System.Collections.Generic;
using System.Linq;
using DotKtX.Compose.Tizen.Host;

namespace SceneAbiTest;

/// <summary>src/QuayTv/Host/TextInput.cs without a TV: sessions, revisions, and who gets which key.</summary>
internal static class TextInputTest
{
    public static void Run(Action<string, bool> check)
    {
        var states = new List<string>();
        void Heard(string what, params string[] want)
        {
            var ok = states.SequenceEqual(want);
            check(what, ok);
            if (!ok) Console.WriteLine($"  want: {string.Join(" | ", want)}\n  seen: {string.Join(" | ", states)}");
            states.Clear();
        }

        FakeTextField? field = null;
        var created = 0;
        var input = new TextInput(() => { created++; return field = new FakeTextField(); });
        input.StateChanged += s => states.Add($"{s.SessionId}.{s.Revision} {s.Event} {s.SelectionStart}-{s.SelectionEnd} {s.Text}");
        TextInputRequest Request(int session, int revision, string text) => new(session, revision, TextLayout.Url, TextAction.Go, text.Length, text.Length, text);

        input.Execute(new TextInputRequest(0));
        check("hiding what never showed makes no text field", created == 0 && !input.IsOpen);
        input.Execute(Request(1, 1, "a"));
        check("it opens", input.IsOpen && field!.Shown && field.Opened!.Layout == TextLayout.Url);
        field!.Type("ä😀");
        Heard("typing arrives, counted in UTF-16 units", "1.1 Changed 4-4 aä😀");
        input.Execute(Request(1, 2, "other"));
        Heard("the scene's text comes back with its revision", "1.2 Changed 5-5 other");
        input.Execute(Request(1, 1, "late"));
        Heard("an older revision changes nothing");
        field.TypeLate("!");
        field.Send("Select", true);
        field.Send("Select", false);
        Heard("the action key brings the newest text, once", "1.2 Action 6-6 other!");
        check("... and leaves the keyboard open", input.IsOpen && field.Shown);
        field.Send("XF86Back", true);
        field.Send("XF86Back", false);
        Heard("Back closes it", "1.2 Closed 6-6 other!");
        check("it is closed", !input.IsOpen && !field.Shown);
        input.Execute(Request(1, 3, "x"));
        check("a change that comes too late does not open it again", !input.IsOpen && !field.Shown);
        input.Execute(Request(2, 1, "b"));
        input.Execute(Request(3, 1, "c"));
        check("another session takes over", input.IsOpen && field.Shown && field.Value.Text == "c" && created == 1);
        input.Execute(new TextInputRequest(0));
        check("the scene hides it", !input.IsOpen && !field.Shown && field.Value.Text == "");
        Heard("... and hears nothing of that");
        input.Execute(Request(1, 1, "d"));
        check("a new scene counts from 1 again", input.IsOpen);
        input.Execute(new TextInputRequest(0));

        var none = new TextInput(() => new FakeTextField { Broken = true });
        none.StateChanged += s => states.Add($"{s.SessionId}.{s.Revision} {s.Event} {s.SelectionStart}-{s.SelectionEnd} {s.Text}");
        none.Execute(Request(1, 1, "e"));
        Heard("without a keyboard the session ends at once", "1.1 Closed 1-1 e");
        check("... and the scene keeps the keys", !none.IsOpen);

        // ---- keys ----
        check("closed: the scene gets the keys", input.IsForScene("Return", true, 1000));
        input.Execute(Request(2, 1, ""));
        check("the key that opened the keyboard is released to the scene", input.IsForScene("Return", true, 1400) && input.IsForScene("Return", false, 1500));
        check("then the keyboard gets it", !input.IsForScene("Return", true, 1600) && !input.IsForScene("Left", true, 1600));
        input.Execute(new TextInputRequest(0));
        check("the key that closed it is released to the keyboard", !input.IsForScene("Return", true, 1700) && !input.IsForScene("Return", false, 1800));
        check("then the scene gets it", input.IsForScene("Return", true, 1900) && input.IsForScene("Return", false, 2000));
        check("a key whose release got lost is a new one after a while", input.IsForScene("Left", true, 9000));
        input.Execute(Request(3, 1, ""));
        check("Exit is the scene's", input.IsForScene("XF86Exit", true, 9100) && input.IsForScene("XF86Exit", false, 9200));
        check("a release without a press goes where presses go", !input.IsForScene("Up", false, 9300));

        // ---- positions ----
        const string text = "a😀ä";
        check("UTF-16 to code points", new[] { 0, 1, 3, 4, 9 }.Select(i => CodePoints.FromUtf16(text, i)).SequenceEqual(new[] { 0, 1, 2, 3, 3 }));
        check("code points to UTF-16", new[] { 0, 1, 2, 3, 9 }.Select(i => CodePoints.ToUtf16(text, i)).SequenceEqual(new[] { 0, 1, 3, 4, 4 }));
    }
}
