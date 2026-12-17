using DotKtX.Compose.Tizen.Host;
using DotKtX.Compose.Tizen.TestScene;
using Tizen.NUI;

namespace DotKtX.Compose.Tizen;

internal sealed class Program : NUIApplication
{
    private ComposeHost? _host;

    protected override void OnCreate()
    {
        base.OnCreate();
        NativeLibraries.Install();
        var skiko = NativeLibraries.ProbeSkiko();
        Log.Info(skiko);

        // Until the DotKt-compiled Compose scene implements IComposeSceneHost, a SkiaSharp test scene
        // proves the GL surface and the remote.
        _host = new ComposeHost(Window.Instance, new SkiaTestScene(skiko), key =>
        {
            if (key.Action == RemoteKeyAction.Up && (key.Key == RemoteKey.Back || key.Key == RemoteKey.Exit)) Exit();
            return true;
        });
    }

    protected override void OnTerminate()
    {
        _host?.Dispose();
        base.OnTerminate();
    }

    private static void Main(string[] args) => new Program().Run(args);
}
