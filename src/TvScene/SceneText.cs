namespace DotKtX.Compose.Tizen.Host;

/// <summary>tvs_text_layout.</summary>
public enum TextLayout { Plain, Url, Password, Number }

/// <summary>tvs_text_action.</summary>
public enum TextAction { Done, Go, Search, Next }

/// <summary>tvs_text_input. Selections are in UTF-16 units, like C#'s strings.</summary>
/// <param name="SessionId">0 hides the keyboard</param>
public sealed record TextInputRequest(int SessionId, int Revision = 0, TextLayout Layout = TextLayout.Plain, TextAction Action = TextAction.Done,
    int SelectionStart = 0, int SelectionEnd = 0, string Text = "");

/// <summary>tvs_text_event.</summary>
public enum TextInputEvent { Changed, Action, Closed }

/// <summary>tvs_text_input_state.</summary>
public sealed record TextInputState(int SessionId, int Revision, TextInputEvent Event, int SelectionStart, int SelectionEnd, string Text);

/// <summary>tvs_app_event_type.</summary>
public enum AppEvent { Hidden = 1, Shown, LowMemory }

/// <summary>What tvs_init_params says about the TV. Null: unknown.</summary>
public sealed record SceneDevice(string? Name = null, string? TimeZone = null, byte[]? StorageKey = null, int? UtcOffsetMinutes = null);
