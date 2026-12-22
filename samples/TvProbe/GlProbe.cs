using System;
using System.Diagnostics;
using System.Threading;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace TvProbe;

/// <summary>A GLView in the corner whose colour changes, and what EGL and GLES report inside it.</summary>
internal sealed unsafe class GlProbe
{
    private readonly Report _report;
    private readonly Stopwatch _clock = new();
    private GlReport? _gl;
    private int _frames;
    private Func<GlReport, (string, Verdict)>? _job;
    private string _jobName = "";

    /// <summary>Set once GL answered; read on the UI thread.</summary>
    public volatile bool Ready;

    // NUI hands these to native code: they must stay alive.
    private readonly GLView.GLInitializeDelegate _init;
    private readonly GLView.GLRenderFrameDelegate _frame;
    private readonly GLView.GLTerminateDelegate _end;

    public GLView View { get; }

    public GlProbe(Report report, GLESVersion version)
    {
        _report = report;
        _init = () => { };
        _frame = Frame;
        _end = () => { };
        View = new GLView(GLView.ColorFormat.RGBA8888);
        View.SetGraphicsConfig(false, true, 0, version);
        View.RenderingMode = GLRenderingMode.Continuous;
        View.RegisterGLCallbacks(_init, _frame, _end);
    }

    /// <summary>Runs a check in the next frame. <see cref="Busy"/> until it has.</summary>
    public void RunInFrame(string name, Func<GlReport, (string, Verdict)> job)
    {
        _jobName = name;
        Volatile.Write(ref _job, job);
    }

    public bool Busy => Volatile.Read(ref _job) != null;

    private int Frame()
    {
        try
        {
            if (_gl == null)
            {
                _gl = new GlReport(_report);
                _gl.Describe();
                _clock.Start();
                Ready = true;
            }
            if (Volatile.Read(ref _job) is { } job)
            {
                _report.Run(_jobName, () => job(_gl));
                Volatile.Write(ref _job, null);
                return 1;
            }
            // Whatever the job left behind.
            ((delegate* unmanaged[Cdecl]<uint, void>)_gl.Gl("glDisable"))(0x0C11);
            _frames++;
            var t = _clock.Elapsed.TotalSeconds;
            if (t >= 2)
            {
                _report.Set("GLView speed", $"{_frames / t:0.0} frames/s");
                _frames = 0;
                _clock.Restart();
            }
            var phase = (float)(DateTime.UtcNow.TimeOfDay.TotalSeconds % 3 / 3);
            ((delegate* unmanaged[Cdecl]<float, float, float, float, void>)_gl.Gl("glClearColor"))(phase, 0.6f, 1 - phase, 1);
            ((delegate* unmanaged[Cdecl]<uint, void>)_gl.Gl("glClear"))(0x4000);
            return 1;
        }
        catch (Exception e)
        {
            _report.Set("OpenGL ES", "failed: " + Report.Describe(e), Verdict.Bad);
            return 0;
        }
    }
}
