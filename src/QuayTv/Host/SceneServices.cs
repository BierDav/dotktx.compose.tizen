using System;
using System.Collections.Concurrent;
using Tizen.Applications;

namespace DotKtX.Compose.Tizen.Host;

/// <summary>
/// What a scene asks of the app, done on the UI thread in the order it was asked. The scene calls from any thread,
/// also in the middle of a frame.
/// </summary>
internal sealed class SceneServices : ISceneServices
{
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly IScenePlayer? _player;
    private readonly Action _exit;
    private readonly TextInput? _textInput;

    /// <param name="player">null: this build has no player, and streams fail to open</param>
    /// <param name="textInput">null: this build has no keyboard, and it closes as soon as it is asked for</param>
    public SceneServices(IScenePlayer? player, Action exit, TextInput? textInput = null)
    {
        _textInput = textInput;
        if (textInput != null) textInput.StateChanged += s => TextInputStateChanged?.Invoke(s);
        _player = player;
        _exit = exit;
        if (player != null) player.StateChanged += s => PlayerStateChanged?.Invoke(s);
    }

    /// <summary>Raised on any thread.</summary>
    public event Action<ScenePlayerState>? PlayerStateChanged;

    /// <summary>Raised on any thread.</summary>
    public event Action<TextInputState>? TextInputStateChanged;

    public void Log(int level, string message)
    {
        if (level >= 3) Host.Log.Error(message);
        else if (level == 2) Host.Log.Warn(message);
        else Host.Log.Info(message);
    }

    public void Exit() => OnUiThread(_exit);

    public void OpenBrowser(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            Host.Log.Warn("not opened in the browser: only http and https URLs are");
            return;
        }
        OnUiThread(() =>
        {
            // Names the browser, so no other app that claims the URL opens instead; any app only if there is none.
            try { View(uri, "org.tizen.browser"); }
            catch (Exception e)
            {
                Host.Log.Warn($"the TV's browser did not open: {e.Message}");
                View(uri, null);
            }
        });
    }

    private static void View(Uri uri, string? app)
    {
        var control = new AppControl { Operation = AppControlOperations.View, Uri = uri.AbsoluteUri };
        if (app != null) control.ApplicationId = app;
        AppControl.SendLaunchRequest(control);
    }

    public void Player(PlayerCommand command)
    {
        if (_player != null) OnUiThread(() => _player.Execute(command));
        else if (command.Type == PlayerCommandType.Open)
            PlayerStateChanged?.Invoke(new ScenePlayerState { RequestId = command.RequestId, Phase = ScenePlayerPhase.Failed, Error = "This build has no video player", ErrorKind = SceneErrorKind.Unknown });
    }

    public void SetVideoRect(VideoRect rect)
    {
        if (_player != null) OnUiThread(() => _player.SetVideoRect(rect));
    }

    public void TextInput(TextInputRequest request)
    {
        if (_textInput != null) OnUiThread(() => _textInput.Execute(request));
        else if (request.SessionId != 0)
            TextInputStateChanged?.Invoke(new TextInputState(request.SessionId, request.Revision, TextInputEvent.Closed, request.SelectionStart, request.SelectionEnd, request.Text));
    }

    private void OnUiThread(Action action)
    {
        _work.Enqueue(action);
        CoreApplication.Post(Drain);
    }

    private void Drain()
    {
        while (_work.TryDequeue(out var action))
        {
            try { action(); }
            catch (Exception e) { Host.Log.Error($"a request of the scene failed: {e}"); }
        }
    }
}
