using System;
using System.Collections.Generic;

namespace DotKtX.Compose.Tizen.Host;

/// <summary>The platform's text field with its keyboard (<see cref="TizenTextField"/>). UI thread; positions are in UTF-16 units.</summary>
public interface ITextField
{
    /// <summary>Takes the keys and shows the keyboard, also when it shows one already.</summary>
    void Open(TextInputRequest request);
    void SetText(string text, int start, int end);
    /// <summary>What is in the field now. It may be newer than the last <see cref="Changed"/>.</summary>
    (string Text, int Start, int End) Value { get; }
    void Close();

    event Action? Changed;
    /// <summary>The keyboard is gone although nobody called <see cref="Close"/>, or it cannot be shown.</summary>
    event Action? Hidden;
    /// <summary>A key that the keyboard did not want: name, and whether it goes down. True: do not type it.</summary>
    event Func<string, bool, bool>? Key;
}

/// <summary>
/// The scene's text input (tvs_text_input) on an <see cref="ITextField"/>, and who gets the remote's keys meanwhile. No
/// Tizen in here, so tests can run it on a PC. UI thread.
/// </summary>
public sealed class TextInput
{
    private readonly Func<ITextField> _create;
    private ITextField? _field;
    private TextInputRequest? _request; // the open session, with its newest revision
    private int _newest;
    private readonly Dictionary<string, (bool Scene, long Time)> _held = new();

    /// <param name="create">called once, when the first field needs the keyboard</param>
    public TextInput(Func<ITextField> create) => _create = create;

    public event Action<TextInputState>? StateChanged;
    /// <summary>Before the keyboard shows for the first time.</summary>
    public event Action? FirstOpened;

    public bool IsOpen => _request != null;

    public void Execute(TextInputRequest r)
    {
        if (r.SessionId == 0)
        {
            _newest = 0; // a new scene starts from 1 again
            Close();
            return;
        }
        if (r.SessionId == _request?.SessionId)
        {
            if (r.Revision <= _request.Revision) return;
            _request = r;
            _field!.SetText(r.Text, r.SelectionStart, r.SelectionEnd);
            return;
        }
        if (r.SessionId <= _newest) return; // the user has closed it meanwhile
        _newest = r.SessionId;
        if (_field == null)
        {
            FirstOpened?.Invoke();
            _field = _create();
            _field.Changed += () => Send(TextInputEvent.Changed);
            _field.Hidden += End;
            _field.Key += OnFieldKey;
        }
        _request = r;
        _field.Open(r);
    }

    private void Send(TextInputEvent e)
    {
        if (_request == null) return;
        var (text, start, end) = _field!.Value;
        StateChanged?.Invoke(new TextInputState(_request.SessionId, _request.Revision, e, start, end, text));
    }

    private void Close()
    {
        if (_request == null) return;
        _request = null;
        _field!.Close();
    }

    private void End()
    {
        if (_request == null) return;
        Send(TextInputEvent.Closed);
        Close();
    }

    /// <summary>
    /// The TV's keyboard sends its Done as the key Select and its Cancel as Cancel, according to Samsung's guide for web
    /// apps; Return comes from other Tizen keyboards. It closes itself on Back, but not if it was never visible.
    /// </summary>
    private bool OnFieldKey(string name, bool down)
    {
        switch (name)
        {
            case "Return" or "KP_Enter" or "Select":
                if (down) Send(TextInputEvent.Action);
                return true;
            case "XF86Back" or "Escape" or "Cancel":
                if (!down) End();
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Whether a key belongs to the scene, in the order the window gets them. Whoever got the down also gets its repeats and
    /// its up. Exit is always the scene's.
    /// </summary>
    /// <param name="time">milliseconds</param>
    public bool IsForScene(string name, bool down, long time)
    {
        var known = _held.TryGetValue(name, out var last);
        // A held key repeats within half a second. After a longer pause its up went to another window: this is a new press.
        if (known && down && Math.Abs(time - last.Time) > 1000) known = false;
        var scene = known ? last.Scene : !IsOpen || name == "XF86Exit";
        if (down) _held[name] = (scene, time);
        else _held.Remove(name);
        return scene;
    }
}

/// <summary>DALi counts characters in code points, C# and Kotlin in UTF-16 units.</summary>
internal static class CodePoints
{
    public static int FromUtf16(string text, int index)
    {
        var points = 0;
        for (var i = 0; i < Math.Min(index, text.Length); i++)
            if (!(char.IsLowSurrogate(text[i]) && i > 0 && char.IsHighSurrogate(text[i - 1]))) points++;
        return points;
    }

    public static int ToUtf16(string text, int points)
    {
        var i = 0;
        for (; points > 0 && i < text.Length; points--) i += char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
        return i;
    }
}
