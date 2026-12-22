using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DotKtX.Compose.Tizen.Host;
using PlayerSceneTest;

// PlayerSceneTest <libtvscene.so with kotlin/PlayerTest>: Quay's use of Nucleus's player API, in the scene library's own
// runtime, through the C ABI, on PlayerBridge with the fake backend in this one.
NativeLibrary.SetDllImportResolver(typeof(NativeScene).Assembly, (_, _, _) => NativeLibrary.Load(args[0]));
Console.WriteLine($".NET {Environment.Version}, {RuntimeInformation.ProcessArchitecture}");
using var loop = new Loop();
var scene = new NativeScene(loop, "/data", "/cache", "de-AT");
loop.PlayerStateChanged += scene.SetPlayerState;
var surface = Gl.Surface();
scene.Init(surface, 2);
return loop.Run(time => scene.Render(surface, time), scene.Dispose);

internal static unsafe class Gl
{
    public static GlContextInfo Surface()
    {
        delegate* unmanaged[Cdecl]<byte*, IntPtr> find = &Find;
        return new GlContextInfo(IntPtr.Zero, IntPtr.Zero, 1, 1920, 1080, (IntPtr)find);
    }

    // The test draws nothing; the library only wants to find the functions.
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr Find(byte* name)
    {
        delegate* unmanaged[Cdecl]<void> nothing = &Nothing;
        return (IntPtr)nothing;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Nothing() { }
}
