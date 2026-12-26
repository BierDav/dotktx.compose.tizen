using System;
using DotKtX.Compose.Tizen.Host;

/// <summary>
/// A text field with a TV's keyboard, as docs/clr-notes.md describes the real one: the keyboard gets the keys first, hides
/// itself on Back, and tells of it later. <see cref="Type"/> is the person at the remote.
/// </summary>
internal sealed class FakeTextField : ITextField
{
    private string _text = "";
    private int _start, _end;

    public TextInputRequest? Opened { get; private set; }
    public bool Shown { get; private set; }
    /// <summary>No keyboard to show, as if the TV refused the focus.</summary>
    public bool Broken { get; init; }

    public event Action? Changed;
    public event Action? Hidden;
    public event Func<string, bool, bool>? Key;

    public (string Text, int Start, int End) Value => (_text, _start, _end);

    public void Open(TextInputRequest r)
    {
        Opened = r;
        (_text, _start, _end) = (r.Text, r.SelectionStart, r.SelectionEnd);
        Shown = !Broken;
        if (Broken) Hidden?.Invoke();
    }

    public void SetText(string text, int start, int end)
    {
        (_text, _start, _end) = (text, start, end);
        Changed?.Invoke(); // so does DALi
    }

    public void Close()
    {
        Shown = false;
        (_text, _start, _end) = ("", 0, 0);
    }

    /// <summary>Replaces the selection.</summary>
    public void Type(string typed)
    {
        _text = _text[.._start] + typed + _text[_end..];
        _start = _end = _start + typed.Length;
        Changed?.Invoke();
    }

    /// <summary>The text is there, but the field has not told yet.</summary>
    public void TypeLate(string typed)
    {
        _text += typed;
        _start = _end = _text.Length;
    }

    public void Backspace()
    {
        if (_start == _end && _start > 0) _start--;
        Type("");
    }

    public void MoveTo(int position)
    {
        _start = _end = position;
        Changed?.Invoke();
    }

    /// <summary>A key that the window did not keep for the scene.</summary>
    public void Send(string name, bool down)
    {
        if (Shown && name == "XF86Back")
        {
            if (down) return;
            Shown = false;
            Hidden?.Invoke();
            return;
        }
        Key?.Invoke(name, down);
    }
}
