using SceneLib;

// ../SceneLib's exported functions, called as the library's would be, but on this .NET.

static class SceneFactory
{
#if PERF_SCENE
    public static tvscene.TvScene Create(tvscene.SceneEnvironment e) => tvscene.perf.PerfSceneKt.createPerfScene(e);
#else
    public static tvscene.TvScene Create(tvscene.SceneEnvironment e) => tvscene.compose.DemoScreenKt.createComposeScene(e);
#endif
}

namespace DotKtX.Compose.Tizen.Host
{
    static unsafe partial class NativeSceneAbi
    {
        public static uint tvs_abi_version() => ((delegate* unmanaged[Cdecl]<uint>)&Exports.AbiVersion)();
        public static int tvs_init(InitParams* p, IntPtr* scene) => ((delegate* unmanaged[Cdecl]<InitParams*, IntPtr*, int>)&Exports.Init)(p, scene);
        public static int tvs_resize(IntPtr scene, ResizeParams* p) => ((delegate* unmanaged[Cdecl]<IntPtr, ResizeParams*, int>)&Exports.Resize)(scene, p);
        public static int tvs_frame(IntPtr scene, FrameParams* p) => ((delegate* unmanaged[Cdecl]<IntPtr, FrameParams*, int>)&Exports.Frame)(scene, p);
        public static int tvs_key_event_received(IntPtr scene, KeyEvent* e) => ((delegate* unmanaged[Cdecl]<IntPtr, KeyEvent*, int>)&Exports.KeyEventReceived)(scene, e);
        public static int tvs_player_state_changed(IntPtr scene, PlayerState* s) => ((delegate* unmanaged[Cdecl]<IntPtr, PlayerState*, int>)&Exports.PlayerStateChanged)(scene, s);
        public static void tvs_dispose(IntPtr scene) => ((delegate* unmanaged[Cdecl]<IntPtr, void>)&Exports.Dispose)(scene);
    }
}
