using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace DotKtX.Compose.Tizen.Host;

/// <summary>
/// An invisible NUI TextField that has the focus while the scene wants text. The focus brings up the TV's keyboard, and DALi
/// offers it every key before the field gets it. TizenFX's InputMethodContext alone would not do: it cannot choose the
/// keyboard's layout and action key. docs/clr-notes.md, "The TV's keyboard", has the order of events in DALi.
/// </summary>
internal sealed class TizenTextField : ITextField
{
    private const int MaxCharacters = 4096; // DALi's default is 50

    private readonly TextField _field;
    private readonly InputMethodContext _keyboard;
    private readonly Timer _gone = new(200);
    private readonly Action<string>? _trace;
    private bool _open;

    /// <param name="trace">hears what the platform does, for a test on a TV</param>
    public TizenTextField(Window window, Action<string>? trace = null)
    {
        _trace = trace;
        // No frame around the focused view.
        FocusManager.Instance.FocusIndicator = new View();
        // It needs a size: DALi only reports a changed text when it lays it out.
        _field = new TextField { Size2D = new Size2D(800, 60), Opacity = 0, Focusable = true, Sensitive = false, MaxLength = MaxCharacters };
        window.GetDefaultLayer().Add(_field);
        _field.LowerToBottom();
        _keyboard = _field.GetInputMethodContext();

        _field.TextChanged += (_, _) => OnChanged();
        _field.CursorPositionChanged += (_, _) => OnChanged();
        _field.KeyEvent += (_, e) =>
        {
            var down = e.Key.State == global::Tizen.NUI.Key.StateType.Down;
            // Not a letter, nor in the log: it may be part of a password.
            if (e.Key.KeyPressedName is { Length: > 1 } name) _trace?.Invoke($"key {name} {(down ? "down" : "up")} from \"{e.Key.DeviceName}\"");
            return _open && Key?.Invoke(e.Key.KeyPressedName, down) == true;
        };
        _keyboard.StatusChanged += (_, e) =>
        {
            Trace(e.StatusChanged ? "keyboard shown" : "keyboard hidden");
            // It may hide for a moment, for another layout. The state counts that it is in afterwards.
            if (e.StatusChanged) _gone.Stop();
            else if (_open) _gone.Start();
        };
        _gone.Tick += (_, _) =>
        {
            if (_open && _keyboard.GetInputPanelState() != InputMethodContext.State.Show) Hidden?.Invoke();
            return false;
        };
    }

    public event Action? Changed;
    public event Action? Hidden;
    public event Func<string, bool, bool>? Key;

    public (string Text, int Start, int End) Value
    {
        get
        {
            var text = _field.Text ?? "";
            int start = _field.PrimaryCursorPosition, end = start;
            if (!string.IsNullOrEmpty(_field.SelectedText)) (start, end) = (Math.Min(_field.SelectedTextStart, _field.SelectedTextEnd), Math.Max(_field.SelectedTextStart, _field.SelectedTextEnd));
            return (text, CodePoints.ToUtf16(text, start), CodePoints.ToUtf16(text, end));
        }
    }

    public void Open(TextInputRequest r)
    {
        // The keyboard only takes its options when the focus comes.
        Leave();
        _field.InputMethodSettings = new InputMethod
        {
            PanelLayout = r.Layout switch
            {
                TextLayout.Url => InputMethod.PanelLayoutType.URL,
                TextLayout.Password => InputMethod.PanelLayoutType.Password,
                TextLayout.Number => InputMethod.PanelLayoutType.Number,
                _ => InputMethod.PanelLayoutType.Normal,
            },
            ActionButton = r.Action switch
            {
                TextAction.Go => InputMethod.ActionButtonTitleType.Go,
                TextAction.Search => InputMethod.ActionButtonTitleType.Search,
                TextAction.Next => InputMethod.ActionButtonTitleType.Next,
                _ => InputMethod.ActionButtonTitleType.Done,
            },
            AutoCapital = InputMethod.AutoCapitalType.None,
        }.OutputMap;
        _keyboard.TextPrediction = r.Layout == TextLayout.Plain;
        _field.Text = r.Text;
        _open = FocusManager.Instance.SetCurrentFocusView(_field);
        if (!_open)
        {
            Trace("the text field does not get the focus");
            Hidden?.Invoke();
            return;
        }
        Select(r.Text, r.SelectionStart, r.SelectionEnd);
        _keyboard.ShowInputPanel();
        Trace($"asked for the keyboard: {r.Layout}, {r.Action}");
    }

    public void SetText(string text, int start, int end)
    {
        _field.Text = text;
        Select(text, start, end);
    }

    private void Select(string text, int start, int end)
    {
        if (start == end) _field.PrimaryCursorPosition = CodePoints.FromUtf16(text, start);
        else _field.SelectText(CodePoints.FromUtf16(text, start), CodePoints.FromUtf16(text, end));
    }

    public void Close()
    {
        Leave();
        _field.Text = ""; // it may have been a password
    }

    private void Leave()
    {
        _gone.Stop();
        if (!_open) return;
        _open = false;
        _keyboard.HideInputPanel();
        FocusManager.Instance.ClearFocus();
    }

    private void OnChanged()
    {
        if (_open) Changed?.Invoke();
    }

    private void Trace(string what)
    {
        Log.Info($"text input: {what}");
        _trace?.Invoke(what);
    }
}
