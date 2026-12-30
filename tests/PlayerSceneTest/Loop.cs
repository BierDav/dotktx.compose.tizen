using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using DotKtX.Compose.Tizen.Host;
using DotKtX.Compose.Tizen.Player;

namespace PlayerSceneTest;

/// <summary>Plays the app's part around kotlin/PlayerTest: frames on one thread, the player on another, as on the TV.</summary>
internal sealed class Loop : ISceneServices, IDisposable
{
    private readonly List<string> _log = new();
    private readonly Queue<Action> _work = new();
    private readonly Thread _ui;
    private readonly PlayerBridge _bridge;
    private readonly List<FakeMediaBackend> _backends = new();
    private volatile bool _finished;
    private bool _stop;

    public Loop()
    {
        _bridge = new PlayerBridge(() => { var b = new FakeMediaBackend(); lock (_backends) _backends.Add(b); return b; }, w => Log(2, w));
        _bridge.StateChanged += s => PlayerStateChanged?.Invoke(s);
        _ui = new Thread(RunUi) { Name = "UI" };
        _ui.Start();
    }

    public event Action<ScenePlayerState>? PlayerStateChanged;

    /// <summary>Draws frames until the scene says it is done. Returns the process's exit code.</summary>
    public int Run(Action<long> frame, Action dispose)
    {
        var clock = Stopwatch.StartNew();
        while (!_finished && clock.Elapsed < TimeSpan.FromSeconds(100))
        {
            frame(clock.ElapsedMilliseconds * 1_000_000);
            Thread.Sleep(8);
        }
        dispose();
        Dispose();
        lock (_log)
        {
            int ok = _log.Count(l => l.StartsWith("ok ")), bad = _log.Count(l => l.StartsWith("FAIL"));
            // Every stream that was opened was closed.
            bool released;
            lock (_backends) released = _backends.Count > 0 && _backends.All(b => b.Calls[^1] == "dispose");
            Console.WriteLine($"{(released ? "ok  " : "FAIL")} every stream is released");
            var passed = _finished && bad == 0 && ok > 0 && released;
            Console.WriteLine(passed ? $"player scene test passed: {ok} checks in {clock.Elapsed.TotalSeconds:0.0} s" : $"player scene test FAILED: {bad} of {ok + bad} checks, finished: {_finished}");
            return passed ? 0 : 1;
        }
    }

    public void Log(int level, string message)
    {
        lock (_log)
        {
            _log.Add(message);
            Console.WriteLine(message);
        }
        if (message == "player test finished") _finished = true;
    }

    public void Exit() { }
    public void OpenBrowser(string url) { }
    public void Player(PlayerCommand command) => OnUi(() => _bridge.Execute(command));
    public void TextInput(TextInputRequest request) { }
    public void SetVideoRect(VideoRect rect) => OnUi(() => _bridge.SetVideoRect(rect));

    private void OnUi(Action action)
    {
        lock (_work)
        {
            _work.Enqueue(action);
            Monitor.Pulse(_work);
        }
    }

    private void RunUi()
    {
        while (true)
        {
            Action action;
            lock (_work)
            {
                while (_work.Count == 0)
                {
                    if (_stop) return;
                    Monitor.Wait(_work);
                }
                action = _work.Dequeue();
            }
            action();
        }
    }

    public void Dispose()
    {
        lock (_work)
        {
            _stop = true;
            Monitor.Pulse(_work);
        }
        _ui.Join();
        _bridge.Dispose();
    }
}
