using System;
using System.Globalization;
using DotKtX.Compose.Tizen.Host;
using DotKtX.Compose.Tizen.Player;
using DotKtX.Compose.Tizen.TestScene;
using Tizen.NUI;

namespace DotKtX.Compose.Tizen;

internal sealed class Program : NUIApplication
{
    private ComposeHost? _host;
    private PlayerBridge? _player;

    protected override void OnCreate()
    {
        base.OnCreate();
        NativeLibraries.Install();
        _host = new ComposeHost(Window.Default, CreateScene(), key =>
        {
            if (key.Action == RemoteKeyAction.Up && (key.Key == RemoteKey.Back || key.Key == RemoteKey.Exit)) Exit();
            return true;
        });
    }

    /// <summary>The scene library if the TPK ships one (the Kotlin UI, or native/stub), else the SkiaSharp test scene.</summary>
    private IComposeSceneHost CreateScene()
    {
        if (NativeLibraries.Ships("tvscene"))
        {
            try
            {
                var services = new SceneServices(_player = new PlayerBridge(() => TizenMediaBackend.ForWindow(Window.Default), Log.Warn), Exit);
                var dirs = Current.DirectoryInfo;
                var scene = new NativeScene(services, dirs.Data.TrimEnd('/'), dirs.Cache.TrimEnd('/'), CultureInfo.CurrentUICulture.Name);
                services.PlayerStateChanged += scene.SetPlayerState;
                return scene;
            }
            catch (Exception e)
            {
                Log.Error($"libtvscene.so is unusable: {e}");
            }
        }
        var skiko = NativeLibraries.ProbeSkiko();
        Log.Info(skiko);
        return new SkiaTestScene(skiko);
    }

    protected override void OnTerminate()
    {
        _host?.Dispose();
        _player?.Dispose();
        base.OnTerminate();
    }

    private static void Main(string[] args) => new Program().Run(args);
}
